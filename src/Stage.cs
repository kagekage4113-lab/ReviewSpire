using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-25 配信・観戦用: 1手打つ前に、盤面と「これから打つ手」を 127.0.0.1 の Python(play.py) へ1行のJSONで送り、「進んでよい」の返事を待つ。
    /// 返事が来ない・つながらない時は、少し間を置いてそのまま進む(画面やしゃべりが壊れても、ゲームは止まらない)。
    /// 盤面には、人間のプレイヤーに見えない物(山札の順番など)は入れない。
    /// </summary>
    internal sealed class Stage
    {
        private readonly int _port;
        private readonly double _limit;
        private TcpClient? _tcp;
        private StreamReader? _in;
        private StreamWriter? _outp;
        private long _id;
        private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public Stage(int port, double limit) { _port = port; _limit = limit; }

        public bool On => _port > 0;

        /// <summary>送って、返事を待つ。false = 返事が無かった</summary>
        public async Task<bool> Tell(JsonObject msg, Func<Func<bool>, double, Task<bool>> until)
        {
            if (!On) return true;
            try
            {
                Task<bool> t = Exchange(msg);
                if (await until(() => t.IsCompleted, _limit) && t.IsCompletedSuccessfully && t.Result) return true;
                _ = t.ContinueWith(x => _ = x.Exception);   // (後から失敗しても騒がない)
            }
            catch { }
            Drop();
            return false;
        }

        private async Task<bool> Exchange(JsonObject msg)
        {
            if (_tcp is not { Connected: true })
            {
                Drop();
                TcpClient c = new() { NoDelay = true };
                await c.ConnectAsync("127.0.0.1", _port).ConfigureAwait(false);   // このパソコンの中だけ
                _tcp = c;
                _in = new StreamReader(c.GetStream(), new UTF8Encoding(false));
                _outp = new StreamWriter(c.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            }
            long id = ++_id;
            msg["id"] = id;
            await _outp!.WriteLineAsync(msg.ToJsonString(Plain)).ConfigureAwait(false);
            while (await _in!.ReadLineAsync().ConfigureAwait(false) is { } line)
                if ((long?)JsonNode.Parse(line)?["id"] == id) return true;
            return false;
        }

        private void Drop()
        {
            try { _tcp?.Dispose(); } catch { }
            (_tcp, _in, _outp) = (null, null, null);
        }

        // ---- 盤面(表示に使う分だけ) ----

        private static T Try<T>(Func<T> f, T other) { try { return f(); } catch { return other; } }

        private static string Text(Func<string?> f) => Regex.Replace(Try(f, "") ?? "", @"\[/?[^\[\]]*\]", "").Replace("\n", " ").Trim();

        public static JsonObject Card(CardModel c) => new()
        {
            ["title"] = Sts2Coach.Labels.Card(c), ["id"] = Try(() => c.Id.Entry, ""), ["type"] = Try(() => c.Type.ToString(), ""), ["rarity"] = Try(() => c.Rarity.ToString(), ""),
            ["cost"] = Try(() => c.EnergyCost.GetResolved(), 0), ["costs_x"] = Try(() => c.EnergyCost.CostsX, false), ["star_cost"] = Try(() => c.CurrentStarCost, -1), ["star_x"] = Try(() => c.HasStarCostX, false),
            ["upgraded"] = Try(() => c.IsUpgraded, false),
        };

        private static JsonArray Powers(Creature e) => Try(() => new JsonArray(e.Powers.Select(p => (JsonNode)new JsonObject { ["id"] = Try(() => p.Id.Entry, ""), ["title"] = Text(() => p.Title.GetFormattedText()), ["amount"] = Try(() => p.Amount, 0) }).ToArray()), new JsonArray());

        public static JsonObject Board(Decision? d)
        {
            JsonObject s = new() { ["ok"] = true };
            if (RunManager.Instance.DebugOnlyGetState() is not { } st || st.Players.Count == 0) return s;
            Player me = st.Players[0];
            Creature body = me.Creature;
            s["floor"] = Try(() => st.VisitedMapCoords.Count, 0);
            s["abs_floor"] = st.TotalFloor;
            s["act"] = st.CurrentActIndex + 1;
            s["room_type"] = Try(() => st.CurrentRoom?.RoomType.ToString(), "") ?? "";
            s["character_id"] = Try(() => me.Character.Id.Entry, "");
            s["player"] = new JsonObject { ["hp"] = body.CurrentHp, ["max_hp"] = body.MaxHp, ["block"] = Try(() => body.Block, 0), ["powers"] = Powers(body) };
            s["run"] = new JsonObject
            {
                ["hp"] = body.CurrentHp, ["max_hp"] = body.MaxHp, ["gold"] = me.Gold, ["boss"] = Try(() => st.Act.BossEncounter?.Id.Entry, null),
                ["deck_detail"] = new JsonArray(me.Deck.Cards.Select(c => (JsonNode)Card(c)).ToArray()),
                ["relics"] = new JsonArray(me.Relics.Select(r => (JsonNode)JsonValue.Create(Text(() => r.Title.GetFormattedText()))!).ToArray()),
                ["potions"] = new JsonArray(me.Potions.Where(p => p != null).Select(p => (JsonNode)JsonValue.Create(Text(() => p.Title.GetFormattedText()))!).ToArray()),
            };
            PlayerCombatState? pcs = me.PlayerCombatState;
            bool fight = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress ?? false;
            s["in_combat"] = fight;
            if (fight && pcs != null)
            {
                s["turn"] = Try(() => pcs.TurnNumber, 0);
                s["energy"] = Try(() => pcs.Energy, 0);
                s["stars"] = Try(() => pcs.Stars, 0);
                s["hand"] = new JsonArray(pcs.Hand.Cards.Select(c => (JsonNode)new JsonObject { ["title"] = Sts2Coach.Labels.Card(c), ["cost"] = Try(() => c.EnergyCost.GetResolved(), 0) }).ToArray());
                JsonArray foes = new();
                if (body.CombatState is { } cs)
                    foreach (Creature e in cs.Enemies.Where(e => e.IsAlive))
                        foes.Add(new JsonObject { ["id"] = Try(() => e.ModelId.Entry, ""), ["name"] = Try(() => e.Name, "?"), ["hp"] = e.CurrentHp, ["max_hp"] = e.MaxHp, ["block"] = Try(() => e.Block, 0), ["powers"] = Powers(e) });
                s["enemies"] = foes;
            }
            if (d is { Kind: DecisionKind.Map, Context: MapContext mc })
            {
                JsonArray nodes = new();
                HashSet<(int, int)> seen = new();
                List<MapPoint> all = mc.Map.GetAllMapPoints().Concat(mc.Travelable).ToList();
                for (int i = 0; i < all.Count; i++)
                {
                    MapPoint p = all[i];
                    if (!seen.Add((p.coord.row, p.coord.col))) continue;
                    all.AddRange(p.Children);
                    nodes.Add(new JsonObject { ["row"] = p.coord.row, ["col"] = p.coord.col, ["type"] = p.PointType.ToString(), ["children"] = new JsonArray(p.Children.Select(k => (JsonNode)new JsonArray(k.coord.row, k.coord.col)).ToArray()) });
                }
                s["nodes"] = nodes;
                s["choices"] = new JsonArray(mc.Travelable.Select(p => (JsonNode)new JsonArray(p.coord.row, p.coord.col)).ToArray());
                if (st.VisitedMapCoords.Count > 0) { MapCoord c = st.VisitedMapCoords[^1]; s["current"] = new JsonArray(c.row, c.col); }
            }
            if (d is { Kind: DecisionKind.CardReward, Context: CardRewardContext rc }) s["cards"] = new JsonArray(rc.Options.Select(o => (JsonNode)Card(o.Card)).ToArray());
            if (d is { Kind: DecisionKind.Event, Context: EventContext ev })
            {
                s["event"] = new JsonObject { ["id"] = ev.EventId, ["title"] = Text(() => ev.Event.Title.GetFormattedText()), ["ancient"] = ev.IsAncient, ["finished"] = ev.Finished };
            }
            if (d is { Context: CardSelectContext sc }) s["select_kind"] = sc.Kind.ToString();
            return s;
        }

        /// <summary>これから打つ手の材料</summary>
        public static JsonObject Pick(Decision d, int row)
        {
            LegalAction a = d.Actions[row];
            JsonObject o = new() { ["kind"] = d.Kind.ToString(), ["verb"] = a.Verb.ToString(), ["src"] = a.Source.Kind.ToString(), ["pick"] = Sts2Coach.Labels.Of(d, row) };
            switch (a.Source.Kind)
            {
                case RefKind.Card: o["card"] = Card(a.Source.Card); break;
                case RefKind.MapPoint: o["node"] = new JsonArray(a.Source.MapPoint.coord.row, a.Source.MapPoint.coord.col); o["node_type"] = a.Source.MapPoint.PointType.ToString(); break;
                case RefKind.RestOption: o["rest"] = a.Source.RestOption.OptionId; break;
                case RefKind.ShopEntry: o["cost"] = a.Source.ShopEntry.Cost; break;
            }
            return o;
        }
    }
}
