using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using SpireAdvisor.Decisions;
using SpireAdvisor.Game;
using SpireHost.Driver;
using Sts2Coach;

namespace CoachTest
{
    /// <summary>
    /// 2027-01-02 AIの観戦(ユーザーと、X の要望)。リプレイMODの練習の窓の中だけで動き、AIの一番の手を、代わりに打つ。
    /// 画面の小さな帯で、止める・1手ずつ・何ターン目まで・速さを変えられる。止めれば、そこから自分で打てる。
    /// 練習の窓は、別に立ち上げたゲームで、セーブも一時の物。ふつうに遊ぶ窓では、このMODは今まで通り操作をしない。
    /// </summary>
    internal static class AutoPlay
    {
        internal const string Env = "SPIRE_PRACTICE_AI";      // "1" = 始まったらすぐAIが打つ。再挑戦で開く次の窓にも引きつがれる
        internal static bool On, Once;                         // AIが打っている / 1手だけ
        internal static int Until, Speed;                      // このターンの始まりに着いたら止まる(0 = 最後まで) / 速さ(0 = 等倍、1 = 2倍、2 = 超高速)
        internal static bool Warn;                             // Say が、小さくしている時も出すべき知らせか
        internal static string Say = "";
        private static string Memo => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Sts2CoachReview", "watch.json");
        /// <summary>速さを選ぶ。次に練習の窓を開いた時も、同じ速さから始める</summary>
        internal static void Pick(int speed)
        {
            Speed = speed;
            Pace();
            try { File.WriteAllText(Memo, $"{{\"speed\":{speed}}}"); } catch { }
        }
        private static FastModeType? _plain;                   // 変える前の、ゲームの高速モードの設定

        private static bool En => Texts.GameLanguage != "jpn";
        private static string T(string ja, string en) => En ? en : ja;

        /// <summary>手の名前を、ゲームの言葉で書く。コーチの窓の言葉(設定で決めた物)がゲームと違う時だけ、この一行の間だけ切りかえる</summary>
        private static string Words(Decision d, int row)
        {
            string old = Texts.Language;
            if (old == Texts.GameLanguage) return Labels.Of(d, row);
            try { Texts.Use("auto"); return Labels.Of(d, row); } finally { Texts.Use(old); }
        }

        internal static int Turn => CombatManager.Instance.IsInProgress ? RunManager.Instance.DebugOnlyGetState()?.Players[0].PlayerCombatState?.TurnNumber ?? 0 : 0;

        internal static void Set(bool on, string say = "", bool warn = false)
        {
            (On, Say, Warn) = (on, say, warn);
            if (!on) Once = false;
            _then = null;
            if (on) try { ModBegan?.Invoke(null, null); } catch { }
            System.Environment.SetEnvironmentVariable(Env, on && !Once ? "1" : "0");
            Pace();
        }

        /// <summary>今の速さを、ゲームに伝える。止めている時は、いつもの速さに戻す(練習の窓の設定は一時の物なので、本物の設定は変わらない)</summary>
        internal static void Pace()
        {
            bool run = On || Rolling, top = run && Speed == 2;
            Engine.TimeScale = run && Speed == 1 ? 2 : 1;
            _plain ??= SaveManager.Instance.PrefsSave.FastMode;
            SaveManager.Instance.PrefsSave.FastMode = top ? FastModeType.Instant : _plain.Value;
        }

        // 手を見せてから、打つまでの秒数
        private static double Gap => Speed == 2 ? .03 : Speed == 1 ? .42 : .85;

        // ---- リプレイMOD(SpireReplay)の、練習の窓の仕組み。名前で探して呼ぶ ----
        private static readonly Type? Mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SpireReplay")?.GetType("SpirePractice.Practice");
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly PropertyInfo? ModReady = Mod?.GetProperty("Ready", Any);
        private static readonly FieldInfo? ModLive = Mod?.GetField("live", Any);
        private static readonly MethodInfo? ModLast = Mod?.GetMethod("Last", Any), ModSeek = Mod?.GetMethod("Seek", Any), ModRoll = Mod?.GetMethod("Roll", Any), ModHalt = Mod?.GetMethod("Halt", Any);
        private static readonly PropertyInfo? ModMore = Mod?.GetProperty("More", Any), ModRolling = Mod?.GetProperty("Rolling", Any);

        /// <summary>練習を始められる形になっているか(ほかのターンへ移っている間は、まだ)</summary>
        internal static bool Ready => (ModReady != null ? ModReady.GetValue(null) : ModLive?.GetValue(null)) is true;

        /// <summary>ターンを行き来できるか(リプレイMODが 1.1.0 より古いと、できない)</summary>
        internal static bool CanFollow => ModRoll != null;
        internal static bool CanSeek => ModLast != null && ModSeek != null;

        /// <summary>記録がある、一番後ろのターン</summary>
        internal static int Last { get { try { return Ready && ModLast?.Invoke(null, null) is int n ? n : 0; } catch { return 0; } } }

        /// <summary>この先に、記録の手が残っているか / 記録の通りに進めている間か</summary>
        internal static bool More { get { try { return ModMore?.GetValue(null) is true; } catch { return false; } } }
        internal static bool Rolling => ModRolling?.GetValue(null) is true;

        /// <summary>AIも、記録の通りに進めるのも、止める</summary>
        private static int _goal;                              // 記録の通りに進める時の、行き先のターン(0 = 途中で止めた)
        internal static void Stop() { _goal = 0; if (Rolling) ModHalt?.Invoke(null, null); Set(false); }

        // 元の記録と、この窓で打った手を比べる所。リプレイMODが 1.2.0 より古いと null
        private static readonly MethodInfo? ModCompare = Mod?.GetMethod("Compare", Any), ModLines = Mod?.GetMethod("Lines", Any), ModSeekLine = Mod?.GetMethod("SeekLine", Any), ModBegan = Mod?.GetMethod("AiBegan", Any), ModMoved = Mod?.GetMethod("AiMoved", Any), ModOpen = Mod?.GetMethod("Open", Any);
        internal static bool CanCompare => ModCompare != null;
        internal static string? Compare() { try { return ModCompare?.Invoke(null, null) as string; } catch { return null; } }
        /// <summary>今の「この窓で打った手」に、AIの手が入っているか(見出しを「AI」にするか「練習」にするか)</summary>
        internal static bool Hand;
        /// <summary>記録のターンの数、この窓で打った手のターンの数、今は記録の方か</summary>
        internal static (int Rec, int Own, bool OnRec) Lines { get { try { return ModLines?.Invoke(null, null) is int[] x ? (x[0], x[1], x[2] == 1) : default; } catch { return default; } } }
        /// <summary>記録か、この窓で打った手かを選んで、そのターンの頭へ移る</summary>
        internal static void SeekLine(int turn, bool original)
        {
            Set(false);
            try { Say = ModSeekLine?.Invoke(null, new object[] { turn, original }) as string ?? ""; } catch (Exception e) { Say = (e.InnerException ?? e).Message; }
        }

        /// <summary>そのターンの頭へ移る。AIは止める</summary>
        internal static void Seek(int turn)
        {
            Set(false);
            try { Say = ModSeek?.Invoke(null, new object[] { turn }) as string ?? ""; } catch (Exception e) { Say = (e.InnerException ?? e).Message; }
        }

        internal static void Back() => Seek(Turn == 0 ? Math.Max(1, Last) : Math.Max(1, Turn - 1));

        private static Action? _then;                          // 戦闘の最初へ戻り終わったら、すること

        /// <summary>AIに打たせる。until = このターンの始まりまで(0 = 最後まで)。もう過ぎたターンなら、戦闘の最初に戻ってから</summary>
        internal static void Watch(bool once, int until)
        {
            if (once) until = 0;                                // 「1手」の時は、選んである行き先を見ない(着いた後だと、すぐ止まってしまう)
            if (until > 0 && until <= Turn) { Again(() => Watch(once, until)); return; }
            (Once, Until) = (once, until);
            Set(true);
        }

        private static void Again(Action then)
        {
            if (Lines.Rec > 0) SeekLine(1, true); else Seek(1);
            if (Say == "") _then = then;
        }

        /// <summary>次のターンの頭へ移る。その先をまだ打っていなければ、AIがこのターンを打って、次のターンの頭で止まる</summary>
        internal static void Next() { if (Turn == 0 || On || Rolling) return; if (Turn < Last) Seek(Turn + 1); else Watch(false, Turn + 1); }

        /// <summary>記録の通りに、選んだ速さで進める。until = このターンの始まりまで(0 = 最後まで)。もう過ぎたターンなら、戦闘の最初に戻ってから</summary>
        internal static void Follow(bool once, int until)
        {
            if (Turn == 0 || On || !More) return;
            if (once) until = 0;
            if (until > 0 && until <= Turn) { Again(() => Follow(once, until)); return; }
            Set(false);
            int goal = until > 0 ? until : int.MaxValue;
            _goal = once ? 0 : goal;
            try { Say = ModRoll?.Invoke(null, new object[] { goal, (Func<double>)(() => Gap), once }) as string ?? T("記録の通りに進めています", "Following the recorded moves"); } catch (Exception e) { Say = (e.InnerException ?? e).Message; }
            Pace();
        }

        /// <summary>1ターン目からAIだけで打った時の表の置き場所(記録のファイルの名前ごと)。ふり返りの「くわしく」で出す</summary>
        internal static string Table(string file) => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Sts2CoachReview", "compare", Path.GetFileNameWithoutExtension(file) + ".json");

        /// <summary>最後まで打った表ができているか(作り方の古い表は、無いのと同じ)</summary>
        internal static bool Complete(string file) { try { string f = Table(file); if (!File.Exists(f)) return false; string x = File.ReadAllText(f); return x.Contains("\"end\":") && x.Contains("\"v\":2"); } catch { return false; } }

        private static string _file = "";                      // 今、練習の窓で開いている記録の名前
        private static int _rows;                              // 書いた時の、AIの側のターンの数
        // AIだけで1ターン目から打っている時だけ、表を書く。最後まで打った物を、途中までの物で上書きしない
        private static bool Store(bool end, Action<string> note)
        {
            try
            {
                string file = _file;
                if (file == "" || Compare() is not { } s || System.Text.Json.Nodes.JsonNode.Parse(s) is not System.Text.Json.Nodes.JsonObject o) return false;
                int rows = (o["own"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0;
                if (o["ai"]?.GetValue<bool>() != true || (o["rec"] as System.Text.Json.Nodes.JsonArray)?.Count is null or 0 || rows == 0 || (!end && rows < 2)) return false;
                if (!end && rows == _rows) return false;
                string to = Table(file);
                if (!end && Complete(file)) return false;
                if (end) { int hp = RunManager.Instance.DebugOnlyGetState()?.Players[0].Creature.CurrentHp ?? 0; o["end"] = new System.Text.Json.Nodes.JsonObject { ["hp"] = hp, ["win"] = hp > 0 }; }
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.WriteAllText(to + ".tmp", o.ToJsonString());
                File.Move(to + ".tmp", to, true);
                _rows = rows;
                return true;
            }
            catch (Exception e) { note("比べる表: " + (e.InnerException ?? e).Message); return false; }
        }

        public static async Task Main(Action<string> note)
        {
            try
            {
                for (int i = 0; NGame.Instance == null && i < 3600; i++) await Assist.Frames(1);
                await NGame.Instance!.GameStartupComplete;
                for (int i = 0; Entry.Loop == null && i < 3600; i++) await Assist.Frames(1);
                if (Entry.Loop == null) { note("観戦: Sts2Coach が動いていません"); return; }
                bool table = System.Environment.GetEnvironmentVariable(Env) == "table", want = table || System.Environment.GetEnvironmentVariable(Env) == "1", bar = false, rolled = false;      // table = ふり返りの「AIだと、どうなる?」。最後まで打ったら、表を残して閉じる
                // hush = 画面を出さずに裏で動いている(TableMaker が立ち上げた)。作る物は want.txt で受け取り、続けて作れる。元のゲームが閉じたら、いっしょに終わる
                string hush = System.Environment.GetEnvironmentVariable(TableMaker.Queue) ?? "";
                int.TryParse(System.Environment.GetEnvironmentVariable(TableMaker.Parent), out int parent);
                bool done = false, again = false;
                ulong kept = 0, ask = 0, begun = Time.GetTicksMsec();
                _file = System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SESSION") ?? "";
                if (table) Speed = 2; else try { Speed = Math.Clamp(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Memo))?["speed"]?.GetValue<int>() ?? 0, 0, 2); } catch { }
                if (hush != "") Engine.MaxFps = 60;
                long serial = -1, shown = -1;
                ulong since = 0, moved = Time.GetTicksMsec();
                int tries = 0, plays = 0;
                // 記録を流している間は、ゲームの画面へのクリックやキーを受け取らない(カードをつかむと、宙に浮いたままになるため)。この帯は、もっと手前にあるので押せる
                CanvasLayer front = new() { Layer = 110 };
                Control wall = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
                front.AddChild(wall);
                wall.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                NGame.Instance.GetTree().Root.AddChild(front);
                try { MegaCrit.Sts2.Core.Nodes.CommonUi.NHotkeyManager.Instance?.AddBlockingScreen(wall); } catch { }
                while (true)
                {
                    await Assist.Frames(1);
                    ulong now = Time.GetTicksMsec();           // ゲームの速さを変えても、ふつうの時計で数える
                    if (rolled && !Rolling)                            // 記録を流し終わった。速さを戻す
                    {
                        bool there = _goal == 0 || Turn >= _goal || !CombatManager.Instance.IsInProgress;
                        (Say, Warn) = there ? ("", false) : More ? (T("記録の通りに進められませんでした。ここから自分で打てます", "Could not follow the recording any further. Your turn"), true) : (T("記録はここまでです。ここから自分で打てます", "The recording ends here. Your turn"), true);
                        Pace();
                    }
                    wall.Visible = rolled = Rolling;
                    if (hush != "" && now - ask > 500)
                    {
                        ask = now;
                        string w = "";
                        try { w = File.ReadAllText(hush).Trim(); } catch { }
                        bool alone = false;
                        try { using System.Diagnostics.Process up = System.Diagnostics.Process.GetProcessById(parent); alone = up.HasExited; } catch { alone = true; }
                        if (w == "quit" || alone || (done && now - begun > 90000)) { NGame.Instance!.GetTree().Quit(); return; }
                        if (!done && ((!On && Warn && plays > 0) || now - begun > 180000)) { TableMaker.Fail(_file, Say != "" && Warn ? Say : T("時間がかかりすぎたので、やめました", "It took too long")); Set(false); (done, begun) = (true, now); }
                        if (done && w != "" && w != _file && !Complete(w) && !File.Exists(Table(w) + ".fail"))
                        {
                            (_file, _rows, plays, begun) = (w, 0, 0, now);
                            string? bad;
                            try { bad = ModOpen?.Invoke(null, new object[] { w }) as string; } catch (Exception e) { bad = (e.InnerException ?? e).Message; }
                            if (bad != null) TableMaker.Fail(w, bad); else (done, again) = (false, true);
                        }
                    }
                    if (again && Ready && CombatManager.Instance.IsInProgress && Turn > 0) { again = false; Set(true); }
                    if (_then is { } go && Ready && CombatManager.Instance.IsInProgress && Turn > 0) { _then = null; go(); }
                    if (On) ModMoved?.Invoke(null, null);              // ここまではAIの手、という印
                    if (On && hush == "" && now - kept > 1000) { kept = now; Store(false, note); }
                    if (!Ready || !CombatManager.Instance.IsInProgress)
                    {
                        if (On && plays > 0 && Ready) { bool all = Store(true, note); Set(false, T("戦闘が終わりました", "The fight is over")); note($"観戦: {plays}手で戦闘が終わりました"); plays = 0; if (hush != "") { note($"見比べ表: {_file[..Math.Min(15, _file.Length)]} {(now - begun) / 1000}秒 {(all ? "できました" : "書けませんでした")}"); if (!all) TableMaker.Fail(_file, T("表を書けませんでした", "The table could not be written")); (done, begun) = (true, now); } else if (table && all) { await Assist.Frames(60); NGame.Instance!.GetTree().Quit(); return; } }
                        moved = now;
                        continue;
                    }
                    if (!bar)
                    {
                        bar = true;
                        Viewer.AutoBar(() => Entry.Loop is { } l && GodotObject.IsInstanceValid(l._hud._panel) && l._hud.Visible ? l._hud._panel.GetGlobalRect() : null);      // Sts2Coach の窓の下に置く
                        if (want) Set(true);
                    }
                    CoachLoop c = Entry.Loop!;
                    if (!On) { (serial, shown, moved, tries) = (-1, -1, now, 0); continue; }
                    if (!c._client.Connected)
                    {
                        (Say, Warn) = (T("AIにつながるのを待っています", "Waiting for the AI"), true);
                        moved = now;
                        continue;
                    }
                    if (Until > 0 && Turn >= Until) { int goal = Until; Until = 0; Set(false, T($"{goal}ターン目の始まりまで打ちました。ここから自分で打てます", $"Reached the start of turn {goal}. Your turn")); continue; }
                    if (Driver.Scan is not { State: ScanState.Ask or ScanState.Auto }) { moved = now; continue; }      // 敵の番や、演出の途中
                    if (now - moved > 15000)                   // 自分の番なのに進まない時は、もう1回試して、だめなら人に任せる
                    {
                        if (++tries > 2) { Set(false, T("AIが打てない場面です。ここは自分で打ってください", "The AI cannot make this move. Please play it yourself"), true);  note($"観戦: 打てない場面 {c._kind} {c._state}"); continue; }
                        (serial, moved) = (-1, now);
                    }
                    if (c._state is not (ScanState.Ask or ScanState.Auto) || c._hash == 0 || c._serial == serial || c._peek || InputLog.Events.Count > 0) continue;
                    if (c._state == ScanState.Ask && (c._shown != c._serial || c._moves is not { Count: > 0 })) continue;
                    if (Driver.Scan is not { } r || r.State != c._state || r.Decision.Kind is not (DecisionKind.Combat or DecisionKind.CardSelect)) continue;
                    Decision d = r.Decision;
                    int row = c._state == ScanState.Auto ? r.AutoIndex : c._moves![0].First;
                    if (row < 0 || row >= d.Actions.Count || (c._state == ScanState.Ask && Labels.Of(d, row) != c._labels[row])) continue;
                    if (shown != c._serial)                    // 先に手を見せて、少し待ってから打つ
                    {
                        (shown, since) = (c._serial, now);
                        Say = Words(d, row) + (c._state == ScanState.Ask ? (En ? "  " : "　") + $"{Math.Round(c._moves![0].Prob * 100)}%" : "");
                    }
                    if (now - since < Gap * 1000) continue;
                    (serial, moved) = (c._serial, now);
                    bool ok;
                    try { ok = await Hands.Play(d, row); } catch (Exception e) { ok = false; note($"観戦: {Labels.Of(d, row)} {e.Message}"); }
                    if (ok) { Hand = true; plays++; tries = 0; await Assist.Frames(1); ModMoved?.Invoke(null, null); if (Once) Set(false, Say); }
                    else { note($"観戦: 打てませんでした {Labels.Of(d, row)}"); await Assist.Frames(20); if (++tries > 4) Set(false, T("AIが打てない場面です。ここは自分で打ってください", "The AI cannot make this move. Please play it yourself"), true);  else serial = -1; }
                }
            }
            catch (Exception e) { Engine.TimeScale = 1; note("観戦が止まりました: " + e); }
        }
    }

    internal static partial class Viewer
    {
        /// <summary>練習の窓に出す、AIの観戦の小さな窓。Sts2Coach の窓(above)の下に、右端をそろえて置く。「AIの観戦」の字をつかむと動かせる</summary>
        internal static void AutoBar(Func<Rect2?> above)
        {
            _en = Lang() != "jpn";
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            CanvasLayer layer = new() { Layer = 111 };
            tree.Root.AddChild(layer);
            Theme look = (Theme)Look().Duplicate();                          // ここは吹き出しの仕組み(Bubble)を使わないので、元からある物を見えるように戻す
            look.SetStylebox("panel", "TooltipPanel", look.GetStylebox("panel", "PopupMenu"));
            look.SetColor("font_color", "TooltipLabel", new Color("#e6ebf5"));
            look.DefaultFontSize = 14;
            foreach (string t in new[] { "Button", "OptionButton", "MenuButton" })
                foreach (string q in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
                    if (Look().GetStylebox(q == "disabled" ? "normal" : q, t).Duplicate() is StyleBoxFlat f) { (f.ContentMarginLeft, f.ContentMarginRight, f.ContentMarginTop, f.ContentMarginBottom) = (9, 9, 4, 4); look.SetStylebox(q, t, f); }
            PanelContainer box = new() { Theme = look, ProcessMode = Node.ProcessModeEnum.Always, CustomMinimumSize = new Vector2(440, 0) };
            layer.AddChild(box);
            VBoxContainer rows = new();
            box.AddChild(rows);
            HBoxContainer Row() { HBoxContainer h = new(); h.AddThemeConstantOverride("separation", 6); rows.AddChild(h); return h; }
            Label Word1(Control at, string text, bool bright = false) { Label l = new() { Text = text, VerticalAlignment = VerticalAlignment.Center }; l.AddThemeColorOverride("font_color", new Color(bright ? "#dfe5f0" : Dim)); at.AddChild(l); return l; }
            bool hold = false, slid = false, mine = false;         // mine = 自分で動かした(その後は、coach の窓に付いていかない)
            Vector2 grab = Vector2.Zero;
            void Drag(Godot.InputEvent e)                                   // 窓のどこをつかんでも動かせる。ボタンの上でも、少し動かせば移動になる
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) { hold = b.Pressed; if (hold) (slid, grab) = (false, box.GetGlobalMousePosition() - box.Position); }
                else if (e is InputEventMouseMotion && hold)
                {
                    Vector2 to = box.GetGlobalMousePosition() - grab;
                    if (!slid && (to - box.Position).Length() < 8) return;
                    (slid, mine) = (true, true);
                    Put(to);
                }
            }
            Button Key(Control at, string text, string tip, Action click)
            {
                Button b = Btn(text, () => { if (!slid) click(); });
                b.GuiInput += Drag;
                (b.TooltipText, b.FocusMode) = (tip, Control.FocusModeEnum.None);      // スペースなどのキーを、ゲームから取らない
                at.AddChild(b);
                return b;
            }
            // 進め方(1手 / ○ターン目まで)を選んでおいて、▶ で進める段。AIに打たせる段と、記録の通りに進める段の2つ。小さくしている時も、この2段は出す
            bool small = true;
            string was = "";
            Action<bool, bool, string> Play(string name, string tipOne, string tipUntil, string tipPlay, Action<bool, int> go)
            {
                HBoxContainer row = Row();
                Label head = Word1(row, name, true);
                head.CustomMinimumSize = new Vector2(_en ? 92 : 74, 0);
                head.MouseFilter = Control.MouseFilterEnum.Pass;
                bool step = false;
                Button one = Key(row, T("1手", "1 move"), "", () => { step = true; was = ""; });
                OptionButton until = new() { ActionMode = BaseButton.ActionModeEnum.Release, FocusMode = Control.FocusModeEnum.None, AllowReselect = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                until.AddItem(T("最後まで", "To the end"), 0);
                until.AddItem(T("次のターンまで", "To the next turn"), 1000);
                for (int i = 2; i <= 15; i++) until.AddItem(T($"{i}ターン目の始まりまで", $"To the start of turn {i}"), i);
                until.GuiInput += Drag;
                until.Pressed += () => { if (slid) until.GetPopup().Hide(); else { step = false; was = ""; } };
                until.ItemSelected += _ => { step = false; was = ""; };
                row.AddChild(until);
                Button play = Key(row, "", "", () =>
                {
                    if (AutoPlay.On || AutoPlay.Rolling) { AutoPlay.Stop(); return; }
                    int to = until.GetSelectedId();
                    go(step, to == 1000 ? AutoPlay.Turn + 1 : to);
                });
                play.CustomMinimumSize = new Vector2(64, 0);
                return (run, can, why) =>                            // run = この段が進んでいる / can = 今、押せる / why = 押せない時の、そのわけ
                {
                    play.Text = run ? "■" : "▶";
                    play.TooltipText = run ? T("止めて、ここから自分で打つ", "Stop and play on yourself") : why != "" ? why : tipPlay;
                    play.Modulate = run ? new Color(Bad) : new Color(Good);
                    play.Disabled = !run && !can;
                    one.Disabled = until.Disabled = run || !can;
                    (one.TooltipText, until.TooltipText) = why != "" ? (why, why) : (tipOne, tipUntil);
                    one.AddThemeStyleboxOverride("normal", look.GetStylebox(step ? "pressed" : "normal", "Button"));      // 選んでいる方を、沈んだ形にする
                    until.AddThemeStyleboxOverride("normal", look.GetStylebox(step ? "normal" : "pressed", "OptionButton"));
                    (one.Modulate, until.Modulate) = (new Color(1, 1, 1, step ? 1 : .55f), new Color(1, 1, 1, step ? .55f : 1));
                };
            }
            Action<bool, bool, string> watch = Play(T("AIの観戦", "Watch the AI"), T("▶ を押すたびに、AIが1手だけ打ちます", "Each ▶ plays one move by the AI"), T("▶ を押すと、選んだ所までAIが打ちます。もう過ぎたターンを選んだ時は、戦闘の最初に戻ってから打ちます", "▶ lets the AI play up to the chosen point. If that turn has already passed, it starts over from turn 1"), T("AIが打つ", "Let the AI play"),
                AutoPlay.Watch);
            Action<bool, bool, string>? tape = !AutoPlay.CanFollow ? null : Play(T("記録の観戦", "Watch replay"), T("▶ を押すたびに、記録の手を1つ進めます", "Each ▶ plays one recorded move"), T("▶ を押すと、選んだ所まで記録の通りに進めます。もう過ぎたターンを選んだ時は、戦闘の最初に戻ってから進めます", "▶ plays the recorded moves up to the chosen point. If that turn has already passed, it starts over from turn 1"), T("記録の通りに進める(違う手を打った後は、このターンの始まりに戻ってから)", "Play the recorded moves (if you played something else, from the start of this turn)"), AutoPlay.Follow);
            HBoxContainer pace = Row(), trip = Row();
            // ＋/－ は、一番上の段の右はしに置く
            HBoxContainer top = (HBoxContainer)rows.GetChild(0);
            Button fold = Key(top, "", T("小さくする / 広げる", "Minimize / expand"), () => small = !small);
            if (tape != null) rows.GetChild(1).AddChild(new Control { CustomMinimumSize = new Vector2(32, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
            Word1(pace, T("速さ", "Speed"));
            string[] names = { T("等倍", "×1"), T("2倍", "×2"), T("超高速", "Instant") };
            Button[] speeds = Enumerable.Range(0, 3).Select(k => Key(pace, names[k], "", () => AutoPlay.Pick(k))).ToArray();
            foreach (Button b in speeds) b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            MenuButton jump = new() { TooltipText = T("好きなターンの始まりへ移ります(記録がある所まで)", "Go to the start of any recorded turn"), Flat = false, FocusMode = Control.FocusModeEnum.None };
            jump.ActionMode = BaseButton.ActionModeEnum.Release;
            jump.GuiInput += Drag;
            trip.AddChild(jump);
jump.AboutToPopup += () =>
            {
                PopupMenu m = jump.GetPopup();
                m.Clear();
                var two = AutoPlay.Lines;
                if (two.Rec == 0 || two.Own == 0) { for (int i = 1; i <= AutoPlay.Last; i++) m.AddItem(T($"{i}ターン目の始まりへ", $"To the start of turn {i}"), i); return; }
                // 元の記録と、この窓で打った手の2本がある時は、分けて出す
                m.AddSeparator(T("記録", "Recording"));
                for (int i = 1; i <= two.Rec; i++) m.AddItem(T($"{i}ターン目の始まりへ", $"To the start of turn {i}"), 1000 + i);
                m.AddSeparator(OwnName());
                for (int i = 1; i <= two.Own; i++) m.AddItem(T($"{i}ターン目の始まりへ", $"To the start of turn {i}"), 2000 + i);
            };
            jump.GetPopup().IdPressed += id => { if (id > 1000) AutoPlay.SeekLine((int)id % 1000, id < 2000); else AutoPlay.Seek((int)id); };
            Button first = Key(trip, T("◀◀ 最初", "◀◀ First"), T("戦闘の最初(1ターン目の始まり)へ戻ります", "Back to the start of the fight (turn 1)"), () => AutoPlay.Seek(1));
            Button back = Key(trip, T("◀ 前", "◀ Back"), T("前のターンの頭へ戻ります", "Back to the start of the previous turn"), AutoPlay.Back);
            Button head = Key(trip, T("ターン開始", "Turn start"), T("このターンの頭へ戻ります", "Back to the start of this turn"), () => AutoPlay.Seek(AutoPlay.Turn));
Button next = Key(trip, T("次 ▶", "Next ▶"), T("次のターンの始まりへ移ります。その先をまだ打っていない時は、AIがこのターンを打って進めます", "To the start of the next turn. If it has not been played yet, the AI plays this turn to get there"), AutoPlay.Next);
            next.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            HBoxContainer wide = Row();
            (PanelContainer Box, Action<int> Flip)? duo = AutoPlay.CanCompare ? CompareBox(layer, look, AutoPlay.Compare, OwnName) : null;
            bool offered = false;                                    // 両方の手が2ターン分そろったら、1回だけ、ひとりでに出す
            Button duel = Key(wide, T("記録とAIを比べる", "Compare with the recording"), T("ターンごとのHP・敵のHP・パワー・ポーション・出した札を並べます", "HP, enemy HP, powers, potions and cards played, turn by turn"), () => { offered = true; duo?.Flip(0); });
            duel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Label say = new() { AutowrapMode = _en ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Arbitrary, CustomMinimumSize = new Vector2(410, 0) };      // 折り返す幅を先に決めないと、高さが大きくなりすぎる
            say.AddThemeColorOverride("font_color", new Color(Card));
            rows.AddChild(say);
            void Put(Vector2 p)
            {
                Vector2 z = box.GetCombinedMinimumSize(), all = box.GetViewportRect().Size;
                box.Position = new Vector2(Math.Clamp(p.X, 0, Math.Max(0, all.X - z.X)), Math.Clamp(p.Y, 0, Math.Max(0, all.Y - z.Y)));
            }
            box.GuiInput += Drag;
            float low = 0;
            ulong look2 = 0;
            (int Turn, int Last, bool Ready, bool More) at = (0, 0, false, false);
            void Draw()
            {
                if (Time.GetTicksMsec() - look2 > 200) { look2 = Time.GetTicksMsec(); at = (AutoPlay.Turn, AutoPlay.CanSeek ? AutoPlay.Last : 0, AutoPlay.Ready, AutoPlay.More); if (!offered && duo is { } u && AutoPlay.Lines is { Rec: > 1, Own: > 1 }) { offered = true; if (!u.Box.Visible) u.Flip(0); } }
                Rect2? hud = above();
                if (hud is { } h)                                          // 手が変わるたびに coach の窓の高さも変わるので、一番長かった時の下に置いて、ばたばた動かないようにする
                    low = h.Size.Y < 90 ? h.End.Y : Math.Max(low, h.End.Y);
                if (!mine) Put(hud is { } h2 ? new Vector2(h2.GetCenter().X - box.Size.X / 2, low + 8) : new Vector2(box.GetViewportRect().Size.X - box.Size.X - 24, 110));
                string key = $"{AutoPlay.On}{AutoPlay.Once}{AutoPlay.Until}{AutoPlay.Speed}{AutoPlay.Say}{at}{small}{AutoPlay.Rolling}";
                if (key == was) return;
                was = key;
                bool run = AutoPlay.On || AutoPlay.Rolling;
                bool can = !run && at.Ready && at.Turn > 0;
                watch(AutoPlay.On, can, "");
                tape?.Invoke(AutoPlay.Rolling, can && at.More, at.More || run || !at.Ready ? "" : T("この先の記録がありません(シャッフルした時は使えません)", "Nothing is recorded after this (not available after a shuffle)"));
                fold.Text = small ? "＋" : "－";
                pace.Visible = !small;
                box.CustomMinimumSize = new Vector2(small ? 0 : 440, 0);
                for (int k = 0; k < 3; k++) speeds[k].Modulate = new Color(1, 1, 1, AutoPlay.Speed == k ? 1 : .5f);
                trip.Visible = AutoPlay.CanSeek && !small;
                wide.Visible = AutoPlay.CanCompare && !small;
                jump.Text = (at.Turn > 0 ? T($"{at.Turn}ターン目", $"Turn {at.Turn}") : T("戦闘の後", "After the fight")) + " ▼";
                back.Disabled = at.Last == 0 || at.Turn == 1;
                head.Disabled = at.Last == 0 || at.Turn == 0;
                next.Disabled = run || !at.Ready || at.Turn == 0;
                next.Text = T("次 ▶", "Next ▶") + (at.Turn > 0 && at.Turn >= at.Last ? "(AI)" : "");
                jump.Disabled = first.Disabled = at.Last == 0;
                say.Text = AutoPlay.Say;
                say.Visible = AutoPlay.Say != "" && (!small || AutoPlay.Warn);
                box.ResetSize();
                if (mine) Put(box.Position);
            }
            Draw();
            tree.ProcessFrame += Draw;
        }

        private static string OwnName() => AutoPlay.Hand ? T("AI", "AI") : T("練習", "Practice");

        /// <summary>「比べる」の窓。元の記録と、もう1つの手(AI)を、ターンの始まりの形で並べる。返すのは、窓と、出す・しまうの切りかえ。source = 表の中身、mine = もう1つの手の呼び名</summary>
        private static (PanelContainer Box, Action<int> Flip) CompareBox(Node layer, Theme look, Func<string?> source, Func<string> mine)
        {
            Color rec = new("#c98500"), own = new("#3987e5"), dim = new(Dim), ink = new("#dfe5f0");
            PanelContainer box = new() { Theme = look, Visible = false, ProcessMode = Node.ProcessModeEnum.Always, CustomMinimumSize = new Vector2(560, 0), Position = new Vector2(40, 190) };
            layer.AddChild(box);
            VBoxContainer rows = new();
            rows.AddThemeConstantOverride("separation", 6);
            box.AddChild(rows);
            bool hold = false;
            Vector2 grab = Vector2.Zero;
            box.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) { hold = b.Pressed; grab = box.GetGlobalMousePosition() - box.Position; }
                else if (e is InputEventMouseMotion && hold) { Vector2 all = box.GetViewportRect().Size - box.Size, p = box.GetGlobalMousePosition() - grab; box.Position = new Vector2(Math.Clamp(p.X, 0, Math.Max(0, all.X)), Math.Clamp(p.Y, 0, Math.Max(0, all.Y))); }
            };
            Label Put(Control at, string text, Color c, float width = 0, bool wrap = false)
            {
                Label l = new() { Text = text, VerticalAlignment = VerticalAlignment.Top, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, CustomMinimumSize = new Vector2(width, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
                if (wrap) { l.AutowrapMode = _en ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Arbitrary; l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; }
                l.AddThemeColorOverride("font_color", c);
                at.AddChild(l);
                return l;
            }
            HBoxContainer top = new();
            rows.AddChild(top);
            int turn = 0;                                            // 0 = 両方にある、一番後ろのターン
            List<JsonElement> A = new(), B = new();
            string text = "";
            Action draw = () => { };
            Button Flat(string t, Action go) { Button b = Btn(t, () => { go(); draw(); }); b.FocusMode = Control.FocusModeEnum.None; top.AddChild(b); return b; }
            int Shown() => turn > 0 ? turn : A.Count > 0 && B.Count > 0 ? Math.Min(A.Count, B.Count) : Math.Max(1, Math.Max(A.Count, B.Count));
            Button back = Flat("◀", () => turn = Math.Max(1, Shown() - 1));
            Label name = Put(top, "", ink);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.SizeFlagsVertical = Control.SizeFlags.Fill;
            Button next = Flat("▶", () => turn = Math.Min(Math.Max(A.Count, B.Count), Shown() + 1));
            top.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
            Flat("×", () => box.Visible = false);

            // 自分のHPの移り変わり
            Control graph = new() { CustomMinimumSize = new Vector2(536, 104), MouseFilter = Control.MouseFilterEnum.Ignore };
            rows.AddChild(graph);
            graph.Draw += () => Lines2(graph, look, A, B, mine(), Shown());

            VBoxContainer table = new();
            table.AddThemeConstantOverride("separation", 4);
            rows.AddChild(table);
            draw = () =>
            {
                int t = Shown();
                name.Text = T($"{t}ターン目の始まり", $"Start of turn {t}");
                back.Disabled = t <= 1;
                next.Disabled = t >= Math.Max(A.Count, B.Count);
                foreach (Node x in table.GetChildren()) { table.RemoveChild(x); x.QueueFree(); }
                HBoxContainer Line(string head, string a, string b, bool differ)
                {
                    HBoxContainer h = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
                    h.AddThemeConstantOverride("separation", 10);
                    table.AddChild(h);
                    Put(h, head, dim, 96);
                    Put(h, a, differ ? ink : dim, 205, true);
                    Put(h, b, differ ? ink : dim, 205, true);
                    return h;
                }
                HBoxContainer cap = Line("", T("記録", "Recording"), mine(), true);
                ((Label)cap.GetChild(1)).AddThemeColorOverride("font_color", rec.Lightened(.25f));
                ((Label)cap.GetChild(2)).AddThemeColorOverride("font_color", own.Lightened(.25f));
                foreach ((string head, string left, string other, bool differ) in Pairs(A, B, t)) Line(head, left, other, differ);
                if (A.Count == 0 || B.Count == 0) Put(table, A.Count == 0 ? T("この練習には、比べる記録がありません(シャッフル)", "There is no recording to compare with (shuffled)") : T("AIに打たせるか、自分で打つと、右側に並びます", "Play on, or let the AI play, and the right side fills in"), new Color(Card), 440, true);
                graph.QueueRedraw();
                box.ResetSize();
            };
            ulong seen = 0;
            void Load(bool force)
            {
                seen = Time.GetTicksMsec();
                string now = source() ?? "";
                if (!force && now == text) return;
                text = now;
                if (now != "") { using JsonDocument d = JsonDocument.Parse(now); A = L(P(d.RootElement, "rec")).Select(x => x.Clone()).ToList(); B = L(P(d.RootElement, "own")).Select(x => x.Clone()).ToList(); }
                draw();
            }
            Godot.Timer tick = new() { WaitTime = .5, Autostart = true, ProcessMode = Node.ProcessModeEnum.Always };
            box.AddChild(tick);
            tick.Timeout += () => { if (box.Visible && Time.GetTicksMsec() - seen > 400) Load(false); };
            return (box, at => { box.Visible = !box.Visible; if (box.Visible) { turn = at; Load(true); } });      // at = 出す時のターン(0 = 両方にある、一番後ろ)
        }

        /// <summary>自分のHPの移り変わり(ターンの始まりごと)。記録と、もう1つの手。mark = 縦の線を引くターン(0 = 引かない)</summary>
        private static void Lines2(Control graph, Theme look, List<JsonElement> A, List<JsonElement> B, string mine, int mark)
        {
            Color rec = new("#c98500"), own = new("#3987e5"), dim = new(Dim), ink = new("#dfe5f0");
            Font font = look.DefaultFont ?? ThemeDB.FallbackFont;
            float left = 34, right = graph.Size.X - 44, low = graph.Size.Y - 20, high = 8;
            int n = Math.Max(2, Math.Max(A.Count, B.Count));
            double max = A.Concat(B).Select(x => N(P(x, "max")) ?? 1).DefaultIfEmpty(1).Max();
            Vector2 At(int i, double hp) => new(left + (right - left) * i / (n - 1), (float)(low - (low - high) * hp / max));
            foreach (double v in new[] { 0, max / 2, max }) { graph.DrawLine(At(0, v), At(n - 1, v), new Color(1, 1, 1, .08f)); graph.DrawString(font, new Vector2(0, At(0, v).Y + 5), Math.Round(v).ToString(), HorizontalAlignment.Right, left - 6, 12, dim); }
            if (mark > 0) graph.DrawLine(At(mark - 1, 0), At(mark - 1, max), new Color(1, 1, 1, .3f));
            for (int i = 0; i < n; i++) graph.DrawString(font, new Vector2(At(i, 0).X - 15, graph.Size.Y - 4), (i + 1).ToString(), HorizontalAlignment.Center, 30, 12, i == mark - 1 ? ink : dim);
            graph.DrawString(font, new Vector2(left + 4, low - 4), T("自分のHP(ターンの始まり)", "Your HP at the start of each turn"), HorizontalAlignment.Left, -1, 12, dim);
            float last = -99;
            foreach ((List<JsonElement> line, Color c, string tag) in new[] { (A, rec, T("記録", "Rec.")), (B, own, mine) })
            {
                if (line.Count == 0) continue;
                Vector2[] pts = line.Select((x, i) => At(i, N(P(x, "hp")) ?? 0)).ToArray();
                for (int i = 1; i < pts.Length; i++) graph.DrawLine(pts[i - 1], pts[i], c, 2, true);
                foreach (Vector2 q in pts) { graph.DrawCircle(q, 5, new Color("#181c23")); graph.DrawCircle(q, 4, c); }
                float y = pts[^1].Y + 5;
                if (Math.Abs(y - last) < 13 && pts.Length == A.Count) y = last + (y >= last ? 13 : -13);      // 名前が重ならないように、ずらす
                last = y;
                graph.DrawString(font, new Vector2(pts[^1].X + 9, y), tag, HorizontalAlignment.Left, -1, 12, ink);
            }
        }

        /// <summary>比べる表の、1段ずつ: 見出し・記録・もう1つの手・違うか。t = ターン</summary>
        private static List<(string Head, string A, string B, bool Differ)> Pairs(List<JsonElement> A, List<JsonElement> B, int t)
        {
            List<(string, string, string, bool)> o = new();
            JsonElement? a = t <= A.Count ? A[t - 1] : null, b = t <= B.Count ? B[t - 1] : null;
            string none = T("(無し)", "(none)"), over = T("(もう終わっている)", "(already over)");
            string Hp(JsonElement x) => N(x) > 9999999 ? "∞" : S(x);                     // ボスが倒れる前の、HPが無くなる形態
            void Row(string head, Func<JsonElement, string> show)
            {
                string x = a is { } p ? show(p) : A.Count > 0 ? over : "-", y = b is { } q ? show(q) : B.Count > 0 ? over : "-";
                o.Add((head, x == "" ? none : x, y == "" ? none : y, x != y));
            }
            Row(T("自分のHP", "Your HP"), x => $"{S(P(x, "hp"))} / {S(P(x, "max"))}" + (N(P(x, "block")) is > 0 ? T($"  ブロック {S(P(x, "block"))}", $"  Block {S(P(x, "block"))}") : ""));
            Row(T("敵のHP", "Enemy HP"), x => string.Join("\n", L(P(x, "foe")).Select(f => (L(P(x, "foe")).Count > 1 ? S(f[0]) + "  " : "") + $"{Hp(f[1])} / {Hp(f[2])}")));
            Row(T("ポーション", "Potions"), x => string.Join("\n", L(P(x, "pot")).Select(S)));
            // パワーは、同じ名前を同じ段にそろえる
            Dictionary<string, double> Pow(JsonElement? x) => x is { } v ? L(P(v, "pow")).GroupBy(z => S(z[0])).ToDictionary(g => g.Key, g => g.Sum(z => N(z[1]) ?? 0)) : new();
            Dictionary<string, double> pa = Pow(a), pb = Pow(b);
            string One(Dictionary<string, double> d, JsonElement? at, string k) => at == null ? "-" : d.TryGetValue(k, out double v) ? $"{k} {v}" : none;
            string pow = T("パワー", "Powers");
            if (pa.Count + pb.Count == 0) o.Add((pow, none, none, false));
            foreach (string k in pa.Keys.Union(pb.Keys)) { string m = One(pa, a, k), n = One(pb, b, k); o.Add((pow, m, n, m != n)); pow = ""; }
            Row(T("このターンに\n使った札(順番)", "Played this\nturn, in order"), x => string.Join("\n", L(P(x, "play")).Select((c, i) => $"{i + 1}. {S(c)}")));
            return o;
        }
    }
}
