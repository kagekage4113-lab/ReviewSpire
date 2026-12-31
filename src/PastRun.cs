using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireAdvisor.Advisor;
using SpireAdvisor.Decisions;
using SpireAdvisor.Game;
using SpireHost.Driver;
using Sts2Coach;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-31 対戦履歴のラン1つを採点する(PastView のボタンを押した時だけ動く)。階ごとに、その階を終えた所の盤面を Past で組み立てて、
    /// 地図の画面と同じ形でAIに見せて勝率を聞く。カード報酬は、別の札を取っていた形でも聞く。聞くだけ(peek)で、ゲームのセーブには何も書かない。
    /// </summary>
    internal static class PastRun
    {
        private sealed class Ask { public string Key = ""; public byte[] Frame = Array.Empty<byte>(); public List<(int Row, string Type)> Roads = new(), Gifts = new(); }      // Roads = 次の道、Gifts = 層の入口で選ぶレリック

        /// <summary>Sts2Coach が地図の画面でやるのと同じ手順で、組み立てた盤面をAIに見せる形にする。次の道が無い所(層のボスの後)は null</summary>
        internal static byte[]? Frame(FrameSource frames, RunState run, int episode, int step, List<(int, string)>? roads = null) => Past.Inside(run, () =>
        {
            Decision d = new();
            if (!RoomDecisions.Map(run, new MapContext(), d)) return null;
            EpisodeCounters won = new();
            WinHistory.Fill(run, won);
            d.Episode = new RunContext(run, won);
            RoomDecisions.ExtendPotions(run, run.Players[0], d);
            d.Seal(allowAbandon: false);
            if (roads != null) for (int i = 0; i < d.Actions.Count; i++) if (d.Actions[i].Verb == Verb.Travel) roads.Add((i, d.Actions[i].Source.MapPoint.PointType.ToString()));
            return frames.Encode(d, episode, step, 0);
        });

        /// <summary>次の層の入口(古き者のレリック選び)の形。層のボスの後の勝率を聞くため</summary>
        internal static byte[] Frame(FrameSource frames, (RunState Run, EventModel Door) at, int episode, int step, List<(int, string)>? gifts = null) => Past.Inside(at.Run, () =>
        {
            Decision d = new();
            if (!RoomDecisions.Event(at.Door, at.Run.Players[0], new EventContext(), d)) throw new InvalidOperationException("no option");
            EpisodeCounters won = new();
            WinHistory.Fill(at.Run, won);
            d.Episode = new RunContext(at.Run, won);
            RoomDecisions.ExtendPotions(at.Run, at.Run.Players[0], d);
            d.Seal(allowAbandon: false);
            if (gifts != null) for (int i = 0; i < d.Actions.Count; i++) if (d.Actions[i].Verb == Verb.ChooseOption && at.Door.CurrentOptions[d.Actions[i].Source.Index].Relic is { } r) gifts.Add((i, r.Id.Entry));
            return frames.Encode(d, episode, step, 0);
        });

        /// <summary>採点して、結果を to に書く。返すのは、うまくいかなかった時の訳(うまくいけば "")。still が false になったら、そこでやめる</summary>
        public static async Task<string> Judge(FrameSource frames, int port, string model, string file, string to, Action<int, int> tell, Func<bool> still, Func<Task> next)
        {
            Past p = new(Past.Read(file));
            if (p.H.Players.Count != 1) return "multi";
            await next();
            // 札の報酬: その階を終えた所で、取った札と入れかえて比べる
            List<(Past.Step At, List<CardChoiceHistoryEntry> Cards)> offers = new();
            List<Ask> asks = new();
            JsonObject sets = new();
            int step = 1;
            foreach (Past.Step t in p.Steps)
            {
                if (!still()) return "stop";
                List<CardChoiceHistoryEntry> c = t.Mine.CardChoices;
                if (c.Count is > 0 and <= 8 && c.Count(x => x.wasPicked) <= 1 && t.Entry.Rooms.All(r => r.RoomType != RoomType.Shop)) offers.Add((t, c));      // 店の売り物と、2枚以上取った所は比べない
                Ask a = new() { Key = t.Floor.ToString() };
                // 層のボスの後だけは、次の層の入口で聞く。履歴がそこで終わっている(入口へ進まずにやめた)時は、聞ける形が無い
                byte[]? Shot(List<SerializableCard>? deck, Ask? to1) => p.Gate(t, deck) is { } gate ? Frame(frames, gate, 900000, step++, to1?.Gifts) : Frame(frames, p.At(t, null, deck), 900000, step++, to1?.Roads);
                if (Shot(null, a) is not { } f) { await next(); continue; }
                a.Frame = f;
                asks.Add(a);
                foreach ((Past.Step at, List<CardChoiceHistoryEntry> cards) in offers)
                {
                    SerializableCard? took = cards.FirstOrDefault(x => x.wasPicked).Card;
                    SerializableCard? mine = took == null ? null : t.Deck.LastOrDefault(x => x.Id == took.Id && x.FloorAddedToDeck == at.Floor);
                    if (took != null && mine == null) continue;                    // 取った札が、もう手元に無い
                    int k = mine == null ? -1 : t.Deck.IndexOf(mine);
                    List<string> keys = new();
                    foreach (SerializableCard? x1 in cards.Where(x => !x.wasPicked).Select(x => (SerializableCard?)x.Card).Append(null))
                    {
                        if (x1 == null && took == null) continue;                   // 取らなかった形は、いまの形と同じ
                        if (x1 != null && ModelDb.GetByIdOrNull<CardModel>(x1.Id!) == null) continue;
                        await next();
                        if (!still()) return "stop";
                        List<SerializableCard> deck = t.Deck.ToList();
                        if (k >= 0) deck.RemoveAt(k);
                        if (x1 != null) deck.Insert(k >= 0 ? k : deck.Count, new SerializableCard { Id = x1.Id, CurrentUpgradeLevel = x1.CurrentUpgradeLevel, Enchantment = x1.Enchantment, Props = x1.Props, FloorAddedToDeck = at.Floor });
                        if (Shot(deck, null) is { } g) asks.Add(new Ask { Key = $"{at.Floor}:{(x1 == null ? "SKIP" : Name(x1))}", Frame = g });
                    }
                    sets[at.Floor.ToString()] = new JsonObject { ["at"] = t.Floor, ["took"] = took == null ? null : Name(took), ["cards"] = new JsonArray(cards.Select(x => (JsonNode)JsonValue.Create(Name(x.Card))!).ToArray()) };
                }
                offers.Clear();
                tell(0, asks.Count);
                await next();
            }
            if (asks.Count == 0) return "map";
            Dictionary<string, double> win = new();
            JsonObject roads = new(), gifts = new();
            int done = 0;
            Task work = Task.Run(() =>
            {
                using TcpClient tcp = new() { NoDelay = true };
                tcp.Connect("127.0.0.1", port);
                using NetworkStream s = tcp.GetStream();
                s.ReadTimeout = 90000;
                foreach (Ask a in asks)
                {
                    if (!still()) return;
                    JsonObject r = CoachClient.Exchange(s, new JsonObject { ["op"] = "infer", ["id"] = done, ["game"] = "probe", ["peek"] = true, ["prev_action"] = -1 }, a.Frame);
                    if ((double?)r["pwin"] is not { } w) throw new InvalidDataException((string?)r["error"] ?? "no answer");
                    win[a.Key] = w;
                    if (r["actions"] is JsonArray acts)      // 道: AIが次に進む部屋の種類と、その割合。レリック: 同じ
                    {
                        Dictionary<int, double> prob = acts.ToDictionary(x => (int)x!["row"]!, x => (double)x!["prob"]!);
                        foreach ((List<(int Row, string Type)> from, JsonObject into) in new[] { (a.Roads, roads), (a.Gifts, gifts) })
                        {
                            double all = from.Sum(x => prob.GetValueOrDefault(x.Row));
                            if (from.Count > 1 && all > 0) into[a.Key] = new JsonArray(from.GroupBy(x => x.Type).Select(g => (g.Key, P: g.Sum(x => prob.GetValueOrDefault(x.Row)) / all)).OrderByDescending(x => x.P).Select(x => (JsonNode)new JsonArray(x.Key, Math.Round(x.P, 3))).ToArray());
                        }
                    }
                    done++;
                }
            });
            while (!work.IsCompleted) { tell(done, asks.Count); await next(); }
            await work;
            if (!still()) return "stop";
            JsonObject o = new() { ["v"] = 2, ["model"] = model, ["other"] = p.Other, ["notes"] = new JsonArray(p.Notes.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()), ["win"] = new JsonObject(), ["offers"] = sets, ["roads"] = roads, ["gifts"] = gifts };
            foreach ((string k, double v) in win) o["win"]![k] = Math.Round(v, 5);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to + ".tmp", o.ToJsonString());
            File.Move(to + ".tmp", to, true);
            return "";
        }

        private static string Name(SerializableCard c) => c.Id!.Entry + (c.CurrentUpgradeLevel > 0 ? "+" : "");
    }
}
