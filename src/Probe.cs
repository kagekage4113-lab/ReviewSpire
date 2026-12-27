using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor.Advisor;
using SpireHost.Driver;
using Sts2Coach;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-26 「なぜその札が強いのか」の材料取り(ゲームの写しの中だけで使う)。地図の画面で、デッキに1枚足す・1枚抜く・2枚足す、を本当にやった盤面をAIに見せて見込みを聞き、
    /// すぐ元に戻す。「抜いて足す」で、足した札の値打ちが今のデッキのどの札のおかげかを測る。聞くだけ(peek)なので、AIの記憶やこの後の手は変わらない。
    /// </summary>
    internal static class Probe
    {
        private const int Best = 8, Plain = 4;   // 組を調べる札の数: 1枚で一番伸びる札と、比べる相手としてふつうの札

        private static CardModel Make(RunState run, Player me, CardModel canonical, bool upgraded = false)
        {
            CardModel c = run.CreateCard(canonical, me);
            c.FloorAddedToDeck = run.TotalFloor;
            return c;
        }

        /// <summary>デッキを変えた盤面を作って、すぐ戻す。途中で画面やゲームの処理が動かないように、ここは待たずに一息でやる</summary>
        private static byte[] Shot(FrameSource frames, Decision d, int episode, int step, RunState run, Player me, IEnumerable<CardModel> add, CardModel? drop)
        {
            CardPile deck = me.Deck;
            int at = -1;
            List<CardModel> made = new();
            try
            {
                if (drop != null) { at = deck._cards.IndexOf(drop); deck.RemoveInternal(drop, silent: true); }
                foreach (CardModel k in add) { CardModel c = Make(run, me, k); made.Add(c); deck.AddInternal(c, -1, silent: true); }
                return frames.Encode(d, episode, step, 0);
            }
            finally
            {
                foreach (CardModel c in made) { if (deck.Cards.Contains(c)) deck.RemoveInternal(c, silent: true); run.RemoveCard(c); }
                if (at >= 0) deck.AddInternal(drop!, at, silent: true);
            }
        }

        /// <summary>人が遊んでいる時用の軽い版。1コマに1枚ずつ作って、画面を止めない。still が false になったら(次へ進んだら)そこまでの分で終える</summary>
        public static async Task<JsonObject?> Light(FrameSource frames, Decision d, int port, List<(int Floor, List<CardModel> Cards)> offers, Func<bool> still, bool removals = true)
        {
            if (RunManager.Instance.DebugOnlyGetState() is not { } run || run.Players.Count != 1) return null;
            Player me = run.Players[0];
            int step = 200000, episode = 900000 + run.TotalFloor;
            string Id(CardModel c) => c.Id.Entry + (c.IsUpgraded ? "+" : "");
            List<(string Key, byte[] Frame)> jobs = new();
            JsonObject names = new();
            JsonArray sets = new();
            jobs.Add(("base", Shot(frames, d, episode, step++, run, me, Array.Empty<CardModel>(), null)));
            foreach ((int floor, List<CardModel> cards) in offers)
            {
                CardModel? took = cards.FirstOrDefault(c => me.Deck.Cards.Contains(c));
                foreach (CardModel c in cards) names[Id(c)] = Labels.Card(c);
                sets.Add(new JsonObject { ["floor"] = floor, ["cards"] = new JsonArray(cards.Select(c => (JsonNode)JsonValue.Create(Id(c))!).ToArray()), ["took"] = took != null ? Id(took) : null });
                foreach (CardModel? c in cards.Append(null))
                {
                    if (ReferenceEquals(c, took)) continue;   // 実際に選んだ形は base
                    await Assist.Frames(1);
                    if (!still()) break;
                    jobs.Add(($"alt:{floor}:{(c != null ? Id(c) : "SKIP")}", Swap(frames, d, episode, step++, run, me, c, took)));
                }
            }
            foreach (CardModel x in removals ? me.Deck.Cards.GroupBy(Id).Select(g => g.First()).ToList() : new List<CardModel>())
            {
                await Assist.Frames(1);
                if (!still()) break;
                names[Id(x)] = Labels.Card(x);
                jobs.Add(("-" + Id(x), Shot(frames, d, episode, step++, run, me, Array.Empty<CardModel>(), x)));
            }
            JsonObject w = await Task.Run(() =>
            {
                JsonObject r = new();
                using TcpClient tcp = new() { NoDelay = true };
                tcp.Connect("127.0.0.1", port);
                using NetworkStream s = tcp.GetStream();
                s.ReadTimeout = 90000;
                foreach ((string key, byte[] frame) in jobs)
                    if ((double?)CoachClient.Exchange(s, new JsonObject { ["op"] = "infer", ["id"] = r.Count, ["game"] = "probe", ["peek"] = true, ["prev_action"] = -1 }, frame)["pwin"] is { } p) r[key] = Math.Round(p, 5);
                return r;
            });
            return new JsonObject { ["win"] = w, ["names"] = names, ["offers"] = sets };
        }

        /// <summary>報酬で、取った札の代わりに別の札(null は取らない)を持っている形</summary>
        private static byte[] Swap(FrameSource frames, Decision d, int episode, int step, RunState run, Player me, CardModel? other, CardModel? took)
        {
            CardPile deck = me.Deck;
            int at = took != null ? deck._cards.IndexOf(took) : -1;
            CardModel? made = null;
            try
            {
                if (at >= 0) deck.RemoveInternal(took!, silent: true);
                if (other != null)
                {
                    made = run.CreateCard(ModelDb.AllCards.First(c => c.Id == other.Id), me);
                    if (other.IsUpgraded) { made.UpgradeInternal(); made.FinalizeUpgradeInternal(); }
                    made.FloorAddedToDeck = run.TotalFloor;
                    deck.AddInternal(made, at, silent: true);
                }
                return frames.Encode(d, episode, step, 0);
            }
            finally
            {
                if (made != null) { if (deck.Cards.Contains(made)) deck.RemoveInternal(made, silent: true); run.RemoveCard(made); }
                if (at >= 0) deck.AddInternal(took!, at, silent: true);
            }
        }

        public static async Task<JsonObject?> Run(FrameSource frames, Decision d, int port, Func<Func<bool>, double, Task<bool>> until)
        {
            if (RunManager.Instance.DebugOnlyGetState() is not { } run || run.Players.Count != 1) return null;
            Player me = run.Players[0];
            Stopwatch clock = Stopwatch.StartNew();
            int step = 100000;
            List<(string Key, byte[] Frame)> jobs = new();
            Dictionary<string, double> got = new();
            void Add(string key, IEnumerable<CardModel> add, CardModel? drop = null) => jobs.Add((key, Shot(frames, d, 900000 + run.TotalFloor, step++, run, me, add, drop)));
            async Task<bool> Ask()
            {
                List<(string Key, byte[] Frame)> todo = jobs.ToList();
                jobs.Clear();
                Task<Dictionary<string, double>> t = Task.Run(() =>
                {
                    Dictionary<string, double> r = new();
                    using TcpClient tcp = new() { NoDelay = true };
                    tcp.Connect("127.0.0.1", port);
                    using NetworkStream s = tcp.GetStream();
                    s.ReadTimeout = 90000;
                    foreach ((string key, byte[] frame) in todo)
                    {
                        JsonObject reply = CoachClient.Exchange(s, new JsonObject { ["op"] = "infer", ["id"] = r.Count, ["game"] = "probe", ["peek"] = true, ["prev_action"] = -1 }, frame);
                        if ((double?)reply["pwin"] is { } p) r[key] = p;
                    }
                    return r;
                });
                await until(() => t.IsCompleted, 300);
                if (!t.IsCompletedSuccessfully) return false;
                foreach ((string k, double v) in t.Result) got[k] = v;
                return true;
            }

            string before = string.Join(",", me.Deck.Cards.Select(c => c.Id.Entry + (c.IsUpgraded ? "+" : "")));
            Dictionary<string, CardModel> pool = new();
            foreach (CardModel c in me.Character.CardPool.AllCards.Concat(ModelDb.CardPool<MegaCrit.Sts2.Core.Models.CardPools.ColorlessCardPool>().AllCards))
                if (c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare) pool.TryAdd(c.Id.Entry, c);
            // 物差し: 基本の札と呪い。これを足して見込みが上がるようなら、この聞き方は信用できない
            foreach (CardModel c in me.Character.CardPool.AllCards.Where(c => c.Rarity == CardRarity.Basic)) pool.TryAdd(c.Id.Entry, c);
            foreach (string id in new[] { "CLUMSY", "INJURY", "REGRET" }) if (ModelDb.AllCards.FirstOrDefault(c => c.Id.Entry == id) is { } curse) pool.TryAdd(id, curse);
            List<CardModel> mine = me.Deck.Cards.GroupBy(c => c.Id.Entry + (c.IsUpgraded ? "+" : "")).Select(g => g.First()).ToList();
            static string Name(CardModel c) => c.Id.Entry + (c.IsUpgraded ? "+" : "");

            Add("base", Array.Empty<CardModel>());
            foreach ((string id, CardModel c) in pool) Add("+" + id, new[] { c });
            foreach (CardModel x in mine) Add("-" + Name(x), Array.Empty<CardModel>(), x);
            Add("base2", Array.Empty<CardModel>());
            if (!await Ask()) return null;

            List<string> rank = pool.Keys.Where(k => got.ContainsKey("+" + k)).OrderByDescending(k => got["+" + k]).ToList();
            List<string> best = rank.Take(Best).ToList(), some = best.Concat(rank.Skip(rank.Count / 3).Take(Plain)).ToList();
            for (int i = 0; i < some.Count; i++)
                for (int j = i; j < some.Count; j++) Add($"+{some[i]}+{some[j]}", new[] { pool[some[i]], pool[some[j]] });
            foreach (string c in best)
                foreach (CardModel x in mine) Add($"+{c}-{Name(x)}", new[] { pool[c] }, x);
            if (!await Ask()) return null;

            JsonObject o = new() { ["ok"] = before == string.Join(",", me.Deck.Cards.Select(c => c.Id.Entry + (c.IsUpgraded ? "+" : ""))), ["state"] = Stage.Board(d), ["best"] = new JsonArray(best.Select(b => (JsonNode)JsonValue.Create(b)!).ToArray()) };
            JsonObject w = new(), names = new();
            foreach ((string k, double v) in got) w[k] = Math.Round(v, 5);
            foreach ((string id, CardModel c) in pool) names[id] = Labels.Card(c);
            foreach (CardModel x in mine) names[Name(x)] = Labels.Card(x);
            o["win"] = w;
            o["names"] = names;
            o["sec"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
            return o;
        }
    }
}
