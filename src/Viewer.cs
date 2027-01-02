using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CoachTest
{
    /// <summary>
    /// 2026-12-27 ロビーから開く、ふり返りビューア(ユーザー案)。live.py が作った view.json を読んで見せるだけで、ゲームには何もしない。
    /// 窓・ボタン・グラフの作りは、ReplaySpire(MIT)の LibraryScreen.cs と同じ形。× か Esc で閉じる。
    /// </summary>
    internal static partial class Viewer
    {
        public static string Dir = "";

        /// <summary>ゲームの表示言語(jpn・eng など)。日本語なら日本語、ほかは英語で出す。カードなどの名前は、いつもゲームの言語</summary>
        internal static Func<string> Lang = () => "jpn";
        private static bool _en;

        private static string T(string ja, string en) => _en ? en : ja;

        /// <summary>階の種類。view.json の中では、言語に関係なく日本語の言葉(絵を選ぶのにも使う)</summary>
        private static string Rm(string room) => !_en ? room : room switch { "敵" => "Fight", "エリート" => "Elite", "ボス" => "Boss", "休憩所" => "Rest site", "店" => "Shop", "宝箱" => "Treasure", "イベント" => "Event", "はじまり" => "Start", _ => room };

        /// <summary>何階か。表や見出しの短い書き方</summary>
        private static string Fl(string n) => T(n + "階", "F" + n);

        /// <summary>言語が変わった時に、覚えた分を忘れる</summary>
        internal static void Forget() { _names = null; Tips.Clear(); Cache.Clear(); }

        private static NMainMenu? _on;
        private static Button? _open, _other;

        /// <summary>対戦履歴など、メニューの上に別の画面が出ているか(出ている間はボタンを隠す)</summary>
        internal static Func<NMainMenu, bool> Busy = _ => false;

        /// <summary>毎コマ呼ばれる。メニューが新しく出た時だけ、ボタンを1つ足す</summary>
        public static void Tick()
        {
            if (_on != null && _open != null && GodotObject.IsInstanceValid(_on) && GodotObject.IsInstanceValid(_open) && _open.Visible == Busy(_on)) _open.Visible = !_open.Visible;
            if (_open != null && _en != (Lang() != "jpn")) { if (GodotObject.IsInstanceValid(_open)) _open.QueueFree(); (_open, _on) = (null, null); }      // 言語を変えたら、ボタンも作り直す
            if (Dir.Length == 0 || NGame.Instance?.MainMenu is not { } menu || ReferenceEquals(menu, _on) || !GodotObject.IsInstanceValid(menu) || !menu.IsNodeReady()) return;
            _on = menu;
            _en = Lang() != "jpn";
            Button open = Btn(T("ふり返り", "Run Review"), () => Open(menu));
            open.AddThemeFontSizeOverride("font_size", 24);
            open.Theme = Look();
            menu.AddChild(open);
            _open = open;
            open.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
            (open.OffsetLeft, open.OffsetRight, open.OffsetTop, open.OffsetBottom) = (-300, -32, 24, 88);
            Lower(menu, 84);
            // リプレイMODも入っている時は、入口を1つにまとめる(向こうのボタンは隠して、この画面の中から開く)
            if (ReplayLink.Entrance(menu, open) is { } other)
            {
                _other = other;
                other.Visible = false;
                open.Text = T("ふり返り・リプレイ", "Review / Replays");
                open.OffsetLeft = -360;
            }
        }

        // 右上のパッチノートの紙と重ならないように下げる(ReplaySpire と同じ)
        private static void Lower(Node root, float dy)
        {
            Stack<Node> stack = new();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Node n = stack.Pop();
                if (n is Control c && n.Name.ToString().Contains("patch", StringComparison.OrdinalIgnoreCase) && !c.HasMeta("spire_moved"))
                {
                    c.OffsetTop += dy;
                    c.OffsetBottom += dy;
                    c.SetMeta("spire_moved", true);
                    continue;
                }
                foreach (Node ch in n.GetChildren()) stack.Push(ch);
            }
        }

        private static Button Btn(string text, Action click)
        {
            Button b = new() { Text = text };
            b.Pressed += click;
            return b;
        }

        internal static bool _autoTable = true;      // 終わったばかりのランの「AIだと」の表を、自動で作るか(review.config.json の auto_compare)
        private static bool _aiPlay;                 // 「AIが打つ」を付けているか
        private static Theme? _look;

        private static Theme Look()
        {
            if (_look != null) return _look;
            Theme th = new();
            StyleBoxFlat Box(string bg, string? border, int r, int pad)
            {
                StyleBoxFlat b = new() { BgColor = new Color(bg), CornerRadiusTopLeft = r, CornerRadiusTopRight = r, CornerRadiusBottomLeft = r, CornerRadiusBottomRight = r, ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad / 2 + 2, ContentMarginBottom = pad / 2 + 2 };
                if (border != null) { b.BorderColor = new Color(border); b.BorderWidthLeft = b.BorderWidthRight = b.BorderWidthTop = b.BorderWidthBottom = 1; }
                return b;
            }
            foreach (string t in new[] { "Button", "CheckBox", "OptionButton", "MenuButton" })
            {
                th.SetStylebox("normal", t, Box("#2a3342", "#46536b", 6, 14));
                th.SetStylebox("hover", t, Box("#34415a", "#5b8def", 6, 14));
                th.SetStylebox("pressed", t, Box("#1f2836", "#5b8def", 6, 14));
                th.SetStylebox("hover_pressed", t, Box("#1f2836", "#5b8def", 6, 14));
                th.SetStylebox("focus", t, new StyleBoxEmpty());
                th.SetColor("font_color", t, new Color("#e6ebf5"));
            }
            th.SetStylebox("panel", "ItemList", Box("#181c23", "#2c3342", 6, 6));
            th.SetStylebox("selected", "ItemList", Box("#34508a", null, 4, 6));
            th.SetStylebox("selected_focus", "ItemList", Box("#34508a", "#5b8def", 4, 6));
            foreach (string q in new[] { "hovered_selected", "hovered_selected_focus" }) th.SetStylebox(q, "ItemList", Box("#3d5c9c", "#5b8def", 4, 6));
            foreach (string q in new[] { "cursor", "cursor_unfocused" }) th.SetStylebox(q, "ItemList", new StyleBoxEmpty());
            th.SetStylebox("focus", "ItemList", new StyleBoxEmpty());
            th.SetStylebox("normal", "RichTextLabel", Box("#181c23", "#2c3342", 6, 12));
            th.SetStylebox("focus", "RichTextLabel", new StyleBoxEmpty());
            th.SetStylebox("panel", "Tree", Box("#181c23", "#2c3342", 6, 4));
            foreach (string q in new[] { "selected", "selected_focus" }) th.SetStylebox(q, "Tree", Box("#2b3d63", null, 2, 4));
            foreach (string q in new[] { "hovered", "hovered_dimmed", "hovered_selected", "hovered_selected_focus" }) th.SetStylebox(q, "Tree", Box(q.Contains("selected") ? "#314672" : "#212733", null, 2, 4));
            foreach (string q in new[] { "focus", "cursor", "cursor_unfocused" }) th.SetStylebox(q, "Tree", new StyleBoxEmpty());
            foreach (string q in new[] { "title_button_normal", "title_button_hover", "title_button_pressed" }) th.SetStylebox(q, "Tree", Box("#232a37", null, 0, 6));
            th.SetConstant("draw_guides", "Tree", 1);
            th.SetConstant("v_separation", "Tree", 3);
            th.SetConstant("h_separation", "Tree", 8);
            th.SetConstant("item_margin", "Tree", 14);
            th.SetColor("guide_color", "Tree", new Color("#2f3644"));
            th.SetColor("title_button_color", "Tree", new Color(Dim));
            th.SetColor("font_color", "Tree", new Color("#dfe5f0"));
            th.SetStylebox("panel", "TooltipPanel", new StyleBoxEmpty());          // 元からある吹き出しは消す(Open の hover を使う)
            foreach (string q in new[] { "font_color", "font_shadow_color", "font_outline_color" }) th.SetColor(q, "TooltipLabel", Colors.Transparent);
            th.SetStylebox("panel", "PopupMenu", Box("#1b212c", "#6d7c99", 6, 10));
            th.SetStylebox("hover", "PopupMenu", Box("#34508a", null, 4, 6));
            th.SetConstant("v_separation", "PopupMenu", 10);
            th.SetStylebox("normal", "LineEdit", Box("#0c0f15", "#5b8def", 6, 10));
            th.SetStylebox("focus", "LineEdit", new StyleBoxEmpty());
            th.SetStylebox("panel", "PanelContainer", Box("#181c23", "#2c3342", 6, 12));
            th.SetStylebox("panel", "Window", Box("#10131a", "#2c3342", 8, 8));
            return _look = th;
        }

        // ---- 画像(ゲーム本体の物。無ければ文字だけで出す)。道の印・キャラ・ボスの場所は ReplaySpire と同じ ----
        internal static Func<string, Texture2D?> Read = p => ResourceLoader.Exists(p) ? ResourceLoader.Load<Texture2D>(p) : null;
        private static readonly Dictionary<string, Texture2D?> Images = new();

        private static Texture2D? Tex(params string[] paths)
        {
            foreach (string p in paths)
            {
                if (!Images.TryGetValue(p, out Texture2D? t) || (t != null && !GodotObject.IsInstanceValid(t)))
                {
                    try { t = Read(p); } catch { t = null; }
                    Images[p] = t;
                }
                if (t != null) return t;
            }
            return null;
        }

        private static Texture2D? Face(string ch) => Tex($"res://images/ui/top_panel/character_icon_{ch.ToLowerInvariant()}.png");

        private static Texture2D? Relic(string id) => Tex($"res://images/atlases/relic_atlas.sprites/{id.ToLowerInvariant()}.tres", $"res://images/relics/{id.ToLowerInvariant()}.png");

        private static Texture2D? Power(string id) => id == "" ? null : Tex($"res://images/atlases/power_atlas.sprites/{id.ToLowerInvariant()}.tres", $"res://images/powers/{id.ToLowerInvariant()}.png");

        private static Texture2D? CardArt(string id, string ch) => id == "" ? null : Tex(new[] { ch.ToLowerInvariant(), "colorless", "curse", "status", "event", "token", "quest", "ironclad", "silent", "defect", "regent", "necrobinder" }.Distinct().Select(p => $"res://images/atlases/card_atlas.sprites/{p}/{id.ToLowerInvariant()}.tres").ToArray());

        /// <summary>名前 → 番号("CARD:…" か "POTION:…")。記録に番号が無い札(戦闘中に作った札など)とポーションの絵を探すため</summary>
        internal static Func<Dictionary<string, string>> Names = () => new();
        private static Dictionary<string, string>? _names;

        private static Texture2D? Art(JsonElement row, string ch)
        {
            if (B(P(row, "end"))) return null;
            string id = S(P(row, "id"));
            if (id != "") return CardArt(id, ch);
            string name = (S(P(row, "nm")) is { Length: > 0 } nm ? nm : S(P(row, "p")).Split(" → ")[0].Replace("を使う", "").Replace("を捨てる", "")).TrimEnd('+');
            if (name.StartsWith('#') && name.IndexOf(' ') is > 0 and int k) name = name[(k + 1)..];
            string to = Find(name);
            return to.StartsWith("CARD:") ? CardArt(to[5..], ch) : Potion(name);
        }

        private static string Find(string name)
        {
            if (_names == null) { try { _names = Names(); } catch (Exception e) { _names = new(); GD.PushWarning("coach viewer names: " + e.Message); } }
            return _names.GetValueOrDefault(name, "");
        }

        private static Texture2D? Potion(string name) => Find("POTION " + name) is { Length: > 0 } id ? Tex($"res://images/atlases/potion_atlas.sprites/{id.ToLowerInvariant()}.tres") : null;

        // 階の印。対戦履歴の画面と同じ絵(ボスとエンシェントは番号、? の部屋は unknown_ が付く)
        private static Texture2D? Place(JsonElement f)
        {
            string enc = S(P(f, "enc")).ToLowerInvariant(), id = enc.Contains('.') ? enc[(enc.IndexOf('.') + 1)..] : enc, room = S(P(f, "room"));
            if ((room is "ボス" or "はじまり") && id != "" && Tex($"res://images/ui/run_history/{id}.png") is { } b) return b;
            string icon = room switch { "敵" => "monster", "エリート" => "elite", "ボス" => "elite", "休憩所" => "rest_site", "店" => "shop", "宝箱" => "treasure", _ => "event" };
            return (S(P(f, "mt")) == "unknown" && icon != "event" ? Tex($"res://images/ui/run_history/unknown_{icon}.png") : null) ?? Tex($"res://images/ui/run_history/{icon}.png");
        }

        private static readonly Dictionary<string, (float L, float R)> Edges = new();

        /// <summary>地図の紙の絵の、左右の透明なすき間(幅に対する割合)。紙いっぱいに広げて敷くために、1回だけ測る</summary>
        private static (float L, float R) Edge(string theme, Texture2D?[] sheet)
        {
            if (Edges.TryGetValue(theme, out var e)) return e;
            e = (.052f, .108f);
            try
            {
                int lo = 256, hi = -1;
                foreach (Texture2D? t in sheet)
                {
                    using Image m = t!.GetImage();
                    if (m.IsCompressed()) m.Decompress();
                    m.Resize(256, 32, Image.Interpolation.Bilinear);
                    for (int x = 0; x < 256; x++)
                    {
                        int n = 0;
                        for (int y = 0; y < 32; y++) if (m.GetPixel(x, y).A > .6f) n++;
                        if (n > 16) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
                    }
                }
                if (hi - lo > 128) e = (lo / 256f, (255 - hi) / 256f);
            }
            catch { }
            return Edges[theme] = e;
        }

        /// <summary>効果の文(ゲームの文をそのまま読む)</summary>
        internal static Func<string, string, bool, string> Tip = (_, _, _) => "";
        private static readonly Dictionary<string, string> Tips = new();

        private static string Effect(string title, string kind, string id, bool up = false)
        {
            if (id == "") return title;
            string key = $"{kind}:{id}:{up}";
            if (!Tips.TryGetValue(key, out string? t))
            {
                try { t = Tip(kind, id, up); } catch (Exception e) { t = ""; GD.PushWarning($"coach viewer tip {key}: {e.Message}"); }
                Tips[key] = t = string.Join("\n", t.Split('\n').SelectMany(Wrap));      // 吹き出しは折り返さないので、ここで切る
            }
            return t == "" ? title : title + "\n" + t;
        }

        private static IEnumerable<string> Wrap(string x)
        {
            if (!x.Contains(' ')) return x.Length <= 28 ? new[] { x } : x.Chunk(28).Select(c => new string(c));
            List<string> o = new() { "" };
            foreach (string w in x.Split(' ')) if (o[^1].Length > 0 && o[^1].Length + w.Length > 48) o.Add(w); else o[^1] += (o[^1] == "" ? "" : " ") + w;
            return o;
        }

        private static TextureRect Pic(Texture2D t, float w, float h, string tip) => new() { Texture = t, CustomMinimumSize = new Vector2(w, h), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Stop };

        // ---- データ ----
        private static readonly JsonElement None = JsonDocument.Parse("null").RootElement;

        private static JsonElement P(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out JsonElement v) ? v : None;

        private static string S(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString()! : e.ValueKind == JsonValueKind.Number ? e.ToString() : "";

        private static double? N(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;

        private static List<JsonElement> L(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : new();

        private static bool B(JsonElement e) => e.ValueKind == JsonValueKind.True;

        private static string Esc(string s) => s.Replace("[", "[lb]");

        private static string Pct(double? v) => v is not { } x ? "–" : x > 0 && x < .005 ? T("1%未満", "<1%") : Math.Round(x * 100) + "%";

        private static string Sign(double v) => (v > 0 ? "+" : v < 0 ? "-" : "±") + Math.Abs(v);

        private const string Good = "#7fd3a0", Bad = "#f08080", Dim = "#8a93a6", Card = "#e8d9a8", Up = "#8fdc7a";

        private static string Col(double v, string text) => $"[color={(v > 0 ? Good : v < 0 ? Bad : Dim)}]{text}[/color]";

        private static string Pt(double d) { double p = Math.Round(d * 100); return Col(p, Sign(p)); }

        private sealed class Run { public string Path = "", Title = "", Ch = "", Dir = "", Name = ""; public JsonElement D; public List<JsonElement> F = new(); public DateTime Time; }

        private static readonly Dictionary<string, (DateTime Stamp, Run Run)> Cache = new();

        private static List<Run> Runs()
        {
            List<Run> o = new();
            if (!Directory.Exists(Dir)) return o;
            foreach (string d in Directory.GetDirectories(Dir))
            {
                string p = Path.Combine(d, "view.json");
                if (!File.Exists(p)) continue;
                try
                {
                    DateTime at = File.GetLastWriteTime(p);
                    if (!Cache.TryGetValue(p, out (DateTime Stamp, Run Run) c) || c.Stamp != at)
                    {
                        Run r = new() { Path = p, Dir = d, D = JsonDocument.Parse(File.ReadAllBytes(p)).RootElement };
                        r.F = L(P(r.D, "floors"));
                        r.Ch = S(P(r.D, "cid"));
                        r.Time = long.TryParse(Path.GetFileName(d), out long unix) ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : at;
                        string end = B(P(r.D, "win")) ? T("クリア", "Victory") : B(P(r.D, "open")) ? T($"{r.F.Count}階まで(途中)", $"F{r.F.Count} (in progress)") : T($"{r.F.Count}階で負け", $"Lost on F{r.F.Count}");
                        r.Title = $"{r.Time:MM/dd HH:mm}\n{(B(P(r.D, "dread")) ? T("ドレッド", "Dread") : "A" + S(P(r.D, "asc")))} {end}";
                        Cache[p] = c = (at, r);
                    }
                    string named = Path.Combine(d, "name.txt");
                    c.Run.Name = File.Exists(named) ? File.ReadAllText(named).Trim() : "";
                    o.Add(c.Run);
                }
                catch (Exception e) { GD.PushWarning("coach viewer: " + p + " " + e.Message); }
            }
            return o.OrderByDescending(x => x.Time).ToList();
        }

        // ---- 画面 ----
        private const int Cell = 54;                 // 戦闘の棒1本ぶんの幅。手が何本あっても縮めず、横に送って見る

        private sealed class Beat { public bool Calm; public int T; public JsonElement R; public double? W, H, D; }   // 棒1本 = 1手。W・H は、その手を打った後の評価と戦闘後HPの見込み。D は前からの動き

        /// <summary>リプレイMODのビューアの「レビュービューア」から呼ばれる(名前で探されるので、変えない)</summary>
        internal static void Reopen() { if (_on != null && GodotObject.IsInstanceValid(_on)) Open(_on); }

        private static void Open(NMainMenu menu)
        {
            _en = Lang() != "jpn";
            Vector2 full = menu.GetViewport().GetVisibleRect().Size;
            Window win = new() { Title = T("ふり返り", "Run Review"), Size = (Vector2I)full, Borderless = true, Exclusive = false, Transient = true, Theme = Look() };
            menu.AddChild(win);
            win.CloseRequested += win.QueueFree;
            win.WindowInput += e => { if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) win.QueueFree(); };
            ColorRect back = new() { Color = new Color("#10131a") };
            win.AddChild(back);
            back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            VBoxContainer box = new();
            win.AddChild(box);
            box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            (box.OffsetLeft, box.OffsetRight, box.OffsetTop, box.OffsetBottom) = (16, -16, 14, -14);

            // 上: ランの名前と、その時に持っているレリック
            HBoxContainer top = new() { CustomMinimumSize = new Vector2(0, 44) };
            box.AddChild(top);
            TextureRect face = Pic(null!, 40, 40, "");
            top.AddChild(face);
            Label head = new() { VerticalAlignment = VerticalAlignment.Center };
            head.AddThemeFontSizeOverride("font_size", 20);
            top.AddChild(head);
            Control gap = new() { CustomMinimumSize = new Vector2(16, 0) };
            top.AddChild(gap);
            Button simple = Btn(T("かんたん", "Overview"), () => { }), deep = Btn(T("くわしく", "Details"), () => { });
            top.AddChild(simple);
            top.AddChild(deep);
            top.AddChild(new Control { CustomMinimumSize = new Vector2(12, 0) });
            HFlowContainer relics = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, ClipContents = true };
            top.AddChild(relics);
            if (_other != null && GodotObject.IsInstanceValid(_other)) top.AddChild(Btn(T("リプレイビューア", "Replay Viewer"), () => { win.QueueFree(); _other.EmitSignal(BaseButton.SignalName.Pressed); }));      // 両方入っている時だけ
            if (PastJudge != null) top.AddChild(Btn(T("過去のラン", "Past Runs"), () => { win.QueueFree(); Past1(menu); }));      // このMODを入れる前のラン(PastView.cs)
            top.AddChild(Btn(T("×　閉じる", "×  Close"), win.QueueFree));

            HBoxContainer cols = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            box.AddChild(cols);
            VBoxContainer left = new() { CustomMinimumSize = new Vector2(286, 0) };
            cols.AddChild(left);
            HFlowContainer filter = new();
            left.AddChild(filter);
            ItemList runs = new() { FixedIconSize = new Vector2I(36, 36), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            left.AddChild(runs);
            Button drop = Btn(T("このランを消す", "Remove this run"), () => { });
            HBoxContainer acts = new();
            left.AddChild(acts);
            Control road = new() { CustomMinimumSize = new Vector2(0, 476), ClipContents = true, MouseFilter = Control.MouseFilterEnum.Stop };
            left.AddChild(road);
            left.AddChild(drop);

            // 吹き出し。ゲームのマウスの矢印は大きくて右下を隠すので、右上に出す。元からある吹き出しは Look() で見えなくしてある
            PanelContainer hover = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 100 };
            StyleBoxFlat hoverBox = (StyleBoxFlat)Look().GetStylebox("panel", "PanelContainer").Duplicate();
            (hoverBox.BgColor, hoverBox.BorderColor) = (new Color("#0c0f15"), new Color("#6d7c99"));
            hover.AddThemeStyleboxOverride("panel", hoverBox);
            Label hoverText = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
            hover.AddChild(hoverText);
            win.AddChild(hover);
            Vector2 mouse = Vector2.Zero;
            void Hover()
            {
                if (!GodotObject.IsInstanceValid(win) || !GodotObject.IsInstanceValid(hover)) return;
                Vector2 m = mouse;
                string say = "";
                for (Node? c = win.GuiGetHoveredControl(); c is Control q && say.Trim() == ""; c = c.GetParent()) say = q.GetTooltip(q.GetGlobalTransformWithCanvas().AffineInverse() * m);
                hover.Visible = say.Trim() != "";
                if (!hover.Visible) return;
                hoverText.Text = say;
                Vector2 z = hover.GetCombinedMinimumSize(), all0 = win.Size;
                hover.Size = z;
                float x = m.X + 22, y = m.Y - z.Y - 10;
                if (y < 4) (x, y) = (m.X + 64, 4);                                  // 上に入らない時は、矢印の右どなり
                if (x + z.X > all0.X - 4) x = Math.Max(4, m.X - z.X - 14);           // 右に入らない時は、左
                hover.Position = new Vector2(x, y);
            }
            win.WindowInput += e => { if (e is InputEventMouse mv) mouse = mv.Position; if (e is InputEventMouse) Callable.From(Hover).CallDeferred(); };
            win.MouseExited += () => hover.Visible = false;

            VBoxContainer right = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            cols.AddChild(right);
            Control chart = new() { CustomMinimumSize = new Vector2(0, 160), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Stop };
            right.AddChild(chart);
            HBoxContainer low = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            right.AddChild(low);
            ItemList floors = new() { FixedIconSize = new Vector2I(22, 22), CustomMinimumSize = new Vector2(290, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            low.AddChild(floors);
            VBoxContainer body = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            low.AddChild(body);

            ScrollContainer easyBox = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            body.AddChild(easyBox);
            VBoxContainer easy = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            easy.AddThemeConstantOverride("separation", 7);
            easyBox.AddChild(easy);
            RichTextLabel text = new() { BbcodeEnabled = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill, MetaUnderlined = false };
            body.AddChild(text);
            HBoxContainer line = new();
            body.AddChild(line);
            RichTextLabel name = new() { BbcodeEnabled = true, ScrollActive = false, ClipContents = true, AutowrapMode = TextServer.AutowrapMode.Off, CustomMinimumSize = new Vector2(100, 26), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            name.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
            line.AddChild(name);
            Button drill = Btn(T("このターンから練習", "Practice from this turn"), () => { });          // リプレイMODがあって、この戦闘の記録がある時だけ
            HBoxContainer line2 = new();             // リプレイMODで始める物は、見出しがつぶれないように、別の段にする
            body.AddChild(line2);
            line2.AddChild(drill);
            Button mix = Btn("", () => { });                                                        // 同じ戦闘を、引く順番を変えて最初から
            line2.AddChild(mix);
            CheckBox aiPlay = new() { Text = T("AIが打つ", "AI plays"), ButtonPressed = _aiPlay };      // 練習の窓で、AIが打つのを見る
            line2.AddChild(aiPlay);
            string made = "";                            // 今、右の欄に出している表
            (PanelContainer? Box, Action<int>? Flip) pair2 = default;
            Button things = Btn(T("デッキ", "Deck"), () => { });
            line.AddChild(things);
            Button unfold = Btn(T("ひらく", "Expand"), () => { }), fold = Btn(T("とじる", "Collapse"), () => { });
            line.AddChild(unfold);
            line.AddChild(fold);
            CheckBox byHp = new() { Text = T("戦闘後HPで見る", "HP after fight") };
            line.AddChild(byHp);
            PanelContainer kitBox = new();
            body.AddChild(kitBox);
            HFlowContainer kit = new();
            kitBox.AddChild(kit);
            ScrollContainer slide = new() { CustomMinimumSize = new Vector2(0, 164), VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, HorizontalScrollMode = ScrollContainer.ScrollMode.Auto };
            body.AddChild(slide);
            Control fight = new() { MouseFilter = Control.MouseFilterEnum.Pass, SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            slide.AddChild(fight);
            Tree table = new() { Columns = 6, HideRoot = true, ColumnTitlesVisible = true, SelectMode = Tree.SelectModeEnum.Row, AllowReselect = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            string[] titles = { T("行動", "Action"), T("起きたこと", "What happened"), T("AI評価", "Win rate"), T("差", "Diff"), T("戦闘後HP", "HP after"), T("AIなら", "AI's move") };
            int[] wide = { 230, 230, _en ? 76 : 66, 52, 86, 130 };
            for (int c = 0; c < 6; c++)
            {
                table.SetColumnTitle(c, titles[c]);
                table.SetColumnTitleAlignment(c, c is >= 2 and <= 4 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
                table.SetColumnExpand(c, c is < 2 or 5);
                table.SetColumnExpandRatio(c, c == 0 ? 6 : c == 1 ? 6 : 3);
                table.SetColumnCustomMinimumWidth(c, wide[c]);
                table.SetColumnClipContent(c, true);
            }
            body.AddChild(table);
            PanelContainer boardBox = new();
            HBoxContainer twin = new();                  // 左 = そのターンの盤面、右 = AIが1ターン目から打っていたら(AIと記録の表)
            body.AddChild(twin);
            boardBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            boardBox.SizeFlagsStretchRatio = 1.05f;
            twin.AddChild(boardBox);
            PanelContainer versus = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
            twin.AddChild(versus);
            VBoxContainer board = new();
            boardBox.AddChild(board);
            body.MoveChild(twin, table.GetIndex());      // 棒グラフのすぐ下。手札や山札を見ながら、下の表を読めるように

            List<Run> every = new(), all = new();
            Dictionary<string, string>? deckIds = null;
            bool details = false;                      // まとめを、くわしい方で出しているか
            bool kitOpen = true, kitWar = false, pileOpen = true;     // 持ち物の欄・山札の中身を出しているか(階を移っても覚えている)
            int shown = 0;                             // 盤面を出しているターン
            int act = 1;                               // 地図に出している層
            int seen = -1;                             // くわしい方で、最後に見ていた階
            string? only = null;             // キャラで絞りこみ
            Run? run = null;
            int sel = -1, now = -1;          // 選んでいる階(-1 = まとめ)、選んでいる棒
            List<Beat> beats = new();
            Dictionary<int, TreeItem> turnRow = new(), beatRow = new();

            JsonElement Floor() => run != null && sel >= 0 && sel < run.F.Count ? run.F[sel] : None;
            string Ch() => run?.Ch ?? "";

            void Relics(int floor)
            {
                foreach (Node c in relics.GetChildren()) { relics.RemoveChild(c); c.QueueFree(); }
                if (run == null) return;
                foreach (JsonElement r in L(P(run.D, "relics")).Where(r => (N(r[2]) ?? 1) <= floor))
                    if (Relic(S(r[0])) is { } t) relics.AddChild(Pic(t, 30, 30, Effect($"{S(r[1])}{T($"({S(r[2])}階)", $" (F{S(r[2])})")}", "relic", S(r[0]))));
                    else relics.AddChild(Word(S(r[1]), "#c3cbda"));
                JsonElement kit0 = P(floor <= run.F.Count ? run.F[floor - 1] : run.F.LastOrDefault(f => P(f, "kit").ValueKind == JsonValueKind.Object), "kit");
                List<string> bag = L(P(kit0, "potions")).Select(S).ToList();
                if (bag.Count > 0) relics.AddChild(new VSeparator { CustomMinimumSize = new Vector2(14, 30) });
                foreach (string p in bag)
                    if (Potion(p) is { } t) relics.AddChild(Pic(t, 30, 30, Effect(p, "potion", Find("POTION " + p))));
                    else relics.AddChild(Word(p, Card));
            }

            // 地図: 白い線が通った道、青い点線がAIのおすすめ(自分と違った所だけ)
            JsonElement ActMap() => run == null ? None : L(P(run.D, "maps")).FirstOrDefault(m => S(P(m, "act")) == act.ToString());

            void Acts()
            {
                foreach (Node c in acts.GetChildren()) { acts.RemoveChild(c); c.QueueFree(); }
                List<JsonElement> all1 = run == null ? new() : L(P(run.D, "maps"));
                road.Visible = acts.Visible = all1.Count > 0;
                foreach (JsonElement m in all1)
                {
                    int a = P(m, "act").GetInt32();
                    Button b = Btn(T($"{a}層", $"Act {a}"), () => { act = a; Acts(); });
                    b.Modulate = new Color(1, 1, 1, a == act ? 1 : .5f);
                    acts.AddChild(b);
                }
                road.TooltipText = "";
                road.QueueRedraw();
            }

            Vector2 Spot(int c, int r, int rows) => new(38 + c * (road.Size.X - 76) / 6, road.Size.Y - 50 - r * (road.Size.Y - 84) / Math.Max(1, rows));      // 紙の端の破れにかからないよう、まわりを空ける

            road.Draw += () =>
            {
                road.DrawRect(new Rect2(Vector2.Zero, road.Size), new Color("#181c23"));
                JsonElement m = ActMap();
                List<JsonElement> pts = L(P(m, "pts"));
                if (pts.Count == 0) return;
                int rows = pts.Max(p => p[1].GetInt32());
                string theme = S(P(m, "theme"));                          // 原作の紙の地図を敷く(上・中・下の3枚。ReplaySpire と同じ)
                Texture2D?[] sheet = new[] { "top", "middle", "bottom" }.Select(x => theme == "" ? null : Tex($"res://images/packed/map/map_bgs/{theme}/map_{x}_{theme}.png")).ToArray();
                bool paper = sheet.All(x => x != null);
                float tall = (road.Size.Y - 20) / 3;
                if (paper)
                {
                    (float l, float r) = Edge(theme, sheet);              // 絵の左右の透明な所を、枠の外へ出す
                    float wide = (road.Size.X - 8) / (1 - l - r);
                    for (int i = 0; i < 3; i++) road.DrawTextureRect(sheet[i]!, new Rect2(4 - l * wide, i * tall, wide, tall + 1), false);
                }
                Color thin = paper ? new Color(.36f, .28f, .18f, .6f) : new Color("#3a4256"), mine = new(paper ? "#8a2f20" : "#e9e2c8"), hint = new(paper ? "#1c5fc4" : "#5aa9ff");
                Dictionary<(int, int), int> floorAt = new();
                foreach (JsonProperty g in P(m, "go").EnumerateObject()) floorAt[(g.Value[0].GetInt32(), g.Value[1].GetInt32())] = int.Parse(g.Name);
                foreach (JsonElement p in pts)
                    foreach (JsonElement c in L(p[3]))
                        road.DrawLine(Spot(p[0].GetInt32(), p[1].GetInt32(), rows), Spot(c[0].GetInt32(), c[1].GetInt32(), rows), thin, 1.5f, true);
                Vector2? before = null;
                foreach (((int c, int q) k, int _) in floorAt.OrderBy(x => x.Value))
                {
                    Vector2 to = Spot(k.c, k.q, rows);
                    if (before is { } b) road.DrawLine(b, to, mine, 3.5f, true);
                    before = to;
                }
                HashSet<(int, int)> tips = new();
                foreach (JsonProperty g in P(m, "ai").EnumerateObject())
                {
                    if (!P(P(m, "go"), g.Name).ValueKind.Equals(JsonValueKind.Array)) continue;
                    JsonElement from = P(P(m, "go"), g.Name);
                    (int, int) to = (g.Value[0].GetInt32(), g.Value[1].GetInt32());
                    tips.Add(to);
                    road.DrawDashedLine(Spot(from[0].GetInt32(), from[1].GetInt32(), rows), Spot(to.Item1, to.Item2, rows), hint, 2.5f, 6);
                }
                Font font = road.GetThemeDefaultFont();
                int first = pts.Where(p => S(p[2]) == "Boss").Select(p => p[1].GetInt32()).DefaultIfEmpty(-1).Min();
                List<JsonElement> lords = L(P(m, "boss"));
                foreach (JsonElement p in pts)
                {
                    (int c, int q) k = (p[0].GetInt32(), p[1].GetInt32());
                    Vector2 at = Spot(k.c, k.q, rows);
                    bool been = floorAt.TryGetValue(k, out int fl);
                    float z = been ? 25 : 18;
                    if (been && fl == sel + 1) road.DrawCircle(at, 16, new Color("#5b8def"));
                    if (tips.Contains(k)) road.DrawArc(at, 13, 0, Mathf.Tau, 24, hint, 2.5f, true);
                    string kind = S(p[2]) switch { "Monster" => "monster", "Elite" => "elite", "RestSite" => "rest_site", "Shop" => "shop", "Treasure" => "treasure", "Boss" => "elite", "Unknown" => "event", _ => "" };
                    Texture2D? t = been && fl <= run!.F.Count ? Place(run.F[fl - 1]) : kind == "" ? null : Tex($"res://images/ui/run_history/{kind}.png");
                    if (S(p[2]) == "Boss")                                    // ボスは、戦っていなくても地図に絵が出ている
                    {
                        if (!been && k.q - first < lords.Count) t = Tex($"res://images/ui/run_history/{S(lords[k.q - first]).ToLowerInvariant()}.png") ?? t;
                        z = 28;
                        road.DrawCircle(at, 15, new Color(.08f, .09f, .12f, .55f));       // 紙と似た色のボスの絵も見えるように、後ろを暗くする
                    }
                    if (t != null) road.DrawTextureRect(t, new Rect2(at - new Vector2(z / 2, z / 2), new Vector2(z, z)), false, new Color(1, 1, 1, been || tips.Contains(k) || S(p[2]) == "Boss" ? 1 : paper ? .7f : .45f));
                    else road.DrawCircle(at, 5, new Color("#8a93a6"));
                }
                List<JsonElement> marks = sel < 0 ? Points() : new();       // かんたんな画面では、分岐点の番号も出す
                for (int i = 0; i < marks.Count; i++)
                    if (P(P(m, "go"), S(P(marks[i], "n"))) is { ValueKind: JsonValueKind.Array } g)
                    {
                        Vector2 at = Spot(g[0].GetInt32(), g[1].GetInt32(), rows) + new Vector2(14, -9);
                        road.DrawCircle(at, 8, new Color((N(P(marks[i], "d")) ?? 0) < 0 ? "#d04848" : "#2f9e5f"));
                        road.DrawString(font, at + new Vector2(-8, 5), (i + 1).ToString(), HorizontalAlignment.Center, 16, 12, Colors.White);
                    }
                road.DrawString(font, new Vector2(8, road.Size.Y - 7), T((paper ? "赤" : "白") + ": 通った道　青: AIのおすすめ", (paper ? "Red" : "White") + ": your path   Blue: AI's pick"), HorizontalAlignment.Left, -1, 12, new Color(Dim));
            };

            // その点に近い地図の点。(列, 段, 通った階か0)
            (int C, int R, int Floor, string Kind)? Under(Vector2 at)
            {
                JsonElement m = ActMap();
                List<JsonElement> pts = L(P(m, "pts"));
                if (pts.Count == 0) return null;
                int rows = pts.Max(p => p[1].GetInt32());
                JsonElement p = pts.OrderBy(p => Spot(p[0].GetInt32(), p[1].GetInt32(), rows).DistanceTo(at)).First();
                (int c, int q) = (p[0].GetInt32(), p[1].GetInt32());
                if (Spot(c, q, rows).DistanceTo(at) > 15) return null;
                foreach (JsonProperty g in P(m, "go").EnumerateObject()) if (g.Value[0].GetInt32() == c && g.Value[1].GetInt32() == q) return (c, q, int.Parse(g.Name), S(p[2]));
                return (c, q, 0, S(p[2]));
            }
            road.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && Under(b.Position) is { Floor: > 0 } hit) Pick(hit.Floor - 1);
                else if (e is InputEventMouseMotion mm)
                {
                    if (Under(mm.Position) is not { } u) { road.TooltipText = ""; return; }
                    string t = u.Kind switch { "Monster" => Rm("敵"), "Elite" => Rm("エリート"), "RestSite" => Rm("休憩所"), "Shop" => Rm("店"), "Treasure" => Rm("宝箱"), "Boss" => Rm("ボス"), "Unknown" => T("? の部屋", "? room"), _ => Rm("はじまり") };
                    if (u.Floor > 0 && u.Floor <= run!.F.Count) { JsonElement f = run.F[u.Floor - 1]; t = $"{Fl(u.Floor.ToString())} {Rm(S(P(f, "room")))} {S(P(f, "foe"))}\n{T("評価", "Win rate")} {Pct(N(P(f, "win")))}　HP {S(P(f, "hp0"))}→{S(P(f, "hp"))}"; }
                    else if (u.Kind == "Boss")
                    {
                        List<JsonElement> lords = L(P(ActMap(), "boss"));
                        int nth = u.R - L(P(ActMap(), "pts")).Where(p => S(p[2]) == "Boss").Min(p => p[1].GetInt32());
                        if (nth < lords.Count && Find("BOSS " + S(lords[nth])) is { Length: > 0 } name) t = T($"{(nth > 0 ? "2体目の" : "")}ボス: {name}(戦っていない)", $"{(nth > 0 ? "2nd boss" : "Boss")}: {name} (not fought)");
                    }
                    foreach (JsonProperty g in P(ActMap(), "ai").EnumerateObject())
                        if (g.Value[0].GetInt32() == u.C && g.Value[1].GetInt32() == u.R) t += "\n" + T($"{g.Name}階から、AIのおすすめ({Pct(N(g.Value[2]))})", $"AI's pick from F{g.Name} ({Pct(N(g.Value[2]))})");
                    road.TooltipText = t;
                }
            };
            road.Resized += road.QueueRedraw;

            // 表の1行。差は色つきの地にして、エクセルの色分けのように見せる
            TreeItem Line(TreeItem? parent, string what, string did, double? w, double? d, string hp, string ai, string? tone = null, bool calm = false)      // calm = 自分のミスではない動き(AIと同じ手・敵の番)。色を付けない
            {
                TreeItem x = table.CreateItem(parent);
                string[] cell = { what, did, w == null ? "–" : Pct(w), d is { } v && Math.Round(v * 100) != 0 ? Sign(Math.Round(v * 100)) : "", hp, ai };
                for (int c = 0; c < 6; c++)
                {
                    x.SetText(c, cell[c]);
                    if (c is >= 2 and <= 4) x.SetTextAlignment(c, HorizontalAlignment.Right);
                    if (c is 0 or 1 or 5) x.SetAutowrapMode(c, _en ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Arbitrary);
                    x.SetTooltipText(c, " ");
                }
                x.SetCustomColor(1, new Color("#9aa4b8"));
                x.SetCustomColor(4, new Color("#9aa4b8"));
                if (calm) x.SetCustomColor(3, new Color("#7f8aa0"));
                else if (d is { } q && Math.Abs(q) >= .015)
                {
                    Color bg = new(q > 0 ? "#2f9e5f" : "#d04848");
                    bg.A = (float)Math.Clamp(Math.Abs(q) * 6, .18, .8);
                    x.SetCustomBgColor(3, bg);
                    x.SetCustomColor(3, Colors.White);
                }
                if (tone != null) x.SetCustomColor(5, new Color(tone));
                return x;
            }

            TreeItem Head(string what, string did = "", double? w = null, double? d = null, string hp = "", string ai = "", string? tone = null, TreeItem? under = null)
            {
                TreeItem x = Line(under ?? table.GetRoot(), what, did, w, d, hp, ai, tone);
                if (w == null) x.SetText(2, "");
                for (int c = 0; c < 6; c++) if (c != 3 || d is not { } v || Math.Abs(v) < .015) x.SetCustomBgColor(c, new Color("#202735"));
                x.SetCustomColor(0, Colors.White);
                x.SetCustomColor(1, new Color("#c3cbda"));
                return x;
            }

            void Fill()
            {
                table.Clear();
                table.CreateItem();
                (turnRow, beatRow, beats, now) = (new(), new(), new(), -1);
                JsonElement f = Floor();
                List<JsonElement> turns = L(P(f, "turns")), rows = L(P(f, "table"));
                TreeItem? pack = null;
                List<JsonElement> came = L(P(f, "came"));
                if (rows.Count > 0 && came.Count > 2 && N(came[0]) is { } was && N(came[1]) is { } then)      // 戦う前に決まっていた分。打ち方のせいと分けて見せる
                {
                    JsonElement e1 = P(rows[0], "eng");
                    string all = e1.ValueKind == JsonValueKind.Object && (then < .6 || (N(P(e1, "a")[0]) ?? 0) >= .7 * (N(P(e1, "n")) ?? 1)) ? T($"。AIが初めから全部打っても {S(P(e1, "n"))}回中{S(P(e1, "a")[0])}回勝ち", $". Playing it all, the AI won {S(P(e1, "a")[0])} of {S(P(e1, "n"))}") : "";
                    TreeItem x = Line(null, T("戦闘に入った", "Entered the fight"), T($"入る前 {Pct(was)} → 入った時 {Pct(then)}{all}", $"Before {Pct(was)} → on entering {Pct(then)}{all}"), then, then - was, S(P(rows[0], "h")), S(came[2]), (came.Count > 3 ? B(came[3]) : S(came[2]) == "同じ道") ? "#7f8aa0" : "#8fb8ff");
                    x.SetMetadata(0, -P(rows[0], "t").GetInt32());
                }
                for (int at = 0; at < rows.Count; at++)
                {
                    JsonElement t = rows[at];
                    int n = P(t, "t").GetInt32();
                    if (rows.Count > 8 && at % 5 == 0)          // 長い戦闘は、5ターンずつの束にしてたたむ
                    {
                        List<JsonElement> five = rows.Skip(at).Take(5).ToList();
                        HashSet<int> ns = five.Select(x => P(x, "t").GetInt32()).ToHashSet();
                        List<JsonElement> sums = turns.Where(x => ns.Contains(P(x, "t").GetInt32())).ToList();
                        List<JsonElement> all5 = five.SelectMany(x => L(P(x, "rows"))).Where(m => !B(P(m, "fin"))).ToList();
                        double? w1 = all5.Select(m => N(P(m, "w"))).LastOrDefault(v => v != null), from = N(P(five[0], "w"));
                        int no = all5.Count(m => S(P(m, "mk")) == "no"), ok = all5.Count(m => S(P(m, "mk")) == "good");
                        pack = Head(T($"ターン {ns.Min()}〜{ns.Max()}", $"Turns {ns.Min()}-{ns.Max()}"), $"HP {S(P(P(sums.FirstOrDefault(), "s"), "hp"))}　{T("与", "dealt")} {sums.Sum(x => N(P(x, "dealt")) ?? 0)}　{T("被", "took")} {sums.Sum(x => N(P(x, "took")) ?? 0)}", w1, null, all5.Select(m => S(P(m, "h"))).LastOrDefault(v => v != "") ?? "", (no > 0 ? T($"違う手 {no}　", $"Worse {no}  ") : "") + (ok > 0 ? T($"良い手 {ok}", $"Better {ok}") : ""), no > 0 ? Bad : Good);
                        if (w1 - from is { } g && Math.Round(g * 100) != 0) { pack.SetText(3, Sign(Math.Round(g * 100))); pack.SetCustomColor(3, new Color(g > 0 ? Good : Bad)); }
                        for (int c = 0; c < 6; c++) pack.SetCustomBgColor(c, new Color("#2a3550"));
                        pack.SetMetadata(0, -1000 - n);
                        pack.Collapsed = true;
                    }
                    JsonElement s = turns.FirstOrDefault(x => P(x, "t").GetInt32() == n);
                    double? w0 = N(P(t, "w")), last = w0;
                    List<JsonElement> moves = L(P(t, "rows"));
                    int bad = moves.Count(m => S(P(m, "mk")) == "no"), good = moves.Count(m => S(P(m, "mk")) == "good");
                    JsonElement eng = P(t, "eng");
                    string v0 = S(P(eng, "v"));
                    TreeItem h = Head(T($"ターン {n}", $"Turn {n}"), $"HP {S(P(P(s, "s"), "hp"))}　{T("与", "dealt")} {S(P(s, "dealt"))}　{T("被", "took")} {S(P(s, "took"))}", null, null, "", v0 switch { "bad" => T("打ち方で差が出た", "Your play cost you"), "good" => T("AIに負けない手", "As good or better"), "even" => T("AIと同じくらい", "About the same"), _ => (bad > 0 ? T($"違う手 {bad}　", $"Worse {bad}  ") : "") + (good > 0 ? T($"良い手 {good}", $"Better {good}") : "") }, v0 == "bad" || (v0 == "" && bad > 0) ? Bad : v0 == "even" ? "#7f8aa0" : Good, pack);
                    h.SetMetadata(0, -n);
                    if ((N(P(s, "took")) ?? 0) > 0) h.SetCustomColor(1, new Color("#e6b0b0"));
                    turnRow[n] = h;
                    if (eng.ValueKind == JsonValueKind.Object && v0 != "end")      // AIが同じ手札から打ち直した手順と、その結果
                    {
                        JsonElement a = P(eng, "a"), y = P(eng, "y");
                        string score = T($"勝ち AI {S(a[0])}/{S(P(eng, "n"))}・あなた {S(y[0])}/{S(P(eng, "n"))}", $"Wins: AI {S(a[0])}/{S(P(eng, "n"))}, you {S(y[0])}/{S(P(eng, "n"))}") + (S(a[0]) == S(y[0]) ? T($"\n残りHP AI {S(a[1])}・あなた {S(y[1])}", $"\nHP left: AI {S(a[1])}, you {S(y[1])}") : "");
                        TreeItem x = Line(h, T("AIが打ち直すなら", "AI's replay"), string.Join(" → ", L(P(eng, "line")).Select(S)) is { Length: > 0 } q ? q : T("ターン終了", "End turn"), null, null, "", score, v0 == "bad" ? Bad : v0 == "good" ? Good : "#7f8aa0");
                        x.SetText(2, "");
                        x.SetCustomColor(0, new Color("#8fb8ff"));
                        x.SetCustomColor(1, new Color(v0 == "bad" ? "#cfe0ff" : "#8f9ab0"));
                        for (int c = 0; c < 6; c++) x.SetCustomBgColor(c, new Color("#1c2740"));
                        x.SetMetadata(0, -n);
                    }
                    double? hp = N(P(t, "h"));
                    foreach (JsonElement m in moves)
                    {
                        double? w = N(P(m, "w")), d = w != null && last != null ? w - last : null;
                        bool end = B(P(m, "end")), fin = B(P(m, "fin"));
                        string sub = string.Join(T("・", ", "), L(P(m, "sub")).Select(S)), mk = S(P(m, "mk")), fx = string.Join(T("・", ", "), L(P(m, "fx")).Select(S));
                        if (end)
                        {
                            fx = string.Join(T("、", ", "), L(P(s, "enemy")).Select(e => S(e[0]) + " " + Next(e[1])));
                            fx += (fx != "" ? "　→　" : "") + ((N(P(s, "took")) ?? 0) > 0 ? T($"{S(P(s, "took"))}ダメージ", $"{S(P(s, "took"))} damage") : T("ダメージなし", "no damage"));
                        }
                        string ai = S(P(m, "ai")), alt = S(P(m, "alt")), other = alt != "" ? (B(P(m, "late")) ? T("先に ", "First: ") : "") + alt : B(P(m, "same")) ? T("同じ", "Same") : "";      // other = 差が小さいか、順番だけ違う手
                        if (ai != "" && B(P(m, "late"))) ai = T("先に ", "First: ") + ai;
                        JsonElement j = P(m, "ej");
                        if (ai != "" && j.ValueKind == JsonValueKind.Object) ai += T($"(残りHP あなた{S(P(j, "y")[0])}・AI{S(P(j, "a")[0])})", $" (HP left: you {S(P(j, "y")[0])}, AI {S(P(j, "a")[0])})");
                        bool calm = end || v0 is "even" or "good" or "end" || (ai == "" && alt == "");      // 打ち直しても差が無かったターン・AIと同じ手・敵の番は、下がっても赤くしない
                        TreeItem x = Line(h, (end ? T("敵の番", "Enemy turn") : One(S(P(m, "p")), s)) + (sub != "" ? $"{T("", " ")}({(end ? T("次の手札で ", "next hand: ") : "")}{sub})" : ""), fx, w, d, S(P(m, "h")), ai != "" ? ai : other, ai == "" ? alt == "" ? "#6b7488" : "#8fb8ff" : mk == "good" ? Good : Bad, calm);
                        if (Art(m, Ch()) is { } art) { x.SetIcon(0, art); x.SetIconMaxWidth(0, 34); }
                        if (end || fin) x.SetCustomColor(0, new Color("#9aa4b8"));
                        if (fin) { x.ClearCustomBgColor(3); x.SetCustomColor(3, new Color("#cfd6e4")); }
                        x.SetMetadata(0, beats.Count);
                        beatRow[beats.Count] = x;
                        beats.Add(new Beat { T = n, R = m, W = w, H = N(P(m, "h")), D = d, Calm = calm });
                        if (!fin) last = w ?? last;
                        hp = N(P(m, "h")) ?? hp;
                    }
                    double? move = last - w0;
                    h.SetText(2, Pct(last));
                    h.SetText(3, move is { } v && Math.Round(v * 100) != 0 ? Sign(Math.Round(v * 100)) : "");
                    if (move is { } z && Math.Abs(z) >= .015) { h.SetCustomColor(3, new Color(z > 0 ? Good : v0 == "bad" || (v0 == "" && bad > 0) ? Bad : "#9aa4b8")); }
                    h.SetText(4, hp?.ToString() ?? "");
                    h.Collapsed = v0 != "bad";                             // 打ち方で差が出たターンは、はじめから開いておく
                    if (v0 == "bad" && pack != null) pack.Collapsed = false;
                }
                List<JsonElement> steps = L(P(f, "steps"));
                List<JsonElement> got = L(P(f, "got"));
                if (steps.Count > 0 || got.Count > 0)
                {
                    TreeItem h = Head(rows.Count > 0 ? T("戦闘の後", "After the fight") : T("この階でしたこと", "What you did here"));
                    foreach (JsonElement s in steps)
                    {
                        List<JsonElement> pick = s.GetArrayLength() > 7 ? L(s[6]) : new();
                        double mine = s.GetArrayLength() > 7 ? N(s[7]) ?? 0 : 0;
                        TreeItem x = Line(h, S(s[0]), s.GetArrayLength() > 5 ? S(s[5]) : "", N(s[2]), N(s[2]) - N(s[1]), "", B(s[3]) ? S(s[4]) : pick.Count > 0 && mine >= .5 ? T($"AIも同じ({Pct(mine)})", $"Same as AI ({Pct(mine)})") : "", B(s[3]) ? Bad : Good);
                        foreach (JsonElement q in pick)                 // その場の選択肢と、AIが選ぶ割合
                        {
                            TreeItem y = Line(x, (B(q[2]) ? "● " : "○ ") + S(q[0]), B(q[2]) ? T("← 選んだ", "← your pick") : "", null, null, "", T($"AIが選ぶ割合 {Pct(N(q[1]))}", $"AI picks it {Pct(N(q[1]))}"), N(q[1]) >= .5 ? Good : Dim);
                            y.SetText(2, "");
                            y.SetCustomColor(0, new Color(B(q[2]) ? Card : "#9aa4b8"));
                        }
                        if (pick.Count > 3) x.Collapsed = true;          // 店のように選択肢が多い所は、たたんでおく
                    }
                    foreach (JsonElement g in got) { TreeItem x = Line(h, T($"呪い「{S(g[0])}」が付いた", $"Got a curse: {S(g[0])}"), S(g[1]), null, null, "", ""); x.SetText(2, ""); x.SetCustomColor(0, new Color(Bad)); }
                }
                foreach (JsonElement a in L(P(f, "alt")))
                {
                    TreeItem h = Head(T("カード報酬", "Card reward"), T("その札を持っている時の評価。差は、取った物との差", "Win rate with that card in the deck, compared with your pick"));
                    double? took = L(a).Where(c => B(c[2])).Select(c => N(c[1])).FirstOrDefault();
                    foreach (JsonElement c in L(a))
                    {
                        TreeItem x = Line(h, S(c[0]), B(c[2]) ? T("← 選んだ", "← your pick") : "", N(c[1]), B(c[2]) ? null : N(c[1]) - took, "", "");
                        if (B(c[2])) { x.SetCustomColor(0, new Color(Card)); x.SetCustomColor(1, new Color(Card)); }
                    }
                }
                foreach (JsonElement m in L(P(f, "moves")).Where(m => S(P(m, "k")) == "Map"))
                    Head(T("次の道", "Next path"), S(P(m, "pick")), null, null, "", S(P(m, "mk")) == "no" ? S(L(P(m, "ai"))[0][0]) : "", Bad);
            }

            // 敵が1体だけなら、狙った相手の名前は書かない(幅の節約)
            string One(string pick, JsonElement s) => L(P(P(s, "s"), "foes")).Count <= 1 ? pick.Split(" → ")[0] : pick;

            Label Word(string x, string col, float w = 0)
            {
                Label l = new() { Text = x, CustomMinimumSize = new Vector2(w, 0), ClipText = w > 0, VerticalAlignment = VerticalAlignment.Center };
                l.AddThemeColorOverride("font_color", new Color(col));
                return l;
            }

            // 札の番号。デッキに無い札(戦闘中に作った札など)は、ゲームの一覧から名前で探す
            string IdOf(string label)
            {
                string n = label.TrimEnd('+');
                deckIds ??= run!.F.SelectMany(f => L(P(P(f, "kit"), "deck"))).GroupBy(c => S(c[0]).TrimEnd('+')).ToDictionary(g => g.Key, g => S(g.First()[1]));
                return deckIds.TryGetValue(n, out string? id) ? id : Find(n) is { Length: > 5 } to ? to[5..] : "";
            }

            // 札を並べる。名前はマウスを乗せると効果といっしょに出る(named なら横にも書く)。絵が見つからない物は名前で出す
            void Row(HFlowContainer into, string title, IEnumerable<(string Name, string Id, int N)> x, float w, float h, bool named = false)
            {
                into.AddChild(Word(title, Dim));
                bool any = false;
                foreach ((string label, string id, int n) in x)
                {
                    any = true;
                    bool up = label.EndsWith('+');
                    string tail = (up ? "+" : "") + (n > 1 ? "×" + n : ""), tip = Effect(label, "card", id, up);
                    HBoxContainer one = new() { TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Stop };
                    one.AddThemeConstantOverride("separation", 2);
                    into.AddChild(one);
                    Texture2D? art = CardArt(id, Ch());
                    if (art != null) one.AddChild(Pic(art, w, h, tip));
                    string say = art == null || named ? label.TrimEnd('+') + tail : tail;
                    if (say != "") one.AddChild(Word(say, up ? Up : Card));
                }
                if (!any) into.AddChild(Word(T("なし", "none"), Dim));
                into.AddChild(new Control { CustomMinimumSize = new Vector2(8, 0) });
            }

            IEnumerable<(string, string, int)> Cards(JsonElement x) => L(x).Select(c => (S(c[0]), S(c[1]), (int)(N(c[2]) ?? 1)));

            void Kit()
            {
                foreach (Node c in kit.GetChildren()) { kit.RemoveChild(c); c.QueueFree(); }
                JsonElement k = P(Floor(), "kit");
                things.Visible = k.ValueKind == JsonValueKind.Object;
                bool on = beats.Count > 0 ? kitWar : kitOpen;      // 戦闘の階では、手札・山札・捨て札で分かるので、ふだんはしまっておく
                kitBox.Visible = things.Visible && on;
                things.Text = T("デッキ", "Deck") + (on ? " ▲" : " ▼");
                if (kitBox.Visible) Row(kit, T($"デッキ{S(P(k, "n"))}枚", $"Deck ({S(P(k, "n"))})"), Cards(P(k, "deck")), 38, 28);
            }

            void Board(int turn)
            {
                shown = turn;
                Drill();
                Versus();
                foreach (Node c in board.GetChildren()) { board.RemoveChild(c); c.QueueFree(); }
                JsonElement t = L(P(Floor(), "turns")).FirstOrDefault(x => P(x, "t").GetInt32() == turn), s = P(t, "s");
                boardBox.Visible = s.ValueKind == JsonValueKind.Object;
                if (!boardBox.Visible) { versus.Visible = false; return; }
                List<JsonElement> foes = L(P(s, "foes"));
                GridContainer pair = new() { Columns = foes.Count > 1 && !versus.Visible ? 2 : 1 };
                HFlowContainer Side(Container into, string who, JsonElement e, string col, string more)
                {
                    HFlowContainer row = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                    into.AddChild(row);
                    row.AddChild(Word(who, "#ffffff", into == board ? 170 : foes.Count > 1 ? 118 : 170));
                    double hp = N(P(e, "hp")) ?? 0, max = Math.Max(1, N(P(e, "max")) ?? 1);
                    float wide = into != board && foes.Count > 1 ? 130 : 200;
                    Control bar = new() { CustomMinimumSize = new Vector2(wide, 24) };
                    bar.Draw += () =>
                    {
                        bar.DrawRect(new Rect2(0, 3, wide, 18), new Color("#3a3f4b"));
                        bar.DrawRect(new Rect2(0, 3, (float)(wide * Math.Clamp(hp / max, 0, 1)), 18), new Color(col));
                        bar.DrawString(bar.GetThemeDefaultFont(), new Vector2(0, 17), $"{hp}/{max}", HorizontalAlignment.Center, wide, 14, Colors.White);
                    };
                    row.AddChild(bar);
                    if (N(P(e, "block")) > 0) row.AddChild(Word($"{T("ブロック", "Block")} {S(P(e, "block"))}", "#9cc4ff"));
                    if (more != "") row.AddChild(Word(more, "#e6ebf5"));
                    foreach (JsonElement p in L(P(e, "powers")))
                    {
                        string title = S(p[0]), amt = N(p[1]) is { } n && n != 0 && n != 1 ? n.ToString() : "";
                        if (Power(S(P(P(run!.D, "pow"), title))) is { } icon)
                        {
                            row.AddChild(Pic(icon, 24, 24, $"{title} {amt}"));
                            if (amt != "") row.AddChild(Word(amt, "#c3cbda"));
                        }
                        else row.AddChild(Word(title + (amt != "" ? " " + amt : ""), "#9aa4b8"));
                    }
                    return row;
                }
                Side(board, T($"自分(ターン{turn}の初め)", $"You (start of turn {turn})"), s, "#3d9a68", $"{T("エナジー", "Energy")} {S(P(s, "energy"))}");
                board.AddChild(pair);
                foreach (JsonElement e in foes) Side(pair, S(P(e, "name")), e, "#b8483f", T("次: ", "Next: ") + Next(P(e, "intents")));
                List<JsonElement> pile = L(P(t, "pile")), count = L(P(s, "piles"));
                HFlowContainer hand = new();
                board.AddChild(hand);
                Row(hand, T("手札", "Hand"), L(P(s, "hand")).Select(c => (S(c[0]), IdOf(S(c[0])), 1)), 36, 27, true);
                if (count.Count < 3) return;
                HFlowContainer piles = new();
                board.AddChild(piles);
                Button more = Btn(pileOpen && pile.Count == 3 ? "▲" : T($"山札 {S(count[0])}・捨て札 {S(count[1])}・廃棄 {S(count[2])}", $"Draw {S(count[0])}, Discard {S(count[1])}, Exhaust {S(count[2])}") + $"{(pile.Count == 3 ? " ▼" : "")}", () => { pileOpen = !pileOpen; Board(shown); });
                more.Disabled = pile.Count < 3;
                more.TooltipText = T("中身を出す/しまう。山札は種類の順で、引く順番ではありません", "Show or hide the piles. The draw pile is sorted by type, not in draw order.");
                foreach (string q in new[] { "normal", "hover", "pressed", "disabled" }) more.AddThemeStyleboxOverride(q, new StyleBoxEmpty());
                more.AddThemeColorOverride("font_color", new Color("#8fb8ff"));
                piles.AddChild(more);
                if (pileOpen && pile.Count == 3)
                    for (int i = 0; i < 3; i++)
                        if (L(pile[i]).Count > 0) Row(piles, new[] { T("山札", "Draw "), T("捨て札", "Discard "), T("廃棄", "Exhaust ") }[i] + S(count[i]), Cards(pile[i]), 32, 24);
            }

            // リプレイMODの記録があれば、見ているターンから練習できる
            string? Tape() => run != null && beats.Count > 0 && long.TryParse(Path.GetFileName(run.Dir), out long began) && ReplayLink.Files(began, () => { if (GodotObject.IsInstanceValid(drill)) Drill(); }).TryGetValue(sel + 1, out string? f) ? f : null;

            void Drill()
            {
                line2.Visible = Tape() != null;
                mix.Text = _aiPlay ? T("▶ シャッフルで見る", "▶ Watch shuffled") : T("▶ シャッフル", "▶ Shuffled");
                aiPlay.TooltipText = T("練習の窓で、AIが代わりに打つのを見ます。いつでも止めて、そこから自分で打てます。\n「ターン○から」は、その前のターンまでを自分が打った通りに進めて、そこからAIが打ちます", "Watch the AI play in the practice window. You can stop it at any time and play on yourself.\n\"From turn N\" repeats your own moves up to that turn, then the AI takes over.");
                mix.TooltipText = T("リプレイMODで、同じ相手に、引く順番と敵の動きを変えて、1ターン目からやり直します(別の窓が開きます。本物のセーブには影響しません)", "Replay this fight from turn 1 with different draws and enemy moves, using ReplaySpire.\nOpens another game window; your real save is not touched.");
                drill.Text = _aiPlay ? T($"▶ ターン{Math.Max(1, shown)}からAIを見る", $"▶ Watch the AI from turn {Math.Max(1, shown)}") : T($"▶ ターン{Math.Max(1, shown)}から練習", $"▶ Practice from turn {Math.Max(1, shown)}");
                drill.TooltipText = T("リプレイMODで、同じ引き・同じ敵の動きのまま、このターンからやり直します(別の窓が開きます。本物のセーブには影響しません)", "Replay from this turn with the same draws and enemy moves, using ReplaySpire.\nOpens another game window; your real save is not touched.");
            }
            // 右の欄: AIが1ターン目から打っていたら(表は TableMaker が裏で作る。練習の窓で、1ターン目からAIだけに打たせた時にもできる)
            Control over = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
            win.AddChild(over);
            over.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            string? Sheet() { try { return Tape() is { } f && AutoPlay.Table(f) is { } x && File.Exists(x) && File.ReadAllText(x) is { } y && y.Contains("\"v\":2") ? y : null; } catch { return null; } }
            pair2 = CompareBox(over, Look(), Sheet, () => "AI");
            string State() => Tape() is { } f ? $"{f}|{Sheet()?.Length}|{TableMaker.Job(f)}|{TableMaker.Why(f)}|{PastReady()}" : "";
            // このランの、記録がある戦闘の全部。今見ている戦闘から先に作る
            void MakeAll()
            {
                if (!long.TryParse(Path.GetFileName(run!.Dir), out long began)) return;
                string first = Tape() ?? "";
                List<string> files = ReplayLink.Files(began, () => { }).OrderBy(x => x.Key).Select(x => x.Value).Where(x => ReplayLink.IsFight(x) && !AutoPlay.Complete(x)).OrderBy(x => x == first ? 0 : 1).ToList();
                bool ready = PastReady();
                ConfirmationDialog ask = new() { Title = T("AIとの見比べ表", "Compare with the AI"), Theme = Look(), Exclusive = false, OkButtonText = T("はい", "Yes"), CancelButtonText = T("いいえ", "No"),
                    DialogText = !ready ? T("AIの準備ができていません。少し待ってから、もう一度押してください。", "The AI is not ready yet. Please wait a little and try again.")
                        : T($"このランのAIとの見比べ表を作成します({files.Count}戦)。\n少し時間がかかる場合があります。裏で動くので、その間もふり返りは見られます。\n(ランを始めると止まります)", $"Make the tables that compare this run with the AI ({files.Count} fights)?\nThis can take a while. It runs in the background, so you can keep using the review.\n(It stops when you start a run.)") };
                win.AddChild(ask);
                ask.Canceled += ask.QueueFree;
                ask.Confirmed += () => { ask.QueueFree(); if (ready) { TableMaker.Start(files); Versus(); } };
                ask.PopupCentered();
            }
            void Versus()
            {
                string? f = Tape(), s = Sheet();
                made = State();
                foreach (Node c in versus.GetChildren()) { versus.RemoveChild(c); c.QueueFree(); }
                versus.Visible = f != null && (s != null || TableMaker.Can);
                if (!versus.Visible) { if (pair2.Box != null) pair2.Box.Visible = false; return; }
                VBoxContainer all = new();
                versus.AddChild(all);
                HBoxContainer head = new();
                all.AddChild(head);
                Label say = Word("", "#ffffff");
                (say.SizeFlagsHorizontal, say.ClipText, say.VerticalAlignment) = (Control.SizeFlags.ExpandFill, true, VerticalAlignment.Center);
                head.AddChild(say);
                if (s == null)
                {
                    string? why = TableMaker.Why(f!);
                    var job = TableMaker.Job(f!);
                    say.Text = T("AIが1ターン目から打っていたら", "If the AI had played it from turn 1");
                    Label note = Word(job is { } q ? T($"このランの表を作っています({q.Now} / {q.All})。できた戦闘から出ます。ほかの所を見ていて大丈夫です", $"Making the tables for this run ({q.Now} / {q.All}). Each one appears when it is done, and you can keep looking around")
                        : why != null ? T("作れませんでした: ", "Could not make it: ") + why
                        : T("同じ引き・同じ敵の動きでAIに打たせて、ターンごとに比べます", "The AI plays the fight with the same draws and enemy moves, and you can compare turn by turn"), Dim);
                    note.AutowrapMode = _en ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Arbitrary;
                    note.CustomMinimumSize = new Vector2(420, 48);      // 幅を決めておかないと、折り返しの計算で、とても高くなって下の表を押し出すことがある
                    all.AddChild(note);
                    if (job == null) head.AddChild(Btn(why != null ? T("もう一度", "Try again") : T("このランの表を作る", "Make the tables"), () => { if (why != null) { TableMaker.Start(new[] { f! }); Versus(); } else MakeAll(); }));
                    return;
                }
                using JsonDocument d = JsonDocument.Parse(s);
                List<JsonElement> A = L(P(d.RootElement, "rec")), B = L(P(d.RootElement, "own"));
                JsonElement end = P(d.RootElement, "end");
                string mine = S(P(Floor(), "hp"));
                double ours = N(P(Floor(), "hp")) ?? 0, theirs = N(P(end, "hp")) ?? 0;
                say.Text = end.ValueKind != JsonValueKind.Object ? T($"AIが1ターン目から打つと({B.Count}ターン目まで)", $"The AI from turn 1 (to turn {B.Count})")
                    : theirs > 0 ? T($"AIだと {B.Count}ターンで勝ち、HP {theirs}(自分は {mine})", $"AI: won in {B.Count} turns, HP {theirs} (you: {mine})")
                    : T($"AIだと {B.Count}ターン目で負け(自分は HP {mine})", $"AI: lost on turn {B.Count} (you: HP {mine})");
                if (end.ValueKind == JsonValueKind.Object) say.AddThemeColorOverride("font_color", new Color(theirs > ours ? Bad : theirs < ours ? Good : "#ffffff"));      // 自分の方が良ければ緑
                if (end.ValueKind != JsonValueKind.Object && TableMaker.Job(f!) == null && TableMaker.Can) head.AddChild(Btn(T("最後まで作る", "Finish it"), () => { TableMaker.Start(new[] { f! }); Versus(); }));
                head.AddChild(Btn(T("くわしく", "Details"), () => { pair2.Flip!(Math.Max(1, shown)); pair2.Box!.Position = new Vector2(Math.Max(0, full.X - 600), 120); }));
                // ここに出すのは、結果とHPの移り変わりだけ。ターンごとの中身は「くわしく」の窓で
                A = A.Select(x => x.Clone()).ToList();
                B = B.Select(x => x.Clone()).ToList();
                int t = Math.Max(1, shown);
                Control graph = new() { CustomMinimumSize = new Vector2(300, 110), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
                graph.Draw += () => Lines2(graph, Look(), A, B, "AI", t);
                all.AddChild(graph);
            }
            Godot.Timer look2 = new() { WaitTime = .5, Autostart = true };
            win.AddChild(look2);
            look2.Timeout += () =>
            {
                if (!twin.IsVisibleInTree() || Tape() is not { } f) return;
                if (made != State()) Board(shown);
            };
            void Start(Button b, int turn, bool shuffle)
            {
                if (Tape() is not { } f) return;
                if (ReplayLink.Practice(f, turn, shuffle, _aiPlay) is { } bad) { b.Text = T("始められませんでした", "Could not start"); b.TooltipText = bad; }
            }
            drill.Pressed += () => Start(drill, Math.Max(1, shown), false);
            mix.Pressed += () => Start(mix, 1, true);
            aiPlay.Toggled += on => { _aiPlay = on; Drill(); };

            void Slide(int k)
            {
                now = k;
                fight.QueueRedraw();
                Callable.From(() => { if (GodotObject.IsInstanceValid(slide) && k >= 0) slide.ScrollHorizontal = (int)Math.Max(0, X(k) - slide.Size.X * .35f); }).CallDeferred();
            }

            void Turn(int n, bool open)
            {
                if (!turnRow.TryGetValue(n, out TreeItem? h)) return;
                if (open) { h.Collapsed = false; if (h.GetParent() is { } up && up != table.GetRoot()) up.Collapsed = false; }
                Board(n);
                Slide(beats.FindIndex(b => b.T == n));
            }

            List<JsonElement> Points() => run == null ? new() : L(P(P(run.D, "easy"), "points"));

            // かんたんな画面: ひとことの結論、分岐点のカード(したこと・AIなら・なぜ)、良かった所、次に試すこと
            void Easy()
            {
                foreach (Node c in easy.GetChildren()) { easy.RemoveChild(c); c.QueueFree(); }
                JsonElement e = P(run!.D, "easy");
                Label Say(string x, string col, int size)
                {
                    Label l = Word(x, col);
                    l.AddThemeFontSizeOverride("font_size", size);
                    l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    return l;
                }
                VBoxContainer Panel(Container into, string edge)
                {
                    PanelContainer p = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                    StyleBoxFlat b = (StyleBoxFlat)Look().GetStylebox("panel", "PanelContainer").Duplicate();
                    b.BorderColor = new Color(edge);
                    b.BorderWidthTop = 3;
                    p.AddThemeStyleboxOverride("panel", b);
                    into.AddChild(p);
                    VBoxContainer v = new();
                    v.AddThemeConstantOverride("separation", 6);
                    p.AddChild(v);
                    return v;
                }
                Label title = Say(S(P(e, "head")), "#ffffff", 28);
                easy.AddChild(title);
                Label under = Say((File.Exists(Path.Combine(run.Dir, "engine.jsonl")) ? T("【AIが全ターンを打ち直して調べています。数分後に開き直すと、くわしい答えに変わります】\n", "[The AI is still replaying every turn. Reopen this in a few minutes for better answers.]\n") : "") + S(P(e, "sub")) + (Points().Count > 0 ? T("　分岐点は下の①〜(グラフの番号と同じ)。", "  Turning points are numbered below, as on the graph.") : ""), "#b9c2d3", 16);
                easy.AddChild(under);
                List<JsonElement> points = Points();
                HBoxContainer row = new();
                row.AddThemeConstantOverride("separation", 10);
                easy.AddChild(row);
                for (int i = 0; i < points.Count; i++)
                {
                    JsonElement p = points[i];
                    int n = P(p, "n").GetInt32(), t = P(p, "t").GetInt32();
                    double d = N(P(p, "d")) ?? 0;
                    VBoxContainer v = Panel(row, d < 0 ? "#d04848" : "#2f9e5f");
                    HBoxContainer top = new();
                    v.AddChild(top);
                    Label no = Word($"{"①②③④"[Math.Min(i, 3)]} {T($"{n}階", $"Floor {n}")}", "#ffffff");
                    no.AddThemeFontSizeOverride("font_size", 20);
                    no.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    top.AddChild(no);
                    Label big = Word(T($"{((N(P(p, "at")) ?? n) != n ? $"{S(P(p, "at"))}階で" : "")}勝率 {Sign(d)}", $"{((N(P(p, "at")) ?? n) != n ? $"F{S(P(p, "at"))}: " : "")}win rate {Sign(d)}"), d < 0 ? Bad : Good);
                    big.AddThemeFontSizeOverride("font_size", 20);
                    top.AddChild(big);
                    HBoxContainer what = new();
                    v.AddChild(what);
                    string kind = S(P(p, "kind")), card = S(P(p, "card"));
                    Texture2D? art = card != "" ? CardArt(IdOf(card), Ch()) : null;
                    if (art != null) what.AddChild(Pic(art, 62, 46, Effect(card, "card", IdOf(card))));
                    else if ((kind == "shop" ? Tex("res://images/ui/run_history/shop.png") : Place(run.F[n - 1])) is { } icon) what.AddChild(Pic(icon, 40, 40, Rm(S(P(p, "room")))));
                    what.AddChild(Say(S(P(p, "did")), "#ffffff", 17));
                    if (S(P(p, "ai")) != "") v.AddChild(Say(T("AIなら: ", "AI: ") + S(P(p, "ai")), "#8fb8ff", 16));
                    v.AddChild(Say(S(P(p, "why")), "#b9c2d3", 15));
                    v.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
                    v.AddChild(Btn(T("この場面を見る", "Show this moment"), () => Pick(n - 1, t)));
                }
                HBoxContainer foot = new();
                foot.AddThemeConstantOverride("separation", 10);
                easy.AddChild(foot);
                List<JsonElement> split = L(P(e, "split"));
                if (split.Count > 0)                                      // 戦闘の外で、AIがほぼ迷わず別の物を選んでいた所
                {
                    VBoxContainer v = Panel(easy, "#5b8def");
                    v.AddChild(Say(T($"AIならこう選んだ({S(P(e, "many"))}か所{((N(P(e, "many")) ?? 0) > split.Count ? $"のうち{split.Count}か所" : "")}。どちらが正しいかは、AIの見立て)", $"What the AI would have picked ({((N(P(e, "many")) ?? 0) > split.Count ? $"{split.Count} of " : "")}{S(P(e, "many"))}; this is only the AI's opinion)"), "#8fb8ff", 17));
                    GridContainer two = new() { Columns = 2 };
                    two.AddThemeConstantOverride("h_separation", 24);
                    v.AddChild(two);
                    foreach (JsonElement x in split)
                    {
                        int n = x[0].GetInt32();
                        HBoxContainer one = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TooltipText = T($"AIがこれを選ぶ割合 {Pct(N(x[4]))}。押すと、その階を見る", $"The AI picks this {Pct(N(x[4]))} of the time. Click to see that floor."), MouseFilter = Control.MouseFilterEnum.Stop, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
                        one.GuiInput += q => { if (q is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Pick(n - 1); };
                        two.AddChild(one);
                        one.AddChild(Word($"{Fl(n.ToString())} {S(x[1])}", Dim, _en ? 150 : 120));
                        one.AddChild(Word(S(x[2]), "#e6ebf5"));
                        one.AddChild(Word(T("→ AIは ", "→ AI: ") + S(x[3]), "#8fb8ff"));
                    }
                }
                List<JsonElement> tips = L(P(e, "tips")), cards = L(P(e, "cards")), good = L(P(e, "good"));
                if (tips.Count > 0)
                {
                    VBoxContainer v = Panel(foot, "#5b8def");
                    v.AddChild(Say(B(P(run.D, "win")) ? T("気をつけること", "Watch out for") : T("次に試すこと", "Try next run"), "#8fb8ff", 17));
                    foreach (JsonElement x in tips) v.AddChild(Say(T("・", "- ") + S(x), "#e6ebf5", 16));
                }
                if (cards.Count > 0 || good.Count > 0)
                {
                    VBoxContainer v = Panel(foot, "#c9a94e");
                    v.AddChild(Say(T("良かった所", "What went well"), Card, 17));
                    foreach (JsonElement x in good) v.AddChild(Say(T($"・{S(P(x, "n"))}階の「{S(P(x, "what"))}」(勝率 {Sign(N(P(x, "d")) ?? 0)})", $"- F{S(P(x, "n"))}: {S(P(x, "what"))} (win rate {Sign(N(P(x, "d")) ?? 0)})"), "#e6ebf5", 16));
                    double all = N(P(e, "turns")) ?? 0, bad = N(P(e, "bad")) ?? 0;
                    if (all > 0) v.AddChild(Say(T($"・戦闘 {all}ターンのうち {all - bad}ターンは、AIと大きな差のない手", $"- {all - bad} of {all} combat turns were close to the AI's play"), "#e6ebf5", 16));
                    if (cards.Count > 0)
                    {
                        HFlowContainer c = new();
                        v.AddChild(c);
                        c.AddChild(Word(T("支えた札", "Key cards"), Dim));
                        foreach (JsonElement x in cards)
                        {
                            if (CardArt(IdOf(S(x[0])), Ch()) is { } a) c.AddChild(Pic(a, 46, 34, Effect(T($"{S(x[0])}: 無いと勝率が{S(x[1])}下がる", $"{S(x[0])}: win rate -{S(x[1])} without it"), "card", IdOf(S(x[0])))));
                            c.AddChild(Word($"{S(x[0])}　", Card));
                        }
                    }
                }
                // デッキ(対戦履歴の画面のように、絵と名前を並べる。強化した札は緑、呪いは紫)
                JsonElement k = P(run.F.LastOrDefault(f => P(f, "kit").ValueKind == JsonValueKind.Object), "kit");
                if (k.ValueKind != JsonValueKind.Object) return;
                VBoxContainer d2 = Panel(easy, "#46536b");
                d2.AddChild(Say(T($"デッキ {S(P(k, "n"))}枚", $"Deck ({S(P(k, "n"))} cards)"), "#b9c2d3", 16));
                GridContainer grid = new() { Columns = 7 };
                grid.AddThemeConstantOverride("v_separation", 3);
                d2.AddChild(grid);
                foreach (JsonElement c in L(P(k, "deck")))
                {
                    string label = S(c[0]), id = S(c[1]), tip = Effect(label, "card", id, label.EndsWith('+'));
                    HBoxContainer cell = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Stop };
                    grid.AddChild(cell);
                    if (CardArt(id, Ch()) is { } a) cell.AddChild(Pic(a, 32, 24, tip));
                    Label l = Word(label + (N(c[2]) > 1 ? " ×" + S(c[2]) : ""), c.GetArrayLength() > 3 && S(c[3]) == "Curse" ? "#c792ea" : label.EndsWith('+') ? Up : "#e6ebf5");
                    l.AddThemeFontSizeOverride("font_size", 14);
                    cell.AddChild(l);
                }
            }

            void Show()
            {
                bool one = run != null && sel >= 0, has = run != null && P(run.D, "easy").ValueKind == JsonValueKind.Object;
                if (one) (details, seen) = (true, sel);
                simple.Visible = deep.Visible = has;
                easyBox.Visible = has && !one && !details;
                (simple.Modulate, deep.Modulate) = (new Color(1, 1, 1, easyBox.Visible ? 1 : .5f), new Color(1, 1, 1, easyBox.Visible ? .5f : 1));
                floors.Visible = !easyBox.Visible;
                if (easyBox.Visible) { Easy(); easyBox.ScrollVertical = 0; }
                text.Visible = !one && !easyBox.Visible;
                line.Visible = table.Visible = one;
                Relics(sel < 0 ? 999 : sel + 1);
                int look = sel >= 0 ? sel + 1 : Points().Count > 0 ? P(Points()[^1], "n").GetInt32() : run?.F.Count ?? 1;      // 見ている階の層を出す
                act = run == null ? 1 : L(P(run.D, "maps")).Where(m => N(P(m, "f0")) <= look && look <= N(P(m, "f1"))).Select(m => P(m, "act").GetInt32()).DefaultIfEmpty(1).First();
                Acts();
                if (one)
                {
                    JsonElement f = Floor();
                    double? w = N(P(f, "win")), before = sel > 0 ? N(P(run!.F[sel - 1], "win")) : null;
                    name.Text = $"[b]{T(S(P(f, "n")) + "階", "Floor " + S(P(f, "n")))}　{Rm(S(P(f, "room")))}　{Esc(S(P(f, "foe")))}[/b]　HP {S(P(f, "hp0"))}→{S(P(f, "hp"))}/{S(P(f, "max"))}　{T("評価", "Win rate")} {(before != null ? Pct(before) + "→" : "")}{Pct(w)}{(before != null && w != null ? "　" + Pt(w.Value - before.Value) : "")}";
                    Fill();
                }
                else text.Text = run == null ? T("まだ記録がありません。1ラン遊ぶと、ここに並びます。", "No runs yet. Finish a run and it will show up here.") + (PastJudge == null ? "" : T("\n\nこのMODを入れる前に遊んだランは、右上の「過去のラン」から採点できます。", "\n\nRuns you played before installing this mod can be rated from Past Runs at the top right.")) : Summary(run);
                Kit();
                bool war = one && beats.Count > 0;
                line2.Visible = false;
                slide.Visible = byHp.Visible = unfold.Visible = fold.Visible = war;
                fight.CustomMinimumSize = new Vector2(war ? X(beats.Count) + 12 : 0, 0);
                if (war) { Board(beats[0].T); Slide(0); } else boardBox.Visible = versus.Visible = false;
                if (one && table.GetRoot()?.GetFirstChild() is { } first) Callable.From(() => { if (GodotObject.IsInstanceValid(first)) table.ScrollToItem(first); }).CallDeferred();
                chart.QueueRedraw();
            }

            void Pick(int i, int turn = 0)
            {
                sel = i;
                if (floors.ItemCount > i + 1) { floors.Select(i + 1); floors.EnsureCurrentIsVisible(); }
                Show();
                if (turn > 0) { Turn(turn, true); Look2(turnRow.GetValueOrDefault(turn)); }
            }

            void Look2(TreeItem? x)
            {
                if (x == null) return;
                x.Select(0);
                table.GetTree().CreateTimer(.05).Timeout += () =>       // 開いた行の高さが決まってから送る
                {
                    if (!GodotObject.IsInstanceValid(table) || !GodotObject.IsInstanceValid(x)) return;
                    if (x.GetChildCount() == 0) { table.ScrollToItem(x, true); return; }
                    table.ScrollToItem(x.GetChild(x.GetChildCount() - 1));
                    table.ScrollToItem(x);
                };
            }

            void Load(int i)
            {
                run = i >= 0 && i < all.Count ? all[i] : null;
                (deckIds, details, seen) = (null, false, -1);
                drop.Disabled = run == null;
                floors.Clear();
                face.Texture = run != null ? Face(run.Ch) : null;
                face.Visible = face.Texture != null;
                head.Text = run == null ? T("ふり返り", "Run Review") : HeadOf(run);
                head.TooltipText = run == null ? "" : T("種 ", "Seed ") + S(P(run.D, "seed"));
                head.MouseFilter = Control.MouseFilterEnum.Stop;
                if (run != null)
                {
                    floors.AddItem(T("まとめ", "Summary"));
                    double? before = null;
                    foreach (JsonElement f in run.F)
                    {
                        double? w = N(P(f, "win"));
                        double d = before != null && w != null ? Math.Round((w.Value - before.Value) * 100) : 0;
                        int bad = L(P(f, "turns")).Count(Differs);
                        floors.AddItem($"{(_en ? $"F{S(P(f, "n"))}" : $"{S(P(f, "n")),2}階")}　{Pct(w)}　{(before != null ? Sign(d) : "　"),-3}　{(S(P(f, "foe")) != "" ? S(P(f, "foe")) : Rm(S(P(f, "room"))))}", Place(f));
                        int k = floors.ItemCount - 1;
                        floors.SetItemTooltip(k, $"{Rm(S(P(f, "room")))} {S(P(f, "foe"))}\nHP {S(P(f, "hp0"))}→{S(P(f, "hp"))}{(bad > 0 ? T($"\nAIと違う手 {bad}ターン", $"\nTurns that differ from the AI: {bad}") : "")}");
                        floors.SetItemCustomFgColor(k, d <= -5 ? new Color(Bad) : d >= 5 ? new Color(Good) : new Color("#cfd6e4"));
                        before = w ?? before;
                    }
                }
                sel = -1;
                if (floors.ItemCount > 0) floors.Select(0);
                Show();
            }

            void Refresh()
            {
                every = Runs();
                all = every.Where(r => only == null || r.Ch == only).ToList();
                foreach (Node c in filter.GetChildren()) c.QueueFree();
                List<string> chars = every.Select(r => r.Ch).Where(c => c != "").Distinct().OrderBy(c => c).ToList();
                if (chars.Count > 1)
                {
                    Button Tab(string? id, string label)
                    {
                        Button b = Btn(label, () => { only = id; Refresh(); });
                        b.CustomMinimumSize = new Vector2(48, 44);
                        b.Modulate = only == id ? Colors.White : new Color(1, 1, 1, .5f);
                        filter.AddChild(b);
                        return b;
                    }
                    Tab(null, T("全部", "All"));
                    foreach (string c in chars)
                    {
                        string label = S(P(every.First(r => r.Ch == c).D, "ch"));
                        Texture2D? t = Face(c);
                        Button b = Tab(c, t == null ? label : "");
                        (b.Icon, b.ExpandIcon, b.TooltipText) = (t, t != null, label);
                    }
                }
                Listing(null);
                Load(all.Count > 0 ? 0 : -1);
            }

            // ランの一覧を並べ直す。keep = 選んだままにするラン
            void Listing(Run? keep)
            {
                runs.Clear();
                foreach (Run r in all)
                {
                    string[] a = r.Title.Split('\n');
                    runs.AddItem(r.Name != "" ? r.Name : $"{a[0].Split(' ')[0]} {(Face(r.Ch) is null ? S(P(r.D, "ch")) + " " : "")}{a[1]}", Face(r.Ch));
                    runs.SetItemTooltip(runs.ItemCount - 1, $"{(r.Name != "" ? r.Name + "\n" : "")}{a[0]} {S(P(r.D, "ch"))} {a[1]}\n{T("右クリックで、名前を変える・消す", "Right-click to rename or remove")}");
                }
                if (all.Count > 0) runs.Select(Math.Max(0, keep == null ? 0 : all.IndexOf(keep)));
                if (keep != null) head.Text = HeadOf(keep);
            }

            string HeadOf(Run r) => (r.Name != "" ? r.Name + "　" : "") + r.Title.Replace("\n", $"　{S(P(r.D, "ch"))} ");

            // ランを消す。一覧から外すだけで、記録は out_live の「_消したラン」に残す(戻せる)
            void Drop()
            {
                if (run is not { } gone) return;
                ConfirmationDialog ask = new() { Title = T("ランを消す", "Remove run"), Theme = Look(), Exclusive = false, DialogText = gone.Title.Replace("\n", " ") + "\n" + T("このふり返りを一覧から消します。\n記録は「_消したラン」フォルダに残るので、あとで戻せます。\n(ゲームのセーブと対戦履歴には触りません)", "Remove this review from the list?\nThe files are kept in the \"_消したラン\" (removed) folder, so you can bring it back.\n(Your saves and run history are not touched.)"), OkButtonText = T("消す", "Remove"), CancelButtonText = T("やめる", "Cancel") };
                win.AddChild(ask);
                ask.Canceled += ask.QueueFree;
                ask.Confirmed += () =>
                {
                    ask.QueueFree();
                    try
                    {
                        string bin = Path.Combine(Dir, "_消したラン"), to = Path.Combine(bin, Path.GetFileName(gone.Dir));
                        Directory.CreateDirectory(bin);
                        if (Directory.Exists(to)) to += "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        Directory.Move(gone.Dir, to);
                        Refresh();
                    }
                    catch (Exception e) { text.Text = T("消せませんでした: ", "Could not remove it: ") + Esc(e.Message); easyBox.Visible = false; (text.Visible, line.Visible, kitBox.Visible, slide.Visible, table.Visible, twin.Visible) = (true, false, false, false, false, false); }
                };
                ask.PopupCentered();
            }
            drop.Pressed += Drop;
            // 右クリック: 名前を変える・消す。名前はランのフォルダの name.txt に書く
            void Rename()
            {
                if (run is not { } r) return;
                ConfirmationDialog ask = new() { Title = T("名前を変える", "Rename"), Theme = Look(), Exclusive = false, OkButtonText = T("決定", "OK"), CancelButtonText = T("やめる", "Cancel"), MinSize = new Vector2I(460, 0) };
                VBoxContainer v = new();
                ask.AddChild(v);
                v.AddChild(Word(T("空にすると、元の名前に戻ります。", "Leave it empty to go back to the default name."), Dim));
                LineEdit box2 = new() { Text = r.Name, PlaceholderText = r.Title.Replace("\n", " "), MaxLength = 24 };
                v.AddChild(box2);
                win.AddChild(ask);
                ask.RegisterTextEnter(box2);
                ask.Canceled += ask.QueueFree;
                ask.Confirmed += () =>
                {
                    string name1 = box2.Text.Trim();
                    ask.QueueFree();
                    try { File.WriteAllText(Path.Combine(r.Dir, "name.txt"), name1); r.Name = name1; Listing(r); }
                    catch (Exception e) { GD.PushWarning("coach viewer rename: " + e.Message); }
                };
                ask.PopupCentered();
                box2.GrabFocus();
            }
            PopupMenu menu2 = new() { Theme = Look() };
            menu2.AddItem(T("名前を変える", "Rename"), 0);
            menu2.AddItem(T("このランを消す", "Remove this run"), 1);
            menu2.IdPressed += id => { if (id == 0) Rename(); else Drop(); };
            win.AddChild(menu2);
            runs.ItemClicked += (i, at, b) =>
            {
                if (b != (long)MouseButton.Right) return;
                if (run != all[(int)i]) { runs.Select((int)i); Load((int)i); }
                hover.Visible = false;
                menu2.Popup(new Rect2I((Vector2I)mouse, Vector2I.Zero));
            };

            // 全体のグラフ
            (float L, float T, float W, float H) Area(Control c) => (46f, 16f, Math.Max(10f, c.Size.X - 76f), Math.Max(10f, c.Size.Y - 64f));
            Vector2 At(int i) { (float l, float t, float w, float h) = Area(chart); return new Vector2(l + (run!.F.Count < 2 ? 0 : i * w / (run.F.Count - 1)), t + h * (1 - (float)(N(P(run.F[i], "win")) ?? 0))); }
            chart.Draw += () =>
            {
                Font font = chart.GetThemeDefaultFont();
                chart.DrawRect(new Rect2(Vector2.Zero, chart.Size), new Color("#14161b"));
                if (run == null || run.F.Count == 0) return;
                (float l, float t, float w, float h) = Area(chart);
                foreach (float v in new[] { 0f, .25f, .5f, .75f, 1f })
                {
                    chart.DrawLine(new Vector2(l, t + h * (1 - v)), new Vector2(l + w, t + h * (1 - v)), new Color("#2a2e38"), 1);
                    chart.DrawString(font, new Vector2(4, t + h * (1 - v) + 5), v * 100 + "%", HorizontalAlignment.Left, -1, 13, new Color(Dim));
                }
                float gapX = run.F.Count < 2 ? 30 : w / (run.F.Count - 1), icon = Math.Clamp(gapX - 2, 14, 26);
                for (int i = 0; i < run.F.Count; i++)          // 階の印を下に並べる。層の変わり目に線
                {
                    float x = At(i).X;
                    if (i > 0 && S(P(run.F[i], "room")) == "はじまり") chart.DrawLine(new Vector2(x - gapX / 2, t), new Vector2(x - gapX / 2, chart.Size.Y), new Color("#4a5268"), 1);
                    if (i == sel) chart.DrawRect(new Rect2(x - icon / 2 - 2, chart.Size.Y - 45, icon + 4, icon + 4), new Color("#34508a"));
                    if (Place(run.F[i]) is { } pic) chart.DrawTextureRect(pic, new Rect2(x - icon / 2, chart.Size.Y - 43, icon, icon), false);
                }
                Vector2[] pts = Enumerable.Range(0, run.F.Count).Select(At).ToArray();
                if (pts.Length > 1) chart.DrawPolyline(pts, new Color("#5b9bef"), 2.5f, true);
                int step = Math.Max(1, (int)Math.Ceiling(run.F.Count / 20.0));
                for (int i = 0; i < pts.Length; i++)
                {
                    double d = i > 0 ? (N(P(run.F[i], "win")) ?? 0) - (N(P(run.F[i - 1], "win")) ?? 0) : 0;
                    if (i == sel) chart.DrawCircle(pts[i], 8, Colors.White);
                    chart.DrawCircle(pts[i], i == sel ? 6 : 4.5f, d <= -.05 ? new Color(Bad) : d >= .05 ? new Color(Good) : new Color("#5b9bef"));
                    if (i % step == 0) chart.DrawString(font, new Vector2(pts[i].X - 12, chart.Size.Y - 6), T($"{i + 1}階", $"F{i + 1}"), HorizontalAlignment.Left, -1, 13, new Color(Dim));
                    if (Math.Abs(d) >= .08) chart.DrawString(font, pts[i] + (d < 0 ? new Vector2(-14, pts[i].Y > t + h - 16 ? -10 : 20) : new Vector2(-14, -10)), Sign(Math.Round(d * 100)), HorizontalAlignment.Left, -1, 14, new Color(d < 0 ? Bad : Good));
                }
            };
            chart.Draw += () =>          // まとめを見ている時は、分岐点の番号をグラフにも付ける
            {
                if (run == null || sel >= 0) return;
                List<JsonElement> q = Points();
                for (int i = 0; i < q.Count; i++)
                {
                    int n = P(q[i], "n").GetInt32() - 1;
                    if (n < 0 || n >= run.F.Count) continue;
                    Vector2 at = At(n);
                    Color c = new((N(P(q[i], "d")) ?? 0) < 0 ? "#d04848" : "#2f9e5f");
                    double move = n > 0 ? (N(P(run.F[n], "win")) ?? 0) - (N(P(run.F[n - 1], "win")) ?? 0) : 0;     // 動きの数字が無い側に置く
                    Vector2 tag = new(at.X, (move <= -.08 && at.Y > 40) || at.Y > chart.Size.Y - 84 ? at.Y - 26 : at.Y + 26);
                    chart.DrawLine(at, tag, c, 2);
                    chart.DrawCircle(tag, 10, c);
                    chart.DrawString(chart.GetThemeDefaultFont(), tag + new Vector2(-10, 5), (i + 1).ToString(), HorizontalAlignment.Center, 20, 14, Colors.White);
                }
            };
            int Near(float x) => run == null || run.F.Count == 0 ? -1 : Enumerable.Range(0, run.F.Count).OrderBy(i => Math.Abs(At(i).X - x)).First();
            chart.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && Near(b.Position.X) is >= 0 and int i) Pick(i);
                else if (e is InputEventMouseMotion m && Near(m.Position.X) is >= 0 and int k) { JsonElement f = run!.F[k]; chart.TooltipText = $"{Fl(S(P(f, "n")))} {Rm(S(P(f, "room")))} {S(P(f, "foe"))}\n{T("評価", "Win rate")} {Pct(N(P(f, "win")))}　HP {S(P(f, "hp0"))}→{S(P(f, "hp"))}"; }
            };
            chart.Resized += chart.QueueRedraw;

            // 戦闘のグラフ: 1手1本。上に数字、下に札の絵。ターンの切れ目に少しすき間を空ける
            float X(int i) => 8 + i * Cell + (i < beats.Count ? beats.Take(i + 1) : beats).Select(b => b.T).Distinct().Count() * 12 - 12;
            fight.Draw += () =>
            {
                Font font = fight.GetThemeDefaultFont();
                fight.DrawRect(new Rect2(Vector2.Zero, fight.Size), new Color("#14161b"));
                if (beats.Count == 0) return;
                const float Top = 22, Pic = 34, Foot = 20;
                float h = Math.Max(10, fight.Size.Y - Top - Pic - Foot - 4), floor = Top + h;
                double max = Math.Max(1, N(P(Floor(), "max")) ?? 1);
                for (int i = 0; i < beats.Count; i++)
                {
                    Beat b = beats[i];
                    float x = X(i);
                    if (i == 0 || beats[i - 1].T != b.T)
                    {
                        int n = beats.Skip(i).TakeWhile(q => q.T == b.T).Count();
                        bool on = now >= 0 && now < beats.Count && beats[now].T == b.T;
                        fight.DrawRect(new Rect2(x - 4, 0, n * Cell + 8, fight.Size.Y), new Color(on ? "#222c40" : "#1a1e27"));
                        fight.DrawString(font, new Vector2(x, fight.Size.Y - 5), T($"ターン{b.T}", $"Turn {b.T}"), HorizontalAlignment.Left, -1, 13, new Color(on ? "#ffffff" : Dim));
                    }
                    double? v = byHp.ButtonPressed ? b.H / max : b.W;
                    string say = v is not { } y ? "–" : byHp.ButtonPressed ? b.H.ToString()! : y > 0 && y < .005 ? "<1" : Math.Round(y * 100).ToString();
                    double d = b.D ?? 0;
                    bool fin = B(P(b.R, "fin"));
                    if (d < 0 && !fin && b.Calm) d = 0;      // AIと同じ手・敵の番で下がった分は、赤くしない(ミスではない)
                    string col = fin ? "#8a93a6" : d <= -.03 ? Bad : d >= .03 ? Good : "#5b9bef";
                    float bar = Math.Max(2, h * (float)Math.Clamp(v ?? 0, 0, 1));
                    if (i == now) fight.DrawRect(new Rect2(x + 1, 1, Cell - 2, Top + h + Pic + 2), new Color("#ffffff"), false, 1.5f);
                    fight.DrawRect(new Rect2(x + 8, floor - bar, Cell - 16, bar), new Color(v == null ? "#3a4050" : col));
                    fight.DrawString(font, new Vector2(x, floor - bar - 5), say, HorizontalAlignment.Center, Cell, 16, new Color(fin ? "#e6ebf5" : d <= -.03 ? Bad : d >= .03 ? Good : "#e6ebf5"));
                    bool end = B(P(b.R, "end"));
                    if (Art(b.R, Ch()) is { } art)
                    {
                        Vector2 a = art.GetSize();
                        float k = Math.Min((Cell - 8) / Math.Max(1, a.X), (Pic - 4) / Math.Max(1, a.Y));
                        fight.DrawTextureRect(art, new Rect2(x + (Cell - a.X * k) / 2, floor + 3, a.X * k, a.Y * k), false);
                    }
                    else fight.DrawString(font, new Vector2(x + 2, floor + 21), end ? T("敵の番", "Enemy") : new string(S(P(b.R, "p")).Split(" → ")[0].Take(_en ? 8 : 4).ToArray()), HorizontalAlignment.Center, Cell - 4, 12, new Color(end || fin ? Dim : Card));
                    string mk = b.Calm ? "" : S(P(b.R, "mk"));
                    if (mk != "") fight.DrawCircle(new Vector2(x + Cell - 7, 8), 4, new Color(mk == "good" ? Good : Bad));
                }
            };
            int Hit(float x) { for (int i = 0; i < beats.Count; i++) if (x >= X(i) && x < X(i) + Cell) return i; return -1; }
            fight.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && Hit(b.Position.X) is >= 0 and int i)
                {
                    now = i;
                    turnRow[beats[i].T].Collapsed = false;
                    if (turnRow[beats[i].T].GetParent() is { } up && up != table.GetRoot()) up.Collapsed = false;
                    Board(beats[i].T);
                    Look2(beatRow[i]);
                    fight.QueueRedraw();
                }
                else if (e is InputEventMouseMotion m)
                {
                    int k = Hit(m.Position.X);
                    if (k < 0) { fight.TooltipText = ""; return; }
                    Beat x = beats[k];
                    fight.TooltipText = $"{T("ターン", "Turn ")}{x.T}　{(B(P(x.R, "end")) ? T("敵の番", "Enemy turn") : S(P(x.R, "p")))}\n{T("打った後の評価", "Win rate after it")} {Pct(x.W)}{(x.D is { } d && Math.Round(d * 100) != 0 ? $"({Sign(Math.Round(d * 100))})" : "")}\n{T("戦闘後HPの見込み", "Expected HP after the fight")} {(x.H?.ToString() ?? "–")}{(S(P(x.R, "ai")) + S(P(x.R, "alt")) != "" ? $"\n{T("AIなら ", "AI: ")}{(B(P(x.R, "late")) ? T("先に ", "first ") : "")}{(S(P(x.R, "ai")) != "" ? S(P(x.R, "ai")) : S(P(x.R, "alt")))}" : B(P(x.R, "same")) ? T("\nAIも同じ手", "\nSame as the AI") : "")}";
                }
            };
            fight.Resized += fight.QueueRedraw;
            byHp.Toggled += _ => fight.QueueRedraw();

            // 表: ターンの行は押すと開閉。手の行は押すと、グラフの同じ棒へ
            table.ItemMouseSelected += (_, b) =>
            {
                if (b != (long)MouseButton.Left || table.GetSelected() is not { } x || x.GetMetadata(0).VariantType != Variant.Type.Int) return;
                int v = x.GetMetadata(0).AsInt32();
                if (v <= -1000) x.Collapsed = !x.Collapsed;
                else if (v < 0) { x.Collapsed = !x.Collapsed; Turn(-v, false); }
                else { Board(beats[v].T); Slide(v); }
            };
            simple.Pressed += () => { details = false; sel = -1; if (floors.ItemCount > 0) floors.Select(0); Show(); };      // どの階を見ていても、ここから戻れる
            deep.Pressed += () => { details = true; Pick(sel >= 0 ? sel : seen); };
            things.Pressed += () => { if (beats.Count > 0) kitWar = !kitWar; else kitOpen = !kitOpen; Kit(); };
            unfold.Pressed += () => { foreach (TreeItem x in turnRow.Values) { x.Collapsed = false; if (x.GetParent() is { } up && up != table.GetRoot()) up.Collapsed = false; } };
            fold.Pressed += () => { foreach (TreeItem x in turnRow.Values) { x.Collapsed = true; if (x.GetParent() is { } up && up != table.GetRoot()) up.Collapsed = true; } };
            text.MetaClicked += m =>
            {
                string s = m.AsString();
                if (s.StartsWith('f')) { string[] q = s[1..].Split('t'); Pick(int.Parse(q[0]), q.Length > 1 ? int.Parse(q[1]) : 0); }
            };
            floors.ItemSelected += i => Pick((int)i - 1);
            runs.ItemSelected += i => Load((int)i);
            Refresh();
            // Popup は使わない。ゲームの中の座標(1920×1080)をパソコンの画面の大きさと比べて、はみ出すと縮めてしまう
            // (縦置きのモニターや、1920×1080 より小さい画面で、右や下が空く。Issue #2)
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
        }

        private static bool Differs(JsonElement turn) => L(P(turn, "moves")).Any(m => S(P(m, "mk")) == "no");

        // ---- 文章 ----
        // 文章の印: [[8.6|8階6ターン目]] は、その場面へ飛ぶ。**太字**
        private static string Marks(string s)
        {
            s = Regex.Replace(Esc(s).Replace("\r", ""), @"\[lb\]\[lb\](\d+)(?:\.(\d+))?\|(.+?)\]\]", m => $"[url=f{int.Parse(m.Groups[1].Value) - 1}{(m.Groups[2].Success ? "t" + m.Groups[2].Value : "")}][color=#8fb8ff]{m.Groups[3].Value}[/color][/url]");
            return Regex.Replace(s, @"\*\*(.+?)\*\*", "[b]$1[/b]").TrimEnd();
        }

        private static string Summary(Run run)
        {
            StringBuilder o = new();
            string note = Path.Combine(run.Dir, "coach.txt"), auto = S(P(run.D, "auto")), rule = $"\n\n[color={Dim}]{new string('─', 40)}[/color]\n\n";
            if (File.Exists(note)) o.Append(Marks(File.ReadAllText(note))).Append(rule);
            if (auto != "") o.Append($"[color={Dim}]{T("記録の数字だけで、自動で作った文章", "Written automatically from the recorded numbers only")}[/color]\n\n").Append(Marks(auto)).Append(rule);
            List<(double D, int F, int T, string What)> steps = new(), hits = new();
            for (int i = 0; i < run.F.Count; i++)
            {
                foreach (JsonElement s in L(P(run.F[i], "steps")))
                {
                    double d = (N(s[2]) ?? 0) - (N(s[1]) ?? 0);
                    if (Math.Abs(d) >= .03 && !S(s[0]).Contains("着いた") && !S(s[0]).StartsWith("Arrived here") && !S(s[0]).StartsWith("Reached and opened")) steps.Add((d, i, 0, Esc(S(s[0])) + (B(s[3]) ? $" [color={Dim}]({T("AIなら ", "AI: ")}{Esc(S(s[4]))})[/color]" : "")));
                }
                foreach (JsonElement t in L(P(run.F[i], "turns")))
                    foreach (JsonElement m in L(P(t, "moves")))
                        if (N(P(P(m, "ej"), "d")) is { } d && Math.Abs(d) >= 1) hits.Add((d, i, P(t, "t").GetInt32(), T($"「{Esc(S(P(m, "pick")))}」 [color={Dim}]AIなら「{Esc(S(L(P(m, "ai"))[0][0]))}」[/color]", $"{Esc(S(P(m, "pick")))} [color={Dim}]AI: {Esc(S(L(P(m, "ai"))[0][0]))}[/color]")));
            }
            void List(string title, IEnumerable<(double D, int F, int T, string What)> x, bool hp)
            {
                List<(double D, int F, int T, string What)> a = x.Take(5).ToList();
                if (a.Count == 0) return;
                o.Append($"[b]{title}[/b]\n");
                foreach ((double d, int f, int t, string what) in a)
                    o.Append($"　{(hp ? Col(d, "HP " + Sign(Math.Round(d))) : Pt(d))}　[url=f{f}{(t > 0 ? "t" + t : "")}][color=#8fb8ff]{Fl((f + 1).ToString())}{(t > 0 ? T($" {t}ターン目", $" turn {t}") : "")}[/color][/url]　{what}\n");
                o.Append('\n');
            }
            List(T("勝率を上げた選択", "Choices that raised the win rate"), steps.Where(x => x.D > 0).OrderByDescending(x => x.D), false);
            List(T("勝率を下げた選択", "Choices that lowered the win rate"), steps.Where(x => x.D < 0).OrderBy(x => x.D), false);
            List(T("AIの手より良かった打ち方(戦闘後HPの平均の差)", "Plays better than the AI's (average HP after the fight)"), hits.Where(x => x.D > 0).OrderByDescending(x => x.D), true);
            List(T("HPを損した打ち方(戦闘後HPの平均の差)", "Plays that cost HP (average HP after the fight)"), hits.Where(x => x.D < 0).OrderBy(x => x.D), true);
            int k = run.F.FindLastIndex(f => L(P(f, "one")).Count > 0);
            if (k >= 0)
            {
                List<JsonElement> one = L(P(run.F[k], "one"));
                string Of(IEnumerable<JsonElement> x, double sign) => !x.Any() ? T("なし", "none") : string.Join("　", x.Take(5).Select(c => $"[color={Card}]{Esc(S(c[0]))}[/color] {Pt(sign * Math.Abs(N(c[1]) ?? 0))}"));
                o.Append($"[b]{T($"デッキの中で効いている札({k + 1}階の後。その1枚が無かったら勝率がどれだけ変わるか)", $"Key cards in the deck (after F{k + 1}; how the win rate changes without that one card)")}[/b]\n　{T("支えている", "Helping")}: {Of(one.Where(c => N(c[1]) <= -.03), 1)}\n　{T("足を引っぱっている", "Hurting")}: {Of(one.Where(c => N(c[1]) >= .03).Reverse(), -1)}\n\n");
            }
            o.Append($"[color={Dim}]{T("勝率は「ここから先をAIが打ったら、最後までクリアできる見込み」。使っているAI: jkomiyama/sts2_coaching(MIT)。いつも正しいわけではありません。", "The win rate is the chance that the AI would win the run if it played on from there. AI: jkomiyama/sts2_coaching (MIT). It is not always right.")}[/color]");
            return o.ToString();
        }

        private static readonly Dictionary<string, (string Ja, string En)> Moves = new() { ["Defend"] = ("防御", "Block"), ["Buff"] = ("強化", "Buff"), ["Debuff"] = ("弱体", "Debuff"), ["DebuffStrong"] = ("強い弱体", "Strong debuff"), ["StatusCard"] = ("状態異常の札", "Status cards"), ["Summon"] = ("仲間を呼ぶ", "Summon"), ["Stun"] = ("動けない", "Stunned"), ["Sleep"] = ("眠り", "Asleep"), ["Escape"] = ("逃走", "Escape"), ["Heal"] = ("回復", "Heal") };

        private static string Next(JsonElement a) => string.Join(T("＋", " + "), L(a).Select(x => S(P(x, "type")) == "Attack" ? $"{T("攻撃", "Attack")} {S(P(x, "damage"))}{(N(P(x, "hits")) > 1 ? "×" + S(P(x, "hits")) : "")}" : Moves.TryGetValue(S(P(x, "type")), out var mv) ? T(mv.Ja, mv.En) : "?"));

    }
}
