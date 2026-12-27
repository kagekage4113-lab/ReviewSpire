// spire-mentor (tfriedel, MIT。LICENSE_spire-mentor.txt) の SimCombatHandler.cs から、盤面を書き出す部分だけを抜き出した物。ソロ用
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Handlers;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireMentor;

internal static class EngineState
{
    internal static int ExtraTurnsTakenThisCombat(PlayerCombatState? pcs, CombatState? combatState)
    {
        if (pcs == null || combatState == null)
            return 0;
        return Math.Max(0, pcs.TurnNumber - combatState.RoundNumber);
    }

    internal static int[] CountCardsPlayedThisTurn(CombatState? combatState, Creature? playerCreature)
    {
        var buckets = new int[5];
        if (combatState == null || playerCreature == null)
            return buckets;
        foreach (var entry in CombatManager.Instance.History.CardPlaysStarted)
        {
            if (!entry.HappenedThisTurn(combatState))
                continue;
            if (entry.CardPlay.Card.Owner.Creature != playerCreature)
                continue;
            int idx = entry.CardPlay.Card.Type switch
            {
                CardType.Attack => 0,
                CardType.Skill => 1,
                CardType.Power => 2,
                CardType.Curse => 3,
                CardType.Status => 4,
                _ => -1,
            };
            if (idx >= 0)
                buckets[idx]++;
        }
        return buckets;
    }

    internal static Dictionary<string, object>? BuildCombatState(Player player)
    {
        try
        {
            CombatState? combatState = CombatManager.Instance.DebugOnlyGetState();
            Creature? creature = player.Creature;
            PlayerCombatState? pcs = player.PlayerCombatState;
            RunState? runState = RunManager.Instance.DebugOnlyGetState();
            IReadOnlyList<Creature> foes = combatState?.Enemies ?? new List<Creature>();

            var playerInfo = new Dictionary<string, object>
            {
                ["hp"] = creature?.CurrentHp ?? 0,
                ["max_hp"] = creature?.MaxHp ?? 0,
                ["block"] = creature?.Block ?? 0,
                ["energy"] = pcs?.Energy ?? 0,
                ["max_energy"] = pcs?.MaxEnergy ?? 3,
                ["powers"] = creature?.Powers.Select(SimStateExtractor.SerializePower).ToList()
                             ?? new List<Dictionary<string, object?>>(),
                ["cards_played_this_turn"] = CountCardsPlayedThisTurn(combatState, creature),
                ["shivs_played_this_turn"] = SimCombatLog.ShivsPlayedThisTurn(combatState, creature),
                ["bound_card_played_this_turn"] = false,
                ["ethereal_played_this_combat"] = CombatManager.Instance.History.Entries.OfType<MegaCrit.Sts2.Core.Combat.History.Entries.CardPlayFinishedEntry>().Count(e => e.WasEthereal && e.CardPlay.Card.Owner == player),   // 追加(地底からの引き寄せ)
                ["hp_lost_this_turn"] = SimCombatLog.LostHpThisTurn(creature),
                // History counts a rebuilt board cannot redo (GH #989): Tear
                // Asunder's hits, and the hits a teammate's Gang Up counts.
                ["unblocked_hits_this_combat"] = SimCombatLog.UnblockedHitsThisCombat(creature),
                ["powered_hits_this_turn"] = SimCombatLog.PoweredHitsThisTurn(creature, foes),
                // Our exhausts: a Midnight entering combat counts everyone's.
                ["cards_exhausted_this_combat"] = SimCombatLog.CardsExhaustedThisCombat(creature),
                // This turn's exhausts (Evil Eye) and card block gains
                // (Unmovable), which a rebuilt board cannot recount (GH #989).
                ["cards_exhausted_this_turn"] = SimCombatLog.CardsExhaustedThisTurn(creature),
                ["card_block_gains_this_turn"] = SimCombatLog.CardBlockGainsThisTurn(creature),
                // Memento Mori's discards, Murder's draws and Supermassive's
                // generated cards, the host's keys (GH #1906).
                ["discards_this_turn"] = SimCombatLog.DiscardsThisTurn(creature),
                ["cards_drawn_this_combat"] = SimCombatLog.CardsDrawnThisCombat(creature),
                ["cards_generated_this_combat"] = SimCombatLog.CardsGeneratedThisCombat(creature),
                // Gold Axe's finished plays, the host's key (GH #1907).
                ["card_plays_finished_this_combat"] = SimCombatLog.CardPlaysFinishedThisCombat(creature),
                // TurnNumber - RoundNumber: the turn-number gates read the
                // turn, and a rebuilt board otherwise sets it to the round.
                ["extra_turns_taken_this_combat"] = ExtraTurnsTakenThisCombat(pcs, combatState),
                // Co-op: who we are on the combat log's card-play rows (`owner`).
                ["net_id"] = player.NetId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                // Our place in the run's player order: who sets up, draws and
                // flushes first each turn (they share the run's shuffle stream).
                ["seat_index"] = runState?.Players.ToList().IndexOf(player) ?? 0,
            };
            try
            {
                if (pcs != null && pcs.Stars >= 0 && player.Character?.Id.Entry == "REGENT")
                    playerInfo["stars"] = pcs.Stars;
            }
            catch (Exception ex)
            {
                Logger.Log($"[SimCombat] Could not read stars: {ex.Message}");
            }

            List<Dictionary<string, object?>> hand = combatState != null && pcs != null
                ? PileType.Hand.GetPile(player).Cards
                    .Select(c => SimStateExtractor.SerializeCard(c, includeLegality: true))
                    .ToList()
                : new List<Dictionary<string, object?>>();

            List<Dictionary<string, object?>> enemies = foes
                .Select(e => SimStateExtractor.SerializeCreature(e))
                .ToList();

            List<Dictionary<string, object?>> orbs = SimStateExtractor.SerializeOrbs(player, out int orbCapacity);

            List<Dictionary<string, object?>> potions = player.PotionSlots
                .Select((potion, slot) => SimStateExtractor.SerializePotionSlot(potion, slot))
                .ToList();

            var state = new Dictionary<string, object>
            {
                ["type"] = "combat_action",
                ["player"] = playerInfo,
                ["hand"] = hand,
                ["draw_pile"] = SimStateExtractor.SerializePile(pcs?.DrawPile),
                ["discard_pile"] = SimStateExtractor.SerializePile(pcs?.DiscardPile),
                ["exhaust_pile"] = SimStateExtractor.SerializePile(pcs?.ExhaustPile),
                // A card whose OnPlay awaits a selection sits in the play pile
                // until the pick resolves; a board serialized during that
                // screen must still show it.
                ["play_pile"] = SimStateExtractor.SerializePile(pcs?.PlayPile),
                ["enemies"] = enemies,
                ["orbs"] = orbs,
                ["orb_capacity"] = orbCapacity,
                ["pets"] = SimStateExtractor.SerializePets(player),
                ["potions"] = potions,
                ["available_actions"] = GetAvailableActions(potions),
                ["draw_pile_count"] = pcs?.DrawPile?.Cards.Count ?? 0,
                ["discard_pile_count"] = pcs?.DiscardPile?.Cards.Count ?? 0,
                ["exhaust_pile_count"] = pcs?.ExhaustPile?.Cards.Count ?? 0,
                ["round"] = combatState?.RoundNumber ?? 0,
                ["room_type"] = runState?.CurrentRoom?.RoomType.ToString() ?? "Combat",
                ["allies"] = new List<Dictionary<string, object?>>(),
            };

            // The fight's encounter (ModelId.Entry, e.g. "TUNNELER_WEAK"): the
            // Instinct student reads it, and without it the advice can differ
            // from the net's own play (GH #1197).
            string? encounterId = combatState?.Encounter?.Id?.Entry;
            if (!string.IsNullOrEmpty(encounterId))
                state["encounter_id"] = encounterId;

            SimStateExtractor.ApplyEnvelope(state, runState, player);
            return state;
        }
        catch (Exception ex)
        {
            Logger.Log($"[SimCombat] Could not build combat state: {ex}");
            return null;
        }
    }

    private static List<string> GetAvailableActions(IEnumerable<Dictionary<string, object?>> potions)
    {
        var actions = new List<string> { "PLAY", "END_TURN" };
        if (potions.Any(p => p.TryGetValue("can_use", out object? canUse) && canUse is true))
            actions.Add("POTION");
        return actions;
    }
}

// 使わない部品の代わり
internal static class SimMp { public static bool IsMultiplayer => false; public static int PlayerCount => 1; }
internal static class MainFile { public const string ModVersion = "coach"; }
internal static class SimAutoSlayer { public static bool IsFirstOfDoubleBoss(params object?[] _) => false; }
internal static class SimProtocolHelpers { private static long _n; public static long NextStateId() => System.Threading.Interlocked.Increment(ref _n); }
internal static class SimGameApi { public static object RunSeed(RunRngSet rng) => rng.Seed; public static int Counter(MegaCrit.Sts2.Core.Random.Rng rng) => rng._counter; }
internal static class Logger { private static readonly HashSet<string> Seen = new(); public static void Log(string s) { if (Seen.Add(s) && Seen.Count < 50) Godot.GD.Print("[engine state] " + s); } }
internal static class NonCombatBridgeProtocol { public const string BossRelicState = "boss_relic"; public const string CardBundleState = "card_bundle"; public const string CardRewardState = "card_reward"; public const string CardSelectState = "card_select"; public const string CrystalSphereState = "crystal_sphere"; public const string EventState = "event"; public const string RestSiteState = "rest_site"; public const string RewardScreenState = "reward_screen"; public const string ShopState = "shop"; public const string TreasureState = "treasure"; public const string TypeField = "type"; }
