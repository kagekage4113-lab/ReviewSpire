using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace CoachTest
{
    /// <summary>ふり返りビューアのための、名前 → 番号の表と、効果の文。ゲームの一覧を読むだけ</summary>
    internal static class Names
    {
        public static Dictionary<string, string> All()
        {
            Dictionary<string, string> o = new();
            foreach (CardModel c in ModelDb.AllCards) try { o.TryAdd(c.Title.TrimEnd('+'), "CARD:" + c.Id.Entry); } catch { }
            foreach (PotionModel p in ModelDb.AllPotions) try { o.TryAdd("POTION " + p.Title.GetFormattedText(), p.Id.Entry); } catch { }
            foreach (EncounterModel e in ModelDb.AllEncounters) try { if (e.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss) o.TryAdd("BOSS " + e.Id.Entry, e.Title.GetFormattedText()); } catch { }
            return o;
        }

        /// <summary>
        /// ゲームの言葉の表から、名前だけを集める(「表:番号.title」→ 名前)。ランを遊んだ時と、見る時の表示言語が違っても、カードなどの名前を変えられるようにするため。
        /// 色などの印は取る(Sts2Coach の Labels と同じ)
        /// </summary>
        public static Dictionary<string, string> Loc(string lang)
        {
            Dictionary<string, string> o = new();
            foreach (string t in new[] { "cards", "relics", "potions", "powers", "monsters", "encounters", "events", "ancients", "enchantments", "modifiers", "characters", "rest_site_ui" })
            {
                string path = $"res://localization/{lang}/{t}.json";
                if (!Godot.FileAccess.FileExists(path)) continue;
                try
                {
                    using JsonDocument d = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
                    foreach (JsonProperty p in d.RootElement.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String && (p.Name.EndsWith(".title", StringComparison.OrdinalIgnoreCase) || p.Name.EndsWith(".name", StringComparison.OrdinalIgnoreCase)))
                            o[t + ":" + p.Name] = Regex.Replace(p.Value.GetString()!, @"\[/?[^\[\]]*\]", "").Replace("\n", " ").Trim();
                }
                catch { }
            }
            return o;
        }

        /// <summary>番号 → 名前(過去のランの画面用)。今のゲームに無い物は、番号のまま</summary>
        public static string Title(string kind, string id)
        {
            try
            {
                string? s = kind switch
                {
                    "card" => ModelDb.GetByIdOrNull<CardModel>(new ModelId("CARD", id))?.Title.TrimEnd('+'),
                    "relic" => ModelDb.GetByIdOrNull<RelicModel>(new ModelId("RELIC", id))?.Title.GetFormattedText(),
                    "potion" => ModelDb.GetByIdOrNull<PotionModel>(new ModelId("POTION", id))?.Title.GetFormattedText(),
                    "encounter" => ModelDb.GetByIdOrNull<EncounterModel>(new ModelId("ENCOUNTER", id))?.Title.GetFormattedText(),
                    "event" => ModelDb.AllEvents.Concat(ModelDb.AllAncients).FirstOrDefault(e => e.Id.Entry == id)?.Title.GetFormattedText(),
                    "character" => ModelDb.GetByIdOrNull<CharacterModel>(new ModelId("CHARACTER", id))?.Title.GetFormattedText(),
                    "rest" => new MegaCrit.Sts2.Core.Localization.LocString("rest_site_ui", $"OPTION_{id}.name").GetFormattedText(),
                    _ => null,
                };
                return string.IsNullOrEmpty(s) ? id : Regex.Replace(s, @"\[/?[^\[\]]*\]", "");
            }
            catch { return id; }
        }

        /// <summary>マウスを乗せた時に出す効果の文。kind は card / relic / potion</summary>
        public static string Tip(string kind, string id, bool up)
        {
            if (kind == "relic") return Plain(ModelDb.GetById<RelicModel>(new ModelId("RELIC", id)).DynamicDescription.GetFormattedText());
            if (kind == "potion") return Plain(ModelDb.GetById<PotionModel>(new ModelId("POTION", id)).DynamicDescription.GetFormattedText());
            CardModel c = ModelDb.GetById<CardModel>(new ModelId("CARD", id));
            if (up) { c = c.ToMutable(); c.UpgradeInternal(true); c.FinalizeUpgradeInternal(); }
            return Plain(c.GetDescriptionForPile(PileType.None));
        }

        // 色の印を取り、絵は文字に置きかえる
        private static string Plain(string s)
        {
            s = Regex.Replace(s, @"\[img[^\]]*\][^\[]*star[^\[]*\[/img\]", "★", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\[img[^\]]*\][^\[]*energy[^\[]*\[/img\]", Sts2Coach.Texts.GameLanguage == "jpn" ? "(エナジー)" : "(Energy)", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\[img[^\]]*\][^\[]*\[/img\]", "");
            return Regex.Replace(s, @"\[/?[a-zA-Z_]+[^\]]*\]", "").Trim();
        }
    }
}
