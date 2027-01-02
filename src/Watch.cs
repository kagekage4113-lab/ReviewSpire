using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor;
using SpireAdvisor.Decisions;
using SpireAdvisor.Game;
using SpireHost.Driver;
using Sts2Coach;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-26 人が遊ぶのを黙って見て、後のコーチング用に記録する(plan.json に "watch": true がある時だけ)。ゲームの操作は一切しない。AIの意見は画面に出さない。
    /// watch.jsonl: 判断ごとに盤面・候補と確率・見込み / 地図では、その前のカード報酬で「別の札を取っていたら」「今の札を1枚抜いたら」の見込みも聞く。
    /// </summary>
    internal static class Watch
    {
        private sealed class Offer
        {
            public int Floor;
            public List<CardModel> Cards = new();
        }

        private static JsonArray Intents(Creature e, IReadOnlyList<Creature> us)
        {
            JsonArray a = new();
            try
            {
                foreach (AbstractIntent it in e.Monster?.NextMove?.Intents ?? Array.Empty<AbstractIntent>())
                {
                    JsonObject o = new() { ["type"] = it.IntentType.ToString() };
                    if (it is AttackIntent atk) { o["damage"] = atk.GetSingleDamage(us, e); o["hits"] = atk.Repeats; }
                    a.Add(o);
                }
            }
            catch { }
            return a;
        }

        private static int Turn(Decision d, RunState rs) => d.Kind == DecisionKind.Combat ? rs.Players[0].PlayerCombatState?.TurnNumber ?? 0 : 0;

        /// <summary>
        /// 高速エンジンに渡す、細かい盤面(戦闘だけ)。ゲームの物を読む所だけをその場でやり、文字にするのと書き込みは裏でやる。
        /// 12/26 の不具合: 1枚使うたびに全部その場でやっていて、0.3秒ずつ止まっていた。読むだけで 5ms を超えるようなら、ターンの始まりだけにする
        /// (ターンの途中は、始まりの盤面からエンジンで同じ手を打てば作れる)。
        /// </summary>
        private static void Board(Decision d, RunState rs, string run, int step, long serial, Later later)
        {
            if (d.Kind != DecisionKind.Combat) return;
            (int, int) now = (rs.TotalFloor, Turn(d, rs));
            bool first = now != _boardAt;
            if (!first && _cost > 5) { _skipped++; return; }
            _boardAt = now;
            Stopwatch t = Stopwatch.StartNew();
            try
            {
                Dictionary<string, object>? board = SpireMentor.EngineState.BuildCombatState(rs.Players[0]);
                double ms = t.Elapsed.TotalMilliseconds;
                if (_boards.Count >= 3) _cost = _cost < 0 ? ms : _cost * 0.7 + ms * 0.3;   // 最初の数回は、プログラムの読み込みで遅いので数えない
                _boards.Add(ms);
                later.Do(() => later.Append("engine.jsonl", $"{{\"run\":\"{run}\",\"floor\":{now.Item1},\"turn\":{now.Item2},\"step\":{step},\"serial\":{serial},\"ms\":{ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)},\"state\":{JsonSerializer.Serialize(board, Plain)}}}\n"));
            }
            catch { }
        }

        private static (int, int) _boardAt = (-1, -1);
        private static double _cost = -1;
        private static int _skipped;
        private static readonly List<double> _boards = new();

        /// <summary>文字にするのとファイルへの書き込みを、頼んだ順に裏でやる</summary>
        internal sealed class Later
        {
            private readonly System.Collections.Concurrent.BlockingCollection<Action> _jobs = new();
            private readonly Dictionary<string, StreamWriter> _files = new();
            private readonly string _dir;

            public Later(string dir)
            {
                _dir = dir;
                new System.Threading.Thread(() => { foreach (Action a in _jobs.GetConsumingEnumerable()) try { a(); } catch { } }) { IsBackground = true, Name = "coach writer", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
            }

            public void Do(Action a) => _jobs.Add(a);

            /// <summary>裏の流れの中からだけ呼ぶ</summary>
            public void Append(string file, string text)
            {
                if (!_files.TryGetValue(file, out StreamWriter? w)) _files[file] = w = new StreamWriter(new FileStream(Path.Combine(_dir, file), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                w.Write(text);
            }
        }

        private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        internal static JsonObject State(Decision d)
        {
            JsonObject s = Stage.Board(d);
            try
            {
                Player me = RunManager.Instance.DebugOnlyGetState()!.Players[0];
                if (me.Creature.CombatState is { } cs && s["enemies"] is JsonArray foes && me.PlayerCombatState is { } pcs)
                {
                    List<Creature> alive = cs.Enemies.Where(e => e.IsAlive).ToList();
                    for (int i = 0; i < foes.Count && i < alive.Count; i++) foes[i]!["intents"] = Intents(alive[i], cs.PlayerCreatures);
                    s["allies"] = new JsonArray(cs.Allies.Where(c => !ReferenceEquals(c, me.Creature)).Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["hp"] = c.CurrentHp, ["max_hp"] = c.MaxHp, ["block"] = c.Block }).ToArray());
                    (s["draw_n"], s["discard_n"], s["exhaust_n"]) = (pcs.DrawPile.Cards.Count, pcs.DiscardPile.Cards.Count, pcs.ExhaustPile.Cards.Count);
                }
            }
            catch { }
            return s;
        }

        public static async Task Loop(CoachLoop coach, Later later, Action<string, JsonObject?> tell, Func<double, Task> wait, bool hide = true)
        {
            long seen = -1, auto = -1, mapAt = -1;
            JsonObject? held = null;   // 返事待ちの判断
            bool viewer = true;
            string run = "", last = "", seed = "";
            int asked = -1, floor = 0;
            List<Offer> offers = new();
            CoachLoop loop = coach;
            void write(string file, JsonObject o) => later.Do(() => later.Append(file, o.ToJsonString(Plain) + "\n"));
            void say(string what, JsonObject? o) => later.Do(() => tell(what, o));   // 記録と同じ順番で書く
            Stopwatch frame = Stopwatch.StartNew(), own = new();
            List<double> mine = new();
            int frames = 0, slow = 0, fightFrames = 0, fightSlow = 0;
            double worst = 0;
            while (true)
            {
                if (own.IsRunning) { mine.Add(own.Elapsed.TotalMilliseconds); own.Reset(); }
                await SpireAdvisorFrames(1);
                double gap = frame.Elapsed.TotalMilliseconds;   // 1コマにかかった時間(カクつきの見張り)
                frame.Restart();
                own.Restart();
                bool fight = loop._state is ScanState.Ask or ScanState.Auto && loop._kind == DecisionKind.Combat;
                frames++;
                if (gap > 50) slow++;
                if (fight) { fightFrames++; if (gap > 50) fightSlow++; worst = Math.Max(worst, gap); }
                loop = Entry.Loop ?? loop;
                if (hide && loop._hud.Visible) loop._hud.Visible = false;
                if (hide && loop._marks.Enabled) { loop._marks.Enabled = false; loop._marks.Clear(); }
                if (loop._state == ScanState.NoRun)
                {
                    try { Review.Speak(); Viewer.Tick(); TableMaker.Tick(); } catch (Exception e) { if (viewer) { viewer = false; say("viewer", new JsonObject { ["error"] = e.ToString() }); } }
                    if (held != null) { write("watch.jsonl", held); held = null; }
                    if (last.Length > 0)
                    {
                        RunState? st = RunManager.Instance.DebugOnlyGetState();
                        bool win = false;
                        try { win = st?.CurrentRoom?.IsVictoryRoom ?? false; } catch { }
                        write("watch.jsonl", new JsonObject { ["what"] = "end", ["run"] = last, ["over"] = loop._runOver, ["win"] = win, ["floor"] = floor, ["time"] = DateTime.Now.ToString("s") });
                        List<double> b = _boards.OrderBy(x => x).ToList(), m = mine.OrderBy(x => x).ToList();
                        double At(List<double> x, double q) => x.Count == 0 ? 0 : Math.Round(x[(int)((x.Count - 1) * q)], 1);
                        say("speed", new JsonObject
                        {
                            ["frames"] = frames, ["slow"] = slow, ["fight_frames"] = fightFrames, ["fight_slow"] = fightSlow, ["fight_worst"] = Math.Round(worst), ["boards"] = b.Count, ["skipped"] = _skipped,
                            ["board_mid"] = At(b, 0.5), ["board_90"] = At(b, 0.9), ["board_max"] = At(b, 1), ["own_99"] = At(m, 0.99), ["own_max"] = At(m, 1),
                        });
                        (frames, slow, fightFrames, fightSlow, worst) = (0, 0, 0, 0, 0);
                        mine.Clear();
                        say("run end", new JsonObject { ["seed"] = seed, ["floor"] = floor, ["over"] = loop._runOver, ["win"] = win });
                        last = "";
                        offers.Clear();
                    }
                    own.Reset();
                    await wait(0.2);
                    frame.Restart();      // ロビーで休んでいる分は、カクつきに数えない
                    continue;
                }
                // 選ぶ余地のない場面(出せる札が無くてターンを終えるだけ、など)も、後でターンを組み立てるために残す
                if (loop._state == ScanState.Auto && loop._serial != auto && !loop._peek && Driver.Scan is { State: ScanState.Auto } ra && ra.Decision.Actions.Count > 0 && RunManager.Instance.DebugOnlyGetState() is { } rsa && last.Length > 0)
                {
                    auto = loop._serial;
                    int row = ra.AutoIndex >= 0 && ra.AutoIndex < ra.Decision.Actions.Count ? ra.AutoIndex : 0;
                    write("watch.jsonl", new JsonObject
                    {
                        ["what"] = "auto", ["run"] = last, ["step"] = loop._step, ["serial"] = loop._serial, ["kind"] = ra.Decision.Kind.ToString(), ["floor"] = rsa.TotalFloor, ["turn"] = Turn(ra.Decision, rsa), ["pick"] = Labels.Of(ra.Decision, row), ["state"] = State(ra.Decision),
                    });
                    Board(ra.Decision, rsa, last, loop._step, loop._serial, later);
                }
                // AIの返事が来る前に次の手を打たれた時も、盤面だけは残す
                if (held != null && (loop._state != ScanState.Ask || loop._peek || loop._serial != seen)) { write("watch.jsonl", held); held = null; }
                if (loop._state != ScanState.Ask || loop._peek) continue;
                if (loop._serial == seen)
                {
                    if (held == null || loop._shown != loop._serial || loop._moves is not { Count: > 0 } moves) continue;
                    held["win"] = (double?)loop._asked?.Reply?["pwin"];
                    held["options"] = new JsonArray(moves.Take(10).Select(m => (JsonNode)new JsonObject { ["move"] = m.Label, ["prob"] = Math.Round(m.Prob, 4) }).ToArray());
                    foreach (string k in new[] { "value", "floors", "hp" }) held[k] = (double?)loop._asked?.Reply?[k];
                    write("watch.jsonl", held);
                    held = null;
                    if (mapAt != seen) continue;
                    mapAt = -1;
                    if (Driver.Scan is not { State: ScanState.Ask } rm || rm.Decision.Kind != DecisionKind.Map) continue;
                    try
                    {
                        long at = loop._serial;
                        own.Reset();   // ここは何コマにも分けてやるので、1コマの重さには数えない
                        JsonObject? got = await Probe.Light(loop._frames, rm.Decision, loop._client.Port, offers.Select(x => (x.Floor, x.Cards)).ToList(), () => loop._serial == at && loop._state == ScanState.Ask && !loop._peek);
                        if (got != null) { (got["what"], got["run"], got["floor"]) = ("deck", run, floor); write("watch.jsonl", got); }
                    }
                    catch (Exception e) { say("probe", new JsonObject { ["error"] = e.Message }); }
                    offers.Clear();
                    continue;
                }
                if (Driver.Scan is not { } r || r.State != ScanState.Ask || RunManager.Instance.DebugOnlyGetState() is not { } rs) continue;
                seen = loop._serial;
                run = loop._session + "-" + loop._episode;
                floor = rs.TotalFloor;
                Decision d = r.Decision;
                if (run != last)
                {
                    last = run;
                    seed = rs.Rng.StringSeed;
                    asked = -1;
                    offers.Clear();
                    write("watch.jsonl", new JsonObject { ["what"] = "run", ["run"] = run, ["character"] = rs.Players[0].Character.Id.Entry, ["ascension"] = rs.AscensionLevel, ["mode"] = rs.GameMode.ToString(), ["seed"] = rs.Rng.StringSeed, ["coach"] = Texts.Language, ["lang"] = Texts.GameLanguage, ["floor"] = floor, ["time"] = DateTime.Now.ToString("s") });
                    say("run", new JsonObject { ["run"] = run, ["character"] = rs.Players[0].Character.Id.Entry, ["ascension"] = rs.AscensionLevel, ["mode"] = rs.GameMode.ToString() });
                }
                held = new JsonObject
                {
                    ["what"] = "ask", ["run"] = run, ["step"] = loop._step, ["serial"] = seen, ["kind"] = d.Kind.ToString(), ["where"] = loop._where, ["floor"] = floor, ["turn"] = Turn(d, rs), ["n"] = d.Actions.Count,
                    ["win"] = null, ["options"] = new JsonArray(), ["state"] = State(d), ["time"] = DateTime.Now.ToString("s"),
                };
                if (d.Kind == DecisionKind.Map) try { held["map"] = MapOf(rs); } catch (Exception e) { say("map", new JsonObject { ["error"] = e.Message }); }
                Board(d, rs, run, loop._step, seen, later);
                if (d is { Kind: DecisionKind.CardReward, Context: CardRewardContext rc } && rc.Options.Count > 0)
                {
                    offers.RemoveAll(x => x.Cards.Any(c => rc.Options.Any(q => ReferenceEquals(q.Card, c))));
                    offers.Add(new Offer { Floor = floor, Cards = rc.Options.Select(x => x.Card).ToList() });
                }
                if (d.Kind == DecisionKind.Map && floor != asked) (asked, mapAt) = (floor, seen);
            }
        }

        // 地図の形(プレイヤーに見えている物だけ): [列, 段, 種類, [[列, 段]…つながる先]]
        private static JsonObject MapOf(RunState rs)
        {
            JsonArray pts = new();
            HashSet<MapPoint> done = new();
            void Add(MapPoint? p)
            {
                if (p == null || !done.Add(p)) return;
                pts.Add(new JsonArray(p.coord.col, p.coord.row, p.PointType.ToString(), new JsonArray(p.Children.Select(c => (JsonNode)new JsonArray(c.coord.col, c.coord.row)).ToArray())));
            }
            foreach (MapPoint p in rs.Map.GetAllMapPoints()) Add(p);
            Add(rs.Map.StartingMapPoint);
            Add(rs.Map.BossMapPoint);
            Add(rs.Map.SecondBossMapPoint);
            JsonObject o = new() { ["pts"] = pts };
            o["boss"] = new JsonArray(rs.Act.BossEncounter.Id.Entry, rs.Map.SecondBossMapPoint == null ? null : rs.Act.SecondBossEncounter?.Id.Entry);       // 地図に絵が出ている物だけ(A10の最後の層は2体)
            if (rs.CurrentMapCoord is { } at) o["at"] = new JsonArray(at.col, at.row);
            return o;
        }

        private static Task SpireAdvisorFrames(int n) => Assist.Frames(n);
    }
}
