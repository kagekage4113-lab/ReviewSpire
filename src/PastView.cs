using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-31 「過去のラン」の窓。このMODを入れる前や、MODなしのセーブで遊んだランを、ゲームの対戦履歴から採点する。ふり返りの画面とは別の窓で、選んだ1つだけを、ボタンを押した時に調べる。
    /// 1手ごとの記録は無いので、見られるのは階ごとの勝率・札の報酬・道だけ。対戦履歴は読むだけ。結果は past の下に残す
    /// </summary>
    internal static partial class Viewer
    {
        /// <summary>ゲームのセーブの場所(steam/番号/(modded/)profileN/saves/history の上)と、結果を置く場所</summary>
        internal static string Saves = "", PastDir = "";

        /// <summary>番号 → 今の言語の名前。kind は card / relic / potion / encounter / event / character</summary>
        internal static Func<string, string, string> Title = (_, id) => id;

        /// <summary>(履歴のファイル, 結果の置き場所, 進み具合, 続けてよいか) → うまくいかなかった訳("" = できた)</summary>
        internal static Func<string, string, Action<int, int>, Func<bool>, Task<string>>? PastJudge;

        /// <summary>AIが今すぐ使えるか</summary>
        internal static Func<bool> PastReady = () => true;

        private sealed class Old
        {
            public string File = "", Key = "", Ch = "", Build = "", Mode = "", Kill = "";
            public bool Mod, Win, Quit, Multi;
            public int Asc, N;
            public DateTime Time;
            public string Save => Path.Combine(PastDir, Key + ".2.json");      // 2 = 結果の形の番号。中身を変えたら上げる(前の結果は、採点し直しになる)
            public bool Done => System.IO.File.Exists(Save);
            public bool Same => Version.TryParse(Build.TrimStart('v').Split('-', '+')[0], out Version? v) && v >= new Version(0, 113, 0);      // 地図の作り方が今と同じ版
        }

        // 階1つ分。w = その階を終えた時の勝率(層のボスの後は、次の層の入口に着いた所)
        private sealed class Spot1
        {
            public int N, Act, Hp, Max, Gold, Hurt, Heal;
            public string Room = "", Mt = "", Enc = "", Next = "";
            public double? W, D;
            public List<(string Id, bool Up)> Got = new(), Lost = new(), Up = new();
            public List<string> Relics = new(), Potions = new(), Used = new(), Rest = new();
            public List<(string Id, double W, bool Took)> Offer = new();
            public List<(string Type, double P)> Road = new();
            public List<(string Id, double P)> Gift = new();      // 層の入口で、AIが選ぶレリック
            public double Gain => Offer.Count > 1 ? Offer[0].W - Offer.First(x => x.Took).W : 0;
        }

        private static readonly Dictionary<string, Old> Olds = new();
        private static readonly object OldLock = new();
        private static bool _judging;

        private static string Tail(string id) => id.Contains('.') ? id[(id.IndexOf('.') + 1)..] : id;

        private static JsonElement Json(string file) { using JsonDocument d = JsonDocument.Parse(File.ReadAllText(file)); return d.RootElement.Clone(); }

        /// <summary>対戦履歴を集める(裏で動く)。前に読んだ物は覚えておく</summary>
        private static void Gather(Func<bool> still, Action<int> tell)
        {
            if (!Directory.Exists(Saves)) return;
            List<string> files = Directory.EnumerateFiles(Saves, "*.run", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "history").OrderByDescending(Path.GetFileNameWithoutExtension).ToList();
            int n = 0;
            foreach (string f in files)
            {
                if (!still()) return;
                lock (OldLock) if (Olds.ContainsKey(f)) continue;
                try
                {
                    JsonElement d = Json(f), me = L(P(d, "players"))[0];
                    string profile = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(f)))) ?? "", stem = Path.GetFileNameWithoutExtension(f);
                    bool mod = f.Replace('\\', '/').Contains("/modded/");
                    Old o = new()
                    {
                        File = f, Key = $"{stem}_{(mod ? "mod" : "std")}_{profile}", Ch = Tail(S(P(me, "character"))), Build = S(P(d, "build_id")), Mode = S(P(d, "game_mode")).ToLowerInvariant(), Mod = mod, Win = B(P(d, "win")), Quit = B(P(d, "was_abandoned")),
                        Multi = L(P(d, "players")).Count > 1, Asc = (int)(N(P(d, "ascension")) ?? 0), N = L(P(d, "map_point_history")).Sum(a => L(a).Count), Kill = Tail(S(P(d, "killed_by_encounter"))),
                        Time = long.TryParse(stem, out long unix) ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : File.GetLastWriteTime(f),
                    };
                    if (o.N > 1 && !o.Multi && o.Mode != "blitz") lock (OldLock) Olds[f] = o;      // 1階だけのラン・何人かで遊んだラン・ブリッツ(道が無い)は出さない
                }
                catch { }
                if (++n % 100 == 0) tell(n);
            }
        }

        private static List<Spot1> Read1(Old o)
        {
            JsonElement run = Json(o.File), ans = Json(o.Save), win = P(ans, "win"), offers = P(ans, "offers"), roads = P(ans, "roads"), gifts = P(ans, "gifts");
            List<Spot1> F = new();
            int act = 0;
            foreach (JsonElement a in L(P(run, "map_point_history")))
            {
                act++;
                foreach (JsonElement e in L(a))
                {
                    int n = F.Count + 1;
                    JsonElement s = L(P(e, "player_stats"))[0];
                    string room = S(P(L(P(e, "rooms")).FirstOrDefault(), "room_type")), mt = S(P(e, "map_point_type"));
                    int I(string k) => (int)(N(P(s, k)) ?? 0);
                    static (string, bool) C(JsonElement c) => (Tail(S(P(c, "id"))), (N(P(c, "current_upgrade_level")) ?? 0) > 0);
                    Spot1 f = new()
                    {
                        N = n, Act = act, Hp = I("current_hp"), Max = I("max_hp"), Gold = I("current_gold"), Hurt = I("damage_taken"), Heal = I("hp_healed"), Mt = mt, Enc = L(P(e, "rooms")).Select(r => S(P(r, "model_id"))).FirstOrDefault(x => x != "") ?? "",
                        Room = mt == "ancient" ? "はじまり" : room switch { "monster" => "敵", "elite" => "エリート", "boss" => "ボス", "shop" => "店", "treasure" => "宝箱", "rest_site" => "休憩所", _ => "イベント" }, W = N(P(win, n.ToString())),
                    };
                    f.Got = L(P(s, "cards_gained")).Select(C).Concat(L(P(s, "cards_transformed")).Select(x => C(P(x, "final_card")))).ToList();
                    f.Lost = L(P(s, "cards_removed")).Select(C).Concat(L(P(s, "cards_transformed")).Select(x => C(P(x, "original_card")))).ToList();
                    f.Up = L(P(s, "upgraded_cards")).Select(x => (Tail(S(x)), true)).ToList();
                    f.Relics = L(P(s, "relic_choices")).Where(x => B(P(x, "was_picked"))).Select(x => Tail(S(P(x, "choice")))).ToList();
                    f.Potions = L(P(s, "potion_choices")).Where(x => B(P(x, "was_picked"))).Select(x => Tail(S(P(x, "choice")))).ToList();
                    f.Rest = L(P(s, "rest_site_choices")).Select(S).ToList();
                    f.Used = L(P(s, "potion_used")).Select(x => Tail(S(x))).ToList();
                    if (P(offers, n.ToString()) is { ValueKind: JsonValueKind.Object } q && N(P(win, S(P(q, "at")))) is { } now)
                    {
                        string took = S(P(q, "took"));
                        f.Offer.Add((took == "" ? "SKIP" : took, now, true));
                        foreach (string c in L(P(q, "cards")).Select(S).Append("SKIP").Distinct()) if (c != f.Offer[0].Id && N(P(win, $"{n}:{c}")) is { } w) f.Offer.Add((c, w, false));
                        f.Offer = f.Offer.OrderByDescending(x => x.W).ToList();
                    }
                    f.Road = L(P(roads, n.ToString())).Select(x => (S(x[0]), N(x[1]) ?? 0)).ToList();
                    f.Gift = L(P(gifts, (n - 1).ToString())).Select(x => (S(x[0]), N(x[1]) ?? 0)).ToList();
                    if (F.Count > 0 && F[^1].Act == act) F[^1].Next = mt;
                    F.Add(f);
                }
            }
            if (F.Count > 0 && (o.Win || !o.Quit)) F[^1].W = o.Win ? 1 : 0;      // 途中でやめたランは、最後に分かっている所まで
            double? before = null;
            foreach (Spot1 f in F) { if (f.W != null && before != null) f.D = f.W - before; before = f.W ?? before; }
            return F;
        }

        /// <summary>吹き出し。元からある吹き出しは Look() で見えなくしてある(Open の hover と同じ物)</summary>
        private static void Bubble(Window win)
        {
            PanelContainer hover = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 100 };
            StyleBoxFlat box = (StyleBoxFlat)Look().GetStylebox("panel", "PanelContainer").Duplicate();
            (box.BgColor, box.BorderColor) = (new Color("#0c0f15"), new Color("#6d7c99"));
            hover.AddThemeStyleboxOverride("panel", box);
            Label text = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
            hover.AddChild(text);
            win.AddChild(hover);
            Vector2 m = Vector2.Zero;
            void Move()
            {
                if (!GodotObject.IsInstanceValid(win) || !GodotObject.IsInstanceValid(hover)) return;
                string say = "";
                for (Node? c = win.GuiGetHoveredControl(); c is Control q && say.Trim() == ""; c = c.GetParent()) say = q.GetTooltip(q.GetGlobalTransformWithCanvas().AffineInverse() * m);
                hover.Visible = say.Trim() != "";
                if (!hover.Visible) return;
                text.Text = say;
                Vector2 z = hover.GetCombinedMinimumSize(), all = win.Size;
                hover.Size = z;
                float x = m.X + 22, y = m.Y - z.Y - 10;
                if (y < 4) (x, y) = (m.X + 64, 4);
                if (x + z.X > all.X - 4) x = Math.Max(4, m.X - z.X - 14);
                hover.Position = new Vector2(x, y);
            }
            win.WindowInput += e => { if (e is InputEventMouse mv) { m = mv.Position; Callable.From(Move).CallDeferred(); } };
            win.MouseExited += () => hover.Visible = false;
        }

        private static string CardName(string id, bool up = false) => id == "SKIP" ? T("取らない", "Skip") : Title("card", id.TrimEnd('+')) + (up || id.EndsWith('+') ? "+" : "");

        private static string Way(string type) => type.Replace("_", "").ToLowerInvariant() switch { "monster" => T("敵", "Fight"), "elite" => T("エリート", "Elite"), "restsite" => T("休憩所", "Rest site"), "shop" => T("店", "Shop"), "treasure" => T("宝箱", "Treasure"), "boss" => T("ボス", "Boss"), "unknown" => "?", _ => type };

        private static void Past1(NMainMenu menu)
        {
            _en = Lang() != "jpn";
            Window win = new() { Title = T("過去のラン", "Past Runs"), Size = (Vector2I)menu.GetViewport().GetVisibleRect().Size, Borderless = true, Exclusive = false, Transient = true, Theme = Look() };
            menu.AddChild(win);
            bool open = true;
            win.TreeExiting += () => open = false;
            win.CloseRequested += win.QueueFree;
            win.WindowInput += e => { if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) win.QueueFree(); };
            ColorRect back = new() { Color = new Color("#10131a") };
            win.AddChild(back);
            back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            VBoxContainer box = new();
            win.AddChild(box);
            box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            (box.OffsetLeft, box.OffsetRight, box.OffsetTop, box.OffsetBottom) = (16, -16, 14, -14);

            HBoxContainer top = new() { CustomMinimumSize = new Vector2(0, 44) };
            box.AddChild(top);
            TextureRect face = Pic(null!, 40, 40, "");
            top.AddChild(face);
            Label head = new() { VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
            head.AddThemeFontSizeOverride("font_size", 20);
            top.AddChild(head);
            top.AddChild(Btn(T("ふり返りにもどる", "Back to Run Review"), () => { win.QueueFree(); Open(menu); }));
            top.AddChild(Btn(T("×　閉じる", "×  Close"), win.QueueFree));

            HBoxContainer cols = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            box.AddChild(cols);
            VBoxContainer left = new() { CustomMinimumSize = new Vector2(378, 0) };
            cols.AddChild(left);
            HBoxContainer from = new();
            left.AddChild(from);
            HFlowContainer filter = new();
            left.AddChild(filter);
            Label count = new();
            count.AddThemeColorOverride("font_color", new Color(Dim));
            left.AddChild(count);
            ItemList list = new() { SelectMode = ItemList.SelectModeEnum.Multi, FixedIconSize = new Vector2I(32, 32), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            left.AddChild(list);
            HBoxContainer work = new() { Visible = false };      // 採点している間だけ。どのランを見ていても、進み具合が分かって、やめられる
            left.AddChild(work);
            Label workSay = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
            work.AddChild(workSay);
            Button workStop = Btn(T("やめる", "Stop"), () => { });
            work.AddChild(workStop);

            VBoxContainer right = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            cols.AddChild(right);
            // まだ採点していない時: 説明とボタン
            VBoxContainer ask = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            ask.AddThemeConstantOverride("separation", 16);
            right.AddChild(ask);
            Label about = new() { HorizontalAlignment = HorizontalAlignment.Center };
            ask.AddChild(about);
            Button go = Btn("", () => { });
            go.AddThemeFontSizeOverride("font_size", 22);
            go.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
            ask.AddChild(go);
            ProgressBar bar = new() { CustomMinimumSize = new Vector2(420, 22), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, Visible = false };
            ask.AddChild(bar);
            Label state = new() { HorizontalAlignment = HorizontalAlignment.Center };
            state.AddThemeColorOverride("font_color", new Color(Dim));
            ask.AddChild(state);

            // 採点した後: グラフ・階の一覧・くわしい中身
            Control chart = new() { CustomMinimumSize = new Vector2(0, 230), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Stop };
            right.AddChild(chart);
            HBoxContainer low = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            right.AddChild(low);
            ItemList floors = new() { FixedIconSize = new Vector2I(22, 22), CustomMinimumSize = new Vector2(310, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            low.AddChild(floors);
            ScrollContainer scroll = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            low.AddChild(scroll);
            VBoxContainer page = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            page.AddThemeConstantOverride("separation", 8);
            scroll.AddChild(page);

            List<Old> every = new(), all = new();
            Old? run = null, busy = null;
            List<Old> many = new();          // 2つ以上選んでいる時の、選んだラン
            int last = -1;                   // 一覧で最後に押した所(Shift で、ここから選ぶ)
            int nth = 0, total = 0;          // まとめて採点: いま何個目か
            List<Spot1> F = new();
            bool other = false, stop = false;
            int sel = -1;
            bool? mod = null;
            string? only = null;
            string wrong = "";

            string TitleOf(Old o) => (o.Mode == "dread" ? T("ドレッド", "Dread") : "A" + o.Asc) + " " + (o.Win ? T("クリア", "Victory") : o.Quit ? T($"{o.N}階でやめた", $"Left on F{o.N}") : T($"{o.N}階で負け", $"Lost on F{o.N}"));

            Label Say(string text, string color = "#dfe5f0", int size = 0)
            {
                Label l = new() { Text = text, AutowrapMode = _en ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Arbitrary, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                l.AddThemeColorOverride("font_color", new Color(color));
                if (size > 0) l.AddThemeFontSizeOverride("font_size", size);
                page.AddChild(l);
                return l;
            }

            // 札1枚: 絵と名前。乗せると効果の文
            Control Chip(string id, bool up, string kind = "card", string mark = "")
            {
                HBoxContainer h = new() { TooltipText = id == "SKIP" ? "" : Effect(kind == "card" ? CardName(id, up) : Title(kind, id), kind, id.TrimEnd('+'), up || id.EndsWith('+')), MouseFilter = Control.MouseFilterEnum.Pass };
                Texture2D? t = id == "SKIP" ? null : kind == "relic" ? Relic(id) : kind == "potion" ? Tex($"res://images/atlases/potion_atlas.sprites/{id.ToLowerInvariant()}.tres") : CardArt(id.TrimEnd('+'), run!.Ch);
                if (t != null) { TextureRect p = Pic(t, kind == "card" ? 40 : 28, 28, ""); p.MouseFilter = Control.MouseFilterEnum.Pass; h.AddChild(p); }
                Label l = new() { Text = mark + (kind == "card" ? CardName(id, up) : Title(kind, id)), MouseFilter = Control.MouseFilterEnum.Pass };
                if (kind == "card" && (up || id.EndsWith('+'))) l.AddThemeColorOverride("font_color", new Color(Up));
                h.AddChild(l);
                return h;
            }

            void Chips(string title, IEnumerable<Control> what)
            {
                List<Control> a = what.ToList();
                if (a.Count == 0) return;
                HFlowContainer h = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                h.AddThemeConstantOverride("h_separation", 14);
                Label l = new() { Text = title, CustomMinimumSize = new Vector2(110, 28), VerticalAlignment = VerticalAlignment.Center };
                l.AddThemeColorOverride("font_color", new Color(Dim));
                h.AddChild(l);
                foreach (Control c in a) h.AddChild(c);
                page.AddChild(h);
            }

            // 札の報酬: 勝率の高い順
            void Offer(Spot1 f)
            {
                double mine = f.Offer.First(x => x.Took).W;
                foreach ((string id, double w, bool took) in f.Offer)
                {
                    HBoxContainer h = new();
                    Control c = Chip(id, false, "card", took ? "✓ " : "　");
                    c.CustomMinimumSize = new Vector2(300, 30);
                    h.AddChild(c);
                    Label v = new() { Text = $"{Pct(w)}　{(took ? T("選んだ", "Your pick") : Sign(Math.Round((w - mine) * 100)))}" };
                    v.AddThemeColorOverride("font_color", new Color(took ? "#dfe5f0" : w - mine >= .015 ? Good : w - mine <= -.015 ? Bad : Dim));
                    h.AddChild(v);
                    page.AddChild(h);
                }
            }

            string Foe(Spot1 f) => f.Enc == "" ? "" : Title(f.Enc.StartsWith("EVENT") || f.Enc.StartsWith("ANCIENT") ? "event" : "encounter", Tail(f.Enc));

            Button Jump(Spot1 f, string text)
            {
                Button b = Btn(text, () => Pick(f.N));
                b.Alignment = HorizontalAlignment.Left;
                b.Icon = Place1(f);
                b.AddThemeConstantOverride("icon_max_width", 24);
                b.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                page.AddChild(b);
                return b;
            }

            void Page()
            {
                foreach (Node c in page.GetChildren()) { page.RemoveChild(c); c.QueueFree(); }
                if (run == null || F.Count == 0) return;
                if (sel > 0)
                {
                    Spot1 f = F[sel - 1];
                    Say($"{T(f.N + "階", "Floor " + f.N)}　{Rm(f.Room)}　{Foe(f)}", "#ffffff", 20);
                    double? was = F.Take(f.N - 1).LastOrDefault(x => x.W != null)?.W;
                    Say($"{T("勝率", "Win rate")} {(was != null ? Pct(was) + "→" : "")}{(f.W == null ? T("(出せません。ランがここで終わっています)", "(not available: the run ends here)") : Pct(f.W))}{(f.D is { } d ? $" ({Sign(Math.Round(d * 100))})" : "")}　　HP {f.Hp}/{f.Max}{(f.Hurt > 0 ? T($"　受けたダメージ {f.Hurt}", $"   damage taken {f.Hurt}") : "")}{(f.Heal > 0 ? T($"　回復 {f.Heal}", $"   healed {f.Heal}") : "")}　　{T("ゴールド", "Gold")} {f.Gold}");
                    if (f.Rest.Count > 0) Say(T("休憩所でしたこと: ", "At the rest site: ") + string.Join(T("・", ", "), f.Rest.Select(x => Title("rest", x))));
                    Chips(T("手に入れた", "Gained"), f.Got.Select(c => Chip(c.Id, c.Up)).Concat(f.Relics.Select(r => Chip(r, false, "relic"))).Concat(f.Potions.Select(r => Chip(r, false, "potion"))));
                    Chips(T("強化した", "Upgraded"), f.Up.Select(c => Chip(c.Id, true)));
                    Chips(T("手放した", "Removed"), f.Lost.Select(c => Chip(c.Id, c.Up)));
                    Chips(T("使った薬", "Potions used"), f.Used.Select(r => Chip(r, false, "potion")));
                    if (f.Offer.Count > 1)
                    {
                        Say(T("カード報酬: それを取っていた場合の勝率", "Card reward: win rate if you had taken each one"), Card);
                        Offer(f);
                    }
                    if (f.Gift.Count > 1 && f.Relics.FirstOrDefault(x => f.Gift.Any(g => g.Id == x)) is { } mine1)
                        Say(T($"もらうレリック: AIのおすすめは「{Title("relic", f.Gift[0].Id)}」({Pct(f.Gift[0].P)})、あなたは「{Title("relic", mine1)}」", $"Relic: the AI prefers {Title("relic", f.Gift[0].Id)} ({Pct(f.Gift[0].P)}); you took {Title("relic", mine1)}"), f.Gift[0].Id == mine1 ? Dim : "#8fb8ff");
                    if (!other && f.Road.Count > 1 && f.Next != "")
                        Say(T($"次の道: AIのおすすめは「{Way(f.Road[0].Type)}」({Pct(f.Road[0].P)})、あなたは「{Way(f.Next)}」", $"Next path: the AI prefers {Way(f.Road[0].Type)} ({Pct(f.Road[0].P)}); you went to {Way(f.Next)}"), Way(f.Road[0].Type) == Way(f.Next) ? Dim : "#8fb8ff");
                    return;
                }
                if (other) Say(T($"参考の数字です: {run.Build} は地図の作り方が今と違うので、似た地図で代わりに調べました。ふつうは3〜4ポイント、大きいと20ポイントくらいずれます。札の強さも今の版で見ています。",
                    $"Rough numbers: {run.Build} built its maps differently, so a similar map was used instead. Expect errors of 3-4 points, sometimes around 20. Cards are judged by the current version."), Card);
                List<Spot1> down = F.Where(f => f.D <= -.05).OrderBy(f => f.D).Take(5).ToList(), up = F.Where(f => f.D >= .05).OrderByDescending(f => f.D).Take(3).ToList(), pick = F.Where(f => f.Gain >= .02).OrderByDescending(f => f.Gain).Take(5).ToList();
                string Line(Spot1 f) => $"{Fl(f.N.ToString())}　{Rm(f.Room)} {Foe(f)}　{Sign(Math.Round(f.D!.Value * 100))}　({Pct(f.W - f.D)}→{Pct(f.W)}{(f.Hurt > 0 ? T($"、受けたダメージ {f.Hurt}", $", damage {f.Hurt}") : "")})";
                if (down.Count > 0) { Say(T("勝率が大きく落ちた階", "Biggest drops"), "#ffffff", 18); foreach (Spot1 f in down) Jump(f, Line(f)).AddThemeColorOverride("font_color", new Color(Bad)); }
                if (up.Count > 0) { Say(T("勝率が大きく上がった階", "Biggest gains"), "#ffffff", 18); foreach (Spot1 f in up) Jump(f, Line(f)).AddThemeColorOverride("font_color", new Color(Good)); }
                int offers = F.Count(f => f.Offer.Count > 1), same = F.Count(f => f.Offer.Count > 1 && f.Gain < .005);
                Say(T("カード報酬", "Card rewards"), "#ffffff", 18);
                Say(offers == 0 ? T("比べられる報酬がありません。", "There were no rewards to compare.") : T($"{offers}回のうち{same}回は、一番良い札(か、ほぼ同じ札)を取っていました。", $"In {same} of {offers} rewards you took the best card, or one just as good."));
                foreach (Spot1 f in pick)
                    Jump(f, T($"{f.N}階　「{CardName(f.Offer.First(x => x.Took).Id)}」→ AIなら「{CardName(f.Offer[0].Id)}」　{Sign(Math.Round(f.Gain * 100))}", $"F{f.N}   {CardName(f.Offer.First(x => x.Took).Id)} → AI: {CardName(f.Offer[0].Id)}   {Sign(Math.Round(f.Gain * 100))}"));
                Say(T("勝率は「その階から先をAIが打ったら、最後までクリアできる見込み」。対戦履歴には1手ごとの記録が無いので、戦闘のどの手が悪かったかは分かりません。勝率が落ちた階には、引きの運の分も入っています。",
                    "The win rate is the chance that the AI would win the run if it played on from there. Run history has no record of each move, so this cannot tell which play in a fight was bad. Drops also include bad luck."), Dim);
            }

            void Pick(int n)
            {
                sel = n;
                if (floors.ItemCount > n) { floors.Select(n); floors.EnsureCurrentIsVisible(); }
                Page();
                scroll.ScrollVertical = 0;
                chart.QueueRedraw();
            }

            void Load(Old? o)
            {
                (run, F, sel) = (o, new(), 0);
                face.Texture = o != null ? Face(o.Ch) : null;
                face.Visible = face.Texture != null;
                head.Text = T("過去のラン", "Past Runs") + (o == null ? "" : $"　{o.Time:yyyy/MM/dd HH:mm}　{Title("character", o.Ch)}　{TitleOf(o)}　{(o.Mod ? T("MODのセーブ", "Modded save") : T("MODなしのセーブ", "Non-modded save"))}　{o.Build}");
                floors.Clear();
                if (o is { Done: true })
                {
                    try
                    {
                        F = Read1(o);
                        other = B(P(Json(o.Save), "other"));
                        floors.AddItem(T("まとめ", "Summary"));
                        foreach (Spot1 f in F)
                        {
                            double d = Math.Round((f.D ?? 0) * 100);
                            floors.AddItem($"{(_en ? $"F{f.N}" : $"{f.N,2}階")}　{Pct(f.W)}　{(f.D != null ? Sign(d) : "　"),-3}　{(Foe(f) is { Length: > 0 } s ? s : Rm(f.Room))}", Place1(f));
                            floors.SetItemTooltip(floors.ItemCount - 1, $"{Rm(f.Room)} {Foe(f)}\nHP {f.Hp}/{f.Max}");
                            floors.SetItemCustomFgColor(floors.ItemCount - 1, d <= -5 ? new Color(Bad) : d >= 5 ? new Color(Good) : new Color("#cfd6e4"));
                        }
                    }
                    catch (Exception e) { F = new(); wrong = e.Message; }
                }
                Show();
                if (F.Count > 0) { Pick(0); Callable.From(() => { if (GodotObject.IsInstanceValid(floors)) floors.GetVScrollBar().Value = 0; }).CallDeferred(); }      // 一番上の「まとめ」から見せる
            }

            void Show()
            {
                bool done = F.Count > 0, lot = many.Count > 1;
                int todo = many.Count(o => !o.Done);
                (ask.Visible, chart.Visible, low.Visible) = (!done, done, done);
                bool mine = busy != null && (run == busy || lot);
                go.Visible = run != null || (lot && (todo > 0 || busy != null));
                go.Text = mine ? T("やめる", "Stop") : lot ? T($"{todo}ランをまとめて採点する", $"Rate {todo} runs") : T("このランを採点する", "Rate this run");
                go.Disabled = !mine && (busy != null || !PastReady());
                bar.Visible = mine;
                about.Text = lot ? T($"{many.Count}ランを選んでいます(採点していないのは{todo}ラン)。", $"{many.Count} runs selected ({todo} not rated yet).") + (many.Any(o => !o.Same) ? T("\n\nv0.113 より前のランは、今と地図の作り方が違うので、数字は参考ていどになります。", "\n\nRuns before v0.113 built their maps differently, so their numbers will be rough.") : "")
                    : run == null ? T("左の一覧から、ランを選んでください。\n\nこのMODを入れる前のランや、MODなしのセーブのランも、対戦履歴から採点できます。\n\n一覧をドラッグするか、Shift や Ctrl を押しながらクリックすると、まとめて選べます。", "Pick a run on the left.\n\nRuns from before you installed this mod, and runs on your non-modded save, can be rated from the run history.\n\nDrag over the list, or Shift / Ctrl + click, to pick several at once.")
                    : T("対戦履歴から、階ごとの盤面を組み立て直して、AIに勝率を聞きます。\n分かるのは、階ごとの勝率・カード報酬・道。戦闘の1手ごとの採点はできません。\nセーブデータは読むだけで、書きかえません。",
                        "Rebuilds each floor from the run history and asks the AI for the win rate.\nYou get the win rate per floor, card rewards and paths, but not each move in a fight.\nYour save data is only read, never changed.")
                      + (run.Same ? "" : T($"\n\n{run.Build} は今と地図の作り方が違うので、数字は参考ていどになります。", $"\n\n{run.Build} built its maps differently, so the numbers will be rough."));
                if (!mine) state.Text = wrong != "" ? wrong : busy != null ? T("ほかのランを採点しています。", "Another run is being rated.") : !PastReady() ? T("AIの準備ができるまで、少し待ってください。", "Waiting for the AI to start.")
                    : lot ? (todo > 0 ? T("1ランにつき、数秒〜1分くらい(パソコンによります)。途中でやめても、終わった分は残ります。\nこの窓を閉じると止まります。", "A few seconds to about a minute per run, depending on your PC. If you stop, finished runs are kept.\nClosing this window stops it.") : T("全部採点してあります。1つ選ぶと、結果が見られます。", "All of them are rated. Pick one to see the result."))
                    : run != null ? T("数秒〜1分くらい(パソコンによります)。1回採点すれば、次からはすぐ見られます。", "Takes a few seconds to about a minute, depending on your PC. The result is saved.") : "";
                wrong = "";
            }

            // 選んだラン(1つでも、まとめてでも)を順に採点する。1つ終わるごとに結果を残すので、途中でやめても、終わった分は見られる
            async void Judge()
            {
                if (busy != null) { stop = true; return; }
                List<Old> todo = many.Count > 1 ? many.Where(o => !o.Done).ToList() : run is { } one ? new() { one } : new();
                if (todo.Count == 0 || PastJudge == null || _judging) return;
                bool lot = todo.Count > 1;
                (stop, _judging, total, nth) = (false, true, todo.Count, 0);
                int bad = 0;
                string why = "";
                ulong t0 = Time.GetTicksMsec();
                foreach (Old o in todo)
                {
                    (busy, nth) = (o, nth + 1);
                    string left1 = "";
                    if (nth > 1) { double sec = (Time.GetTicksMsec() - t0) / 1000.0 / (nth - 1) * (total - nth + 1); left1 = sec < 90 ? T($"　残り約{Math.Max(1, Math.Round(sec / 10)) * 10}秒", $"   about {Math.Max(1, Math.Round(sec / 10)) * 10} s left") : T($"　残り約{Math.Round(sec / 60)}分", $"   about {Math.Round(sec / 60)} min left"); }
                    string head1 = lot ? T($"{nth}/{total}ラン目{left1}", $"Run {nth}/{total}{left1}") : "";
                    if (F.Count == 0) Show();
                    work.Visible = true;
                    workSay.Text = T("採点中　", "Rating   ") + head1;
                    state.Text = (lot ? head1 + "\n" : "") + T("盤面を組み立てています…", "Rebuilding the floors…");
                    try
                    {
                        why = await PastJudge(o.File, o.Save, (n, m) =>
                        {
                            if (!open || (n == 0 && lot)) return;
                            (bar.MaxValue, bar.Value) = lot ? (total, nth - 1 + (double)n / Math.Max(1, m)) : (Math.Max(1, m), n);
                            if (n == 0) return;
                            if (!lot) workSay.Text = T($"採点中　{n}/{m}", $"Rating   {n}/{m}");
                            if (run == o || many.Count > 1) state.Text = (lot ? head1 + "\n" : "") + T($"AIに聞いています　{n}/{m}", $"Asking the AI   {n}/{m}");
                        }, () => open && !stop);
                    }
                    catch (Exception e) { why = e.Message; GD.PushWarning("coach past: " + e); }
                    if (!open || !GodotObject.IsInstanceValid(win)) { _judging = false; return; }
                    int at = all.IndexOf(o);
                    if (at >= 0) Name1(at);
                    if (run == o && why == "") Load(o);
                    if (why == "stop" || stop) { why = "stop"; break; }
                    if (why != "") bad++;
                    if (why != "" && !PastReady()) break;            // AIが止まった・ランが始まった
                }
                (_judging, busy, work.Visible) = (false, null, false);
                wrong = lot ? (why == "stop" ? T($"{nth - 1}ラン採点した所で、やめました。", $"Stopped after {nth - 1} runs.") : T($"{nth - bad}ラン採点しました。", $"Rated {nth - bad} runs.") + (bad > 0 ? T($"{bad}ランは採点できませんでした。", $" {bad} could not be rated.") : ""))
                    : why switch { "" or "stop" => "", "map" => T("このランは採点できませんでした(道の記録がありません)。", "This run cannot be rated (no path in the record)."), _ => T("採点できませんでした: ", "Could not rate this run: ") + why };
                if (F.Count == 0) Show(); else wrong = "";
            }
            go.Pressed += Judge;
            workStop.Pressed += () => stop = true;

            void Name1(int i)
            {
                Old o = all[i];
                list.SetItemText(i, $"{(o.Done ? "✓" : "　")}{o.Time:yy/MM/dd}　{(Face(o.Ch) == null ? Title("character", o.Ch) + " " : "")}{TitleOf(o)}");
                list.SetItemCustomFgColor(i, new Color(o.Done ? "#ffffff" : "#aab3c5"));
            }

            void Listing()
            {
                lock (OldLock) every = Olds.Values.OrderByDescending(o => o.Time).ToList();
                foreach (HBoxContainer h in new[] { from }) foreach (Node c in h.GetChildren()) { h.RemoveChild(c); c.QueueFree(); }
                foreach (Node c in filter.GetChildren()) { filter.RemoveChild(c); c.QueueFree(); }
                void Tab(Control at, string label, bool on, Action click, Texture2D? pic = null, string tip = "")
                {
                    Button b = Btn(label, () => { click(); Listing(); });
                    (b.Modulate, b.TooltipText) = (new Color(1, 1, 1, on ? 1 : .5f), tip);
                    if (pic != null) (b.Icon, b.ExpandIcon, b.CustomMinimumSize) = (pic, true, new Vector2(48, 44));
                    at.AddChild(b);
                }
                Tab(from, T("全部", "All"), mod == null, () => mod = null);
                Tab(from, T("MODなし", "Non-modded"), mod == false, () => mod = false, null, T("MODを入れずに遊んだセーブのラン", "Runs on your save without mods"));
                Tab(from, T("MODあり", "Modded"), mod == true, () => mod = true, null, T("MODを入れて遊んだセーブのラン", "Runs on your save with mods"));
                List<string> chars = every.Select(o => o.Ch).Distinct().OrderBy(c => c).ToList();
                if (chars.Count > 1)
                {
                    Tab(filter, T("全部", "All"), only == null, () => only = null);
                    foreach (string c in chars) Tab(filter, Face(c) == null ? Title("character", c) : "", only == c, () => only = c, Face(c), Title("character", c));
                }
                (many, last) = (new(), -1);
                all = every.Where(o => (mod == null || o.Mod == mod) && (only == null || o.Ch == only)).ToList();
                list.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    list.AddItem("", Face(all[i].Ch));
                    list.SetItemTooltip(i, $"{all[i].Time:yyyy/MM/dd HH:mm}　{Title("character", all[i].Ch)}　{TitleOf(all[i])}\n{(all[i].Mod ? T("MODのセーブ", "Modded save") : T("MODなしのセーブ", "Non-modded save"))}　{all[i].Build}");
                    Name1(i);
                }
                count.Text = every.Count == 0 ? T("対戦履歴がありません。", "No run history found.") : T($"{all.Count}ラン(✓ = 採点した)", $"{all.Count} runs (✓ = rated)");
                int at = run == null ? -1 : all.IndexOf(run);
                if (at >= 0) { list.Select(at); list.EnsureCurrentIsVisible(); many = new() { run! }; }
                if (run == null) Show();
            }
            // 選び方が変わった時。1つならそのランを、2つ以上なら「まとめて採点する」を出す
            void Chosen()
            {
                List<Old> now = list.GetSelectedItems().Where(i => i < all.Count).Select(i => all[i]).ToList();
                if (now.SequenceEqual(many)) return;
                many = now;
                if (now.Count == 1) { if (run != now[0]) Load(now[0]); }
                else Load(null);
            }
            list.MultiSelected += (_, _) => Callable.From(Chosen).CallDeferred();
            int drag0 = -1, drag1 = -1;      // なぞって選ぶ: 始めた所と、今の所
            void Range()
            {
                if (drag0 < 0 || drag1 < 0 || !GodotObject.IsInstanceValid(list) || drag0 >= list.ItemCount || drag1 >= list.ItemCount) return;
                list.DeselectAll();
                for (int i = Math.Min(drag0, drag1); i <= Math.Max(drag0, drag1); i++) list.Select(i, false);
                Chosen();
            }
            list.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
                {
                    int at = list.GetItemAtPosition(b.Position, true);
                    if (b.Pressed && b.ShiftPressed && at >= 0 && last >= 0) (drag0, drag1) = (last, at);      // Shift: 前に押した所から、ここまで
                    else if (b.Pressed) { (drag0, drag1) = (b.CtrlPressed ? -1 : at, -1); if (at >= 0) last = at; }
                    else { if (drag1 >= 0) { (int x, int y) = (drag0, drag1); Callable.From(() => { (drag0, drag1) = (x, y); Range(); (drag0, drag1) = (-1, -1); }).CallDeferred(); } drag0 = -1; }      // 離した時に、ゲーム側の一覧が1つだけに選び直すことがあるので、後から合わせる
                }
                else if (e is InputEventMouseMotion m && drag0 >= 0 && (m.ButtonMask & MouseButtonMask.Left) != 0)
                {
                    if (m.Position.Y < 12) list.GetVScrollBar().Value -= 36;                       // 端まで行ったら送る
                    else if (m.Position.Y > list.Size.Y - 12) list.GetVScrollBar().Value += 36;
                    int at = list.GetItemAtPosition(new Vector2(20, Math.Clamp(m.Position.Y, 4, list.Size.Y - 4)), false);
                    if (at < 0 || at == drag1 || (drag1 < 0 && at == drag0)) return;
                    drag1 = at;
                    Range();
                }
            };
            floors.ItemSelected += i => Pick((int)i);

            // グラフ
            (float L, float T, float W, float H) Area() => (46f, 16f, Math.Max(10f, chart.Size.X - 76f), Math.Max(10f, chart.Size.Y - 64f));
            float X(int i) { (float l, _, float w, _) = Area(); return l + (F.Count < 2 ? 0 : i * w / (F.Count - 1)); }
            chart.Draw += () =>
            {
                Font font = chart.GetThemeDefaultFont();
                chart.DrawRect(new Rect2(Vector2.Zero, chart.Size), new Color("#14161b"));
                if (F.Count == 0) return;
                (float l, float t, float w, float h) = Area();
                foreach (float v in new[] { 0f, .25f, .5f, .75f, 1f })
                {
                    chart.DrawLine(new Vector2(l, t + h * (1 - v)), new Vector2(l + w, t + h * (1 - v)), new Color("#2a2e38"), 1);
                    chart.DrawString(font, new Vector2(4, t + h * (1 - v) + 5), v * 100 + "%", HorizontalAlignment.Left, -1, 13, new Color(Dim));
                }
                float gap = F.Count < 2 ? 30 : w / (F.Count - 1), icon = Math.Clamp(gap - 2, 14, 26);
                for (int i = 0; i < F.Count; i++)
                {
                    float x = X(i);
                    if (i > 0 && F[i].Act != F[i - 1].Act) chart.DrawLine(new Vector2(x - gap / 2, t), new Vector2(x - gap / 2, chart.Size.Y), new Color("#4a5268"), 1);
                    if (i == sel - 1) chart.DrawRect(new Rect2(x - icon / 2 - 2, chart.Size.Y - 45, icon + 4, icon + 4), new Color("#34508a"));
                    if (Place1(F[i]) is { } pic) chart.DrawTextureRect(pic, new Rect2(x - icon / 2, chart.Size.Y - 43, icon, icon), false);
                }
                List<(Vector2 At, Spot1 F)> pts = F.Select((f, i) => (f, i)).Where(x => x.f.W != null).Select(x => (new Vector2(X(x.i), t + h * (1 - (float)x.f.W!.Value)), x.f)).ToList();
                if (pts.Count > 1) chart.DrawPolyline(pts.Select(x => x.At).ToArray(), new Color("#5b8def"), 2, true);
                foreach ((Vector2 at, Spot1 f) in pts)
                {
                    bool big = Math.Abs(f.D ?? 0) >= .05;
                    chart.DrawCircle(at, f.N == sel ? 7 : big ? 5 : 3, f.N == sel ? Colors.White : big ? new Color(f.D > 0 ? Good : Bad) : new Color("#5b8def"));
                }
            };
            int Near(float x) => F.Count == 0 ? 0 : Math.Clamp((int)Math.Round((x - Area().L) / Area().W * (F.Count - 1)), 0, F.Count - 1) + 1;
            chart.GuiInput += e =>
            {
                if (F.Count == 0) return;
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b) Pick(Near(b.Position.X));
                else if (e is InputEventMouseMotion m)
                {
                    Spot1 f = F[Near(m.Position.X) - 1];
                    chart.TooltipText = $"{Fl(f.N.ToString())} {Rm(f.Room)} {Foe(f)}\n{T("勝率", "Win rate")} {Pct(f.W)}{(f.D is { } d ? $" ({Sign(Math.Round(d * 100))})" : "")}　HP {f.Hp}/{f.Max}";
                }
            };
            chart.Resized += chart.QueueRedraw;
            Bubble(win);

            Viewport stage = menu.GetViewport();
            void Fit()
            {
                if (!GodotObject.IsInstanceValid(win) || !GodotObject.IsInstanceValid(stage)) return;
                win.Position = Vector2I.Zero;
                win.Size = (Vector2I)stage.GetVisibleRect().Size;
            }
            stage.SizeChanged += Fit;
            win.TreeExiting += () => { if (GodotObject.IsInstanceValid(stage)) stage.SizeChanged -= Fit; };
            Fit();
            Listing();
            Load(null);

            // 履歴を裏で読む(1000以上あることもある)。AIの準備ができるのも、ここで待つ
            async void Watch1()
            {
                int read = 0;
                Task job = Task.Run(() => Gather(() => open, n => read = n));
                bool ready = PastReady();
                SceneTree tree = win.GetTree();
                while (!job.IsCompleted)
                {
                    count.Text = T($"対戦履歴を読んでいます… {read}", $"Reading run history… {read}");
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    if (!open || !GodotObject.IsInstanceValid(win)) return;
                }
                Listing();
                while (open && GodotObject.IsInstanceValid(win))
                {
                    if (ready != PastReady()) { ready = !ready; if (F.Count == 0 && busy == null) Show(); }
                    await tree.ToSignal(tree.CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
                }
            }
            Watch1();
        }

        private static Texture2D? Place1(Spot1 f)
        {
            string id = Tail(f.Enc).ToLowerInvariant();
            if (f.Room is "ボス" or "はじまり" && id != "" && Tex($"res://images/ui/run_history/{id}.png") is { } b) return b;
            string icon = f.Room switch { "敵" => "monster", "エリート" => "elite", "ボス" => "elite", "休憩所" => "rest_site", "店" => "shop", "宝箱" => "treasure", _ => "event" };
            return (f.Mt == "unknown" && icon != "event" ? Tex($"res://images/ui/run_history/unknown_{icon}.png") : null) ?? Tex($"res://images/ui/run_history/{icon}.png");
        }
    }
}
