using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-31 このMODを入れる前に遊んだランの採点。ゲームの対戦履歴(.run)から、階ごとの盤面を組み立て直す。
    /// 履歴にあるのは、階ごとの HP・お金・札とレリックとポーションの出入り。地図・ボスは、ランのシードからゲームと同じ順番で作り直す(どちらも、その場でプレイヤーに見えていた物だけを使う)。
    /// </summary>
    internal sealed class Past
    {
        internal sealed class Step
        {
            public int Floor, Act, Row;
            public MapPointHistoryEntry Entry = null!;
            public PlayerMapPointHistoryEntry Mine = null!;
            public List<SerializableCard> Deck = new();
            public List<SerializableRelic> Relics = new();
            public List<ModelId> Potions = new();
            public int Slots, Cuts;      // ポーションの枠、店で札を消した回数(値段が上がっていく)
        }

        public readonly RunHistory H;
        public readonly RunHistoryPlayer Me;
        public readonly List<Step> Steps = new();
        public readonly List<string> Notes = new();      // 組み立てで合わなかった所
        private RunState _new = null!;                   // ランの始まりの形
        private readonly Dictionary<int, ActMap> _maps = new();
        private readonly Dictionary<int, List<MapCoord>?> _roads = new();
        private readonly List<int> _jumps = new();       // 羽の靴で飛んだ階
        public bool Other;                               // 本物と同じ地図が作れなかった

        public Past(RunHistory h)
        {
            H = h;
            Me = h.Players[0];
            Start();
            Walk();
        }

        private static MigrationManager? _move;

        /// <summary>.run を読む。古い版の物は、ゲームの読み替え(名前の変わった札など)を通す。ファイルには何も書かない(ゲームの LoadRunHistory は、壊れていると直した物を書くので使わない)</summary>
        public static RunHistory Read(string path)
        {
            MigratingData d = new(System.IO.File.ReadAllText(path));
            _move ??= new MigrationManager(null!);
            return d.GetAs<int>("schema_version") < _move.GetLatestVersion<RunHistory>() ? _move.MigrateDataSequentially<RunHistory>(d).ToObject<RunHistory>() : d.ToObject<RunHistory>();
        }

        private static bool Known(ModelId? id) => id != null && ModelDb.GetByIdOrNull<AbstractModel>(id) != null;     // 前の版にだけあった札などは、今のゲームに無い

        /// <summary>
        /// ゲームの計算の中には「今遊んでいるラン」のアセンションを見る物がある(地図のエリートの数など)。組み立てたランを、その間だけ今のランに見せて、必ず戻す。
        /// 途中で画面やゲームの処理が動かないように、中では待たない
        /// </summary>
        internal static T Inside<T>(RunState run, Func<T> work)
        {
            RunManager m = RunManager.Instance;
            if (m.State != null) throw new InvalidOperationException("ランの途中では調べない");
            AscensionManager old = m.AscensionManager;
            try { (m.State, m.AscensionManager) = (run, new AscensionManager(run.GameMode, run.AscensionLevel)); return work(); }
            finally { (m.State, m.AscensionManager) = (null, old); }
        }

        // ---- ランの始まり(RunManager の InitializeNewRun → GenerateRooms と同じ順番で乱数を使う) ----
        private void Start()
        {
            List<ActModel> acts = H.Acts.Select(a => ModelDb.GetById<ActModel>(a).ToMutable()).ToList();
            // Player.CreateForNewRun と同じ物を作る。ただし、あちらはレリックを「見た」と本物のセーブに書くので、使わない
            CharacterModel who = ModelDb.GetById<CharacterModel>(Me.Character);
            Player p = new(who, 1uL, who.StartingHp, who.StartingHp, who.MaxEnergy, who.StartingGold, 3, who.BaseOrbSlotCount, new RelicGrabBag(), UnlockState.all);
            p.PopulateStartingDeck();
            p.PopulateRelics(who.StartingRelics.Select(r => { RelicModel m = r.ToMutable(); m.FloorAddedToDeck = 1; return m; }).ToList());
            _new = RunState.CreateForNewRun(new[] { p }, acts, H.Modifiers.Select(ModifierModel.FromSerializable).ToList(), H.GameMode, H.IsCustomGame, H.Ascension, H.Seed);
            Rng up = _new.Rng.UpFront;
            _new.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(_new.UnlockState), up);
            p.PopulateRelicGrabBagIfNecessary(up);
            AscensionManager asc = new(H.GameMode, H.Ascension);
            asc.ApplyEffectsTo(p);
            List<AncientEventModel> old = _new.UnlockState.SharedAncients.ToList().UnstableShuffle(up);
            foreach (ActModel a in acts.Skip(1))
            {
                List<AncientEventModel> some = old.Take(up.NextInt(old.Count + 1)).ToList();
                old = old.Except(some).ToList();
                a.SetSharedAncientSubset(some);
            }
            for (int i = 0; i < acts.Count; i++)
            {
                ActModel a = acts[i];
                a.GenerateRooms(_new);
                if (i == acts.Count - 1 && asc.HasLevel(AscensionLevel.DoubleBoss)) a.SetSecondBossEncounter(up.NextItem(a.AllBossEncounters.Where(e => e.Id != a.BossEncounter.Id))!);
            }
            for (int i = 0; i < acts.Count && i < H.MapPointHistory.Count; i++) Boss(acts[i], H.MapPointHistory[i]);
        }

        // 戦ったボスは履歴の方が正しい(遊んだ時の解放の具合や、ゲームの版で変わるため)
        private void Boss(ActModel a, List<MapPointHistoryEntry> way)
        {
            List<EncounterModel> met = way.Where(e => e.MapPointType == MapPointType.Boss).SelectMany(e => e.Rooms).Where(r => r.ModelId is { } id && Known(id)).Select(r => ModelDb.GetById<EncounterModel>(r.ModelId!)).ToList();
            if (met.Count > 0 && met[0].Id != a.BossEncounter.Id) { Notes.Add($"ボス {a.Id.Entry}: 作った {a.BossEncounter.Id.Entry} 本物 {met[0].Id.Entry}"); a.SetBossEncounter(met[0]); }
            if (met.Count > 1 && a.HasSecondBoss && met[1].Id != a.SecondBossEncounter!.Id) { Notes.Add($"2体目 {a.Id.Entry}"); a.SetSecondBossEncounter(met[1]); }
        }

        // ---- 札・レリック・ポーションの出入りを、階の順にたどる ----
        private static SerializableCard Copy(SerializableCard c) => new() { Id = c.Id, CurrentUpgradeLevel = c.CurrentUpgradeLevel, Enchantment = c.Enchantment, Props = c.Props, FloorAddedToDeck = c.FloorAddedToDeck };

        private static SerializableCard? Take(List<SerializableCard> deck, SerializableCard x)
        {
            SerializableCard? c = deck.FirstOrDefault(c => c.Id == x.Id && c.CurrentUpgradeLevel == x.CurrentUpgradeLevel && c.FloorAddedToDeck == x.FloorAddedToDeck)
                ?? deck.FirstOrDefault(c => c.Id == x.Id && c.FloorAddedToDeck == x.FloorAddedToDeck) ?? deck.FirstOrDefault(c => c.Id == x.Id);
            if (c != null) deck.Remove(c);
            return c;
        }

        private void Walk()
        {
            SerializablePlayer first = _new.Players[0].ToSerializable();
            List<SerializableCard> deck = first.Deck.Select(Copy).ToList();
            foreach (SerializableCard c in deck) c.FloorAddedToDeck ??= 1;
            List<SerializableRelic> relics = first.Relics.ToList(), last = Me.Relics.ToList();
            List<ModelId> potions = new();
            int slots = first.MaxPotionSlotCount, n = 0, cuts = 0;
            HashSet<ModelId> gone = H.MapPointHistory.SelectMany(a => a).SelectMany(e => e.PlayerStats[0].RelicsRemoved).ToHashSet();
            for (int a = 0; a < H.MapPointHistory.Count; a++)
                for (int r = 0; r < H.MapPointHistory[a].Count; r++)
                {
                    n++;
                    MapPointHistoryEntry e = H.MapPointHistory[a][r];
                    PlayerMapPointHistoryEntry s = e.PlayerStats[0];
                    foreach (SerializableCard c in s.CardsGained) { SerializableCard x = Copy(c); x.FloorAddedToDeck = n; deck.Add(x); }
                    foreach (CardTransformationHistoryEntry t in s.CardsTransformed) { if (Take(deck, t.OriginalCard) == null) Notes.Add($"{n}階 変化の元が無い {t.OriginalCard.Id}"); deck.Add(Copy(t.FinalCard)); }
                    foreach (ModelId u in s.UpgradedCards) if ((deck.FirstOrDefault(c => c.Id == u && c.CurrentUpgradeLevel == 0) ?? deck.FirstOrDefault(c => c.Id == u)) is { } x) x.CurrentUpgradeLevel++; else Notes.Add($"{n}階 強化の先が無い {u}");
                    foreach (ModelId u in s.DowngradedCards) if (deck.FirstOrDefault(c => c.Id == u && c.CurrentUpgradeLevel > 0) is { } x) x.CurrentUpgradeLevel--; else Notes.Add($"{n}階 弱化の先が無い {u}");
                    foreach (CardEnchantmentHistoryEntry c in s.CardsEnchanted) if ((deck.FirstOrDefault(x => x.Id == c.Card.Id && x.Enchantment == null && x.FloorAddedToDeck == c.Card.FloorAddedToDeck) ?? deck.FirstOrDefault(x => x.Id == c.Card.Id)) is { } y) y.Enchantment = c.Card.Enchantment; else Notes.Add($"{n}階 エンチャントの先が無い {c.Card.Id}");
                    foreach (SerializableCard c in s.CardsRemoved) if (Take(deck, c) == null) Notes.Add($"{n}階 消した札が無い {c.Id}");
                    List<SerializableRelic> now = n == 1 ? last.Where(x => x.FloorAddedToDeck == 1 && relics.All(y => y.Id != x.Id)).ToList() : last.Where(x => x.FloorAddedToDeck == n).ToList();
                    relics.AddRange(now);
                    foreach (ModelChoiceHistoryEntry c in s.RelicChoices.Where(c => c.wasPicked && gone.Contains(c.choice) && now.All(x => x.Id != c.choice))) relics.Add(new SerializableRelic { Id = c.choice, FloorAddedToDeck = n });
                    foreach (ModelId g in s.RelicsRemoved) if (relics.FirstOrDefault(x => x.Id == g) is { } x) relics.Remove(x); else Notes.Add($"{n}階 無くなったレリックが無い {g}");
                    if (e.Rooms.Any(q => q.RoomType == RoomType.Shop)) cuts += s.CardsRemoved.Count;
                    potions.AddRange(s.PotionChoices.Where(c => c.wasPicked).Select(c => c.choice));
                    foreach (ModelId g in s.PotionUsed.Concat(s.PotionDiscarded)) if (!potions.Remove(g)) Notes.Add($"{n}階 使ったポーションが無い {g}");
                    if (now.Any(x => x.Id!.Entry is "POTION_BELT" or "ALCHEMICAL_COFFER" or "PHIAL_HOLSTER")) slots = Math.Max(slots, Me.MaxPotionSlotCount);
                    slots = Math.Max(slots, potions.Count);
                    Steps.Add(new Step { Floor = n, Act = a, Row = r, Entry = e, Mine = s, Deck = deck.Select(Copy).ToList(), Relics = relics.ToList(), Potions = potions.ToList(), Slots = slots, Cuts = cuts });
                }
        }

        // ---- その階を終えた時の盤面 ----
        public SerializableRun Save(Step t, List<SerializableCard>? deck = null)
        {
            Player p0 = _new.Players[0];
            SerializablePlayer p = p0.ToSerializable();
            (p.CurrentHp, p.MaxHp, p.Gold, p.MaxPotionSlotCount) = (Math.Max(1, t.Mine.CurrentHp), t.Mine.MaxHp, t.Mine.CurrentGold, t.Slots);
            p.ExtraFields.CardShopRemovalsUsed = t.Cuts;
            p.Deck = (deck ?? t.Deck).Where(c => Known(c.Id!)).Select(Copy).ToList();
            p.Relics = Back(t.Relics.Where(r => Known(r.Id!)).ToList(), t);
            p.Potions = t.Potions.Where(x => Known(x)).Select((x, i) => new SerializablePotion { Id = x, SlotIndex = i }).ToList();
            List<List<MapPointHistoryEntry>> way = H.MapPointHistory.Take(t.Act + 1).Select((a, i) => i < t.Act ? a.ToList() : a.Take(t.Row + 1).ToList()).ToList();
            return new SerializableRun
            {
                Acts = _new.Acts.Select(a => a.ToSave()).ToList(), Modifiers = H.Modifiers, CurrentActIndex = t.Act, GameMode = H.GameMode, IsCustomGame = H.IsCustomGame, Ascension = H.Ascension,
                EventsSeen = way.SelectMany(a => a).SelectMany(e => e.Rooms).Where(r => r.RoomType == RoomType.Event && r.ModelId is { } id && Known(id)).Select(r => r.ModelId!).Distinct().ToList(),
                SerializableOdds = _new.Odds.ToSerializable(), SerializableSharedRelicGrabBag = _new.SharedRelicGrabBag.ToSerializable(), Players = new List<SerializablePlayer> { p }, SerializableRng = _new.Rng.ToSerializable(),
                MapPointHistory = way, ExtraFields = _new.ExtraFields.ToSerializable(), VisitedMapCoords = new List<MapCoord>(),
            };
        }

        public RunState At(Step t, SerializableRun? as_ = null, List<SerializableCard>? deck = null)
        {
            RunState run = RunState.FromSerializable(as_ ?? Save(t, deck));
            Finish(run, t, as_ == null);
            return run;
        }

        // セーブの形に無い物を足す: 地図と今いる所、羽の靴の残り、溶けた印、「?」の確率
        private void Finish(RunState run, Step t, bool built = true)
        {
            Road(run, t);
            if (built) foreach (WingedBoots w in run.Players[0].Relics.OfType<WingedBoots>()) w.TimesUsed = Math.Min(w.TimesUsed, _jumps.Count(j => j <= t.Floor));
            foreach (RelicModel r in run.Players[0].Relics.Where(r => r.IsMelted)) r.Status = RelicStatus.Disabled;     // 溶けた時の印は、セーブには残らない
            Odds(run, run.Map, t);
        }

        /// <summary>
        /// 層のボスを倒した後。その層の地図にはもう行き先が無いので、AIが次に見る画面 = 次の層の入口(古き者が、レリックを選ばせる所)を作る。
        /// 出たレリックは履歴に残っている。入口でゲームが回復する分も足す(BeforeEventStarted と同じ)。次の層が履歴に無い・入口が違う形なら null
        /// </summary>
        public (RunState Run, EventModel Door)? Gate(Step t, List<SerializableCard>? deck = null)
        {
            Step? first = Steps.FirstOrDefault(x => x.Act == t.Act + 1);
            if (first == null || first.Floor != t.Floor + 1 || first.Mine.AncientChoices.Count == 0 || first.Entry.Rooms.FirstOrDefault()?.ModelId is not { } id || ModelDb.GetByIdOrNull<AncientEventModel>(id) is not { } plain) return null;
            SerializableRun s = Save(t, deck);
            s.CurrentActIndex = first.Act;
            s.MapPointHistory = H.MapPointHistory.Take(t.Act + 1).Select(a => a.ToList()).Append(new List<MapPointHistoryEntry> { first.Entry }).ToList();
            int lost = s.Players[0].MaxHp - s.Players[0].CurrentHp;
            s.Players[0].CurrentHp += H.Ascension >= (int)AscensionLevel.WearyTraveler ? (int)(lost * 0.8m) : lost;
            RunState run = RunState.FromSerializable(s);
            Finish(run, first);
            AncientEventModel door = (AncientEventModel)plain.ToMutable();
            Player me = run.Players[0];
            door.Owner = me;
            List<EventOption> o = new();
            foreach (AncientChoiceHistoryEntry c in first.Mine.AncientChoices)
            {
                string[] key = c.Title.LocEntryKey.Split('.');        // 「レリックの番号.title」。海ガラスだけ「SEA_GLASS.キャラ.title」
                if (ModelDb.GetByIdOrNull<RelicModel>(new ModelId("RELIC", key[0])) is not { } r) return null;
                RelicModel m = r.ToMutable();
                m.Owner = me;
                if (m is SeaGlass g && key.Length > 2) g.CharacterId = new ModelId("CHARACTER", key[1]);
                o.Add(door.RelicOption(m));
            }
            door.Description = door.InitialDescription;
            door._currentOptions = o;
            return (run, door);
        }

        private void Road(RunState run, Step t)
        {
            if (!_maps.TryGetValue(t.Act, out ActMap? map))
            {
                map = Inside(run, () => Hook.ModifyGeneratedMap(run, run.Act.CreateMap(run, replaceTreasureWithElites: false), t.Act));
                _maps[t.Act] = map;
                List<int> jumps = new();
                _roads[t.Act] = Road(map, H.MapPointHistory[t.Act], Me.Relics.Where(r => r.Id!.Entry == "WINGED_BOOTS").Sum(r => r.Props?.ints?.FirstOrDefault(x => x.name == "TimesUsed").value ?? 0), jumps);
                int f0 = Steps.First(x => x.Act == t.Act).Floor;
                _jumps.AddRange(jumps.Select(j => f0 + j));
                if (_roads[t.Act] == null) { Other = true; Notes.Add($"{t.Act + 1}層の地図が、通った道と合わない"); _roads[t.Act] = Near(map, H.MapPointHistory[t.Act]); }
            }
            run.Map = map;
            run._currentRooms.Add(new Place(t.Entry.Rooms.LastOrDefault()?.RoomType ?? RoomType.Unassigned));
            if (_roads[t.Act] is { } road) foreach (MapCoord c in road.Take(t.Row + 1)) run.AddVisitedMapCoord(c);
            run.ActFloor = t.Row + 1;                      // この層の何階目か(AIはこれも見ている)
        }

        /// <summary>
        /// 「?」の中身の確率。ゲームでは、出なかった種類が「?」に入るたびに少しずつ上がり、層が変わると戻る(UnknownMapPointOdds.Roll)。通った「?」の中身は履歴にあるので、同じ足し算をやり直す
        /// </summary>
        private void Odds(RunState run, ActMap map, Step t)
        {
            UnknownMapPointOdds odds = run.Odds.UnknownMapPoint;
            List<MapPointHistoryEntry> way = H.MapPointHistory[t.Act];
            for (int i = 0; i <= t.Row; i++)
            {
                if (way[i].MapPointType != MapPointType.Unknown || way[i].Rooms.Count == 0 || i >= _roads[t.Act]!.Count) continue;
                RoomType got = way[i].Rooms[0].RoomType;
                IReadOnlySet<MapPoint> next = _roads[t.Act] is { } road && map.GetPoint(road[i]) is { } at ? at.Children : new HashSet<MapPoint>();
                HashSet<RoomType> no = RunManager.BuildRoomTypeBlacklist(i > 0 ? way[i - 1] : null, next);
                foreach ((RoomType k, float b) in odds._baseOdds.ToList()) odds._nonEventOdds[k] = k == got ? b : no.Contains(k) ? odds._nonEventOdds[k] : odds._nonEventOdds[k] + b;
            }
        }

        // 戦った数(その階まで)。途中の値を割り振る目盛りに使う
        private int Fights(int from, int to) => Steps.Where(x => x.Floor > from && x.Floor <= to).Sum(x => x.Entry.Rooms.Count(r => r.RoomType is RoomType.Monster or RoomType.Elite or RoomType.Boss));

        /// <summary>
        /// レリックの「数えている数」は、履歴には最後の値しか残っていない。手に入れてから最後までの戦闘の数で割り振って、その階の値にする(まだ使っていないのに、使い切った物に見えないように)。
        /// 「使った」の印は、いつ使ったか分からないので、最後の階まで使っていないことにする。溶けたおもちゃは、おもちゃ箱の決まり(何戦かごとに、先頭から1つ)で数える
        /// </summary>
        private List<SerializableRelic> Back(List<SerializableRelic> relics, Step t)
        {
            int end = Steps[^1].Floor, melted = 0;
            SerializableRelic? box = relics.FirstOrDefault(r => r.Id!.Entry == "TOY_BOX");
            if (box != null) melted = Fights(box.FloorAddedToDeck ?? 1, t.Floor) / Math.Max(1, ModelDb.GetById<RelicModel>(box.Id!).DynamicVars["Combats"].IntValue);
            List<SerializableRelic> o = new();
            foreach (SerializableRelic r in relics)
            {
                if (r.Props == null) { o.Add(r); continue; }
                int from = r.FloorAddedToDeck ?? 1, all = Fights(from, end);
                double far = t.Floor >= end || all == 0 ? 1 : (double)Fights(from, t.Floor) / all;
                SavedProperties q = new() { strings = r.Props.strings, intArrays = r.Props.intArrays, modelIds = r.Props.modelIds, cards = r.Props.cards, cardArrays = r.Props.cardArrays };
                RelicModel fresh = ModelDb.GetById<RelicModel>(r.Id!);
                q.ints = r.Props.ints?.Select(x => Counts(x.name) && fresh.GetType().GetProperty(x.name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(fresh) is int zero ? new SavedProperties.SavedProperty<int>(x.name, Exact(r, x.name, x.value, t) ?? (int)Math.Round(zero + (x.value - zero) * far)) : x).ToList();
                bool wax = r.Props.bools?.Any(x => x.name == "IsWax" && x.value) == true;
                q.bools = r.Props.bools?.Where(x => x.name is "IsWax" or "IsMelted" || t.Floor >= end).Select(x => x.name == "IsMelted" && t.Floor < end ? new SavedProperties.SavedProperty<bool>(x.name, wax && melted > 0) : x).ToList();
                if (wax && melted > 0) melted--;
                o.Add(new SerializableRelic { Id = r.Id, FloorAddedToDeck = r.FloorAddedToDeck, Props = q });
            }
            return o;
        }

        // 履歴から正しい数が出せる物
        private int? Exact(SerializableRelic r, string name, int last, Step t)
        {
            if (r.Id!.Entry == "WINGED_BOOTS") return last;      // 地図の道から数える(At)
            if (r.Id!.Entry != "SILVER_CRUCIBLE") return null;
            IEnumerable<Step> way = Steps.Where(x => x.Floor >= (r.FloorAddedToDeck ?? 1) && x.Floor <= t.Floor);
            return Math.Min(last, name == "TimesUsed" ? way.Count(x => x.Mine.CardChoices.Count > 0) : way.Count(x => x.Entry.Rooms.Any(q => q.RoomType == RoomType.Treasure)));
        }

        private static bool Counts(string name) => name.EndsWith("Seen") || name.EndsWith("Used") || name.EndsWith("Entered") || name.EndsWith("Left") || name.EndsWith("Lifted") || name.EndsWith("Finished") || name.EndsWith("Defeated") || name.EndsWith("Sacrificed") || name.EndsWith("Count");

        // その階の部屋。AIには「今いる部屋の種類」も見せているので、種類だけの入れ物を置く
        private sealed class Place : AbstractRoom
        {
            private readonly RoomType _type;
            public Place(RoomType type) => _type = type;
            public override RoomType RoomType => _type;
            public override ModelId? ModelId => null;
            public override Task EnterInternal(IRunState? runState, bool isRestoringRoomStackBase) => Task.CompletedTask;
            public override Task Exit(IRunState? runState) => Task.CompletedTask;
            public override Task Resume(AbstractRoom exitedRoom, IRunState? runState) => Task.CompletedTask;
        }

        /// <summary>
        /// 通った部屋の種類の並びに合う道。履歴に列の番号は無いので、合う道が2つ以上ある時は、先に見つかった方。
        /// 羽の靴を持っている間は、つながっていない所へも行ける(wings = その回数)。飛んだ所は jumps に入れる
        /// </summary>
        private static List<MapCoord>? Road(ActMap map, List<MapPointHistoryEntry> way, int wings, List<int> jumps)
        {
            List<MapCoord> o = new();
            bool Go(MapPoint p, int i, int left)
            {
                if (p.PointType != way[i].MapPointType) return false;
                o.Add(p.coord);
                if (i + 1 >= way.Count) return true;
                List<MapPoint> next = p.Children.OrderBy(c => c.coord.col).ToList();
                if (ReferenceEquals(p, map.BossMapPoint) && map.SecondBossMapPoint != null && !next.Contains(map.SecondBossMapPoint)) next.Add(map.SecondBossMapPoint);
                foreach (MapPoint c in next) if (Go(c, i + 1, left)) return true;
                if (left > 0 && i > 0)
                    foreach (MapPoint c in map.GetPointsInRow(p.coord.row + 1).Where(c => !next.Contains(c)))
                    {
                        jumps.Add(i + 1);
                        if (Go(c, i + 1, left - 1)) return true;
                        jumps.RemoveAt(jumps.Count - 1);
                    }
                o.RemoveAt(o.Count - 1);
                return false;
            }
            if (map.StartingMapPoint == null || way.Count == 0) return null;
            for (int n = 0; n <= wings; n++) if (Go(map.StartingMapPoint, 0, n)) return o;      // 飛んだ回数が少ない道から
            return null;
        }

        /// <summary>地図の作り方が違う前の版(0.111 まで)のランでは、同じ地図は作れない。今の版の地図の中から、通った部屋の種類が一番よく合う道を代わりに使う</summary>
        private static List<MapCoord> Near(ActMap map, List<MapPointHistoryEntry> way)
        {
            Dictionary<(MapPoint, int), (int, MapPoint?)> done = new();
            (int, MapPoint?) Best(MapPoint p, int i)
            {
                if (done.TryGetValue((p, i), out (int, MapPoint?) v)) return v;
                (int n, MapPoint? to) = (0, null);
                if (i + 1 < way.Count)
                    foreach (MapPoint c in p.Children.OrderBy(c => c.coord.col)) { int m = Best(c, i + 1).Item1; if (to == null || m > n) (n, to) = (m, c); }
                return done[(p, i)] = (n + (p.PointType == way[i].MapPointType ? 1 : 0), to);
            }
            List<MapCoord> o = new();
            int k = 0;
            for (MapPoint? p = map.StartingMapPoint; p != null; p = Best(p, k++).Item2) o.Add(p.coord);
            return o;
        }
    }
}
