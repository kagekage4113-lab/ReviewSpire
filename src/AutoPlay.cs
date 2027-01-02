using System;
using System.Linq;
using System.Reflection;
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
        internal static int Until, Speed;                      // このターンの番が終わったら止まる(0 = 最後まで) / 速さ(0 = 等倍、1 = 2倍、2 = 超高速)
        internal static bool Warn;                             // Say が、小さくしている時も出すべき知らせか
        internal static string Say = "";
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

        /// <summary>そのターンの頭へ移る。AIは止める</summary>
        internal static void Seek(int turn)
        {
            Set(false);
            try { Say = ModSeek?.Invoke(null, new object[] { turn }) as string ?? ""; } catch (Exception e) { Say = (e.InnerException ?? e).Message; }
        }

        internal static void Back() => Seek(Turn == 0 ? Math.Max(1, Last) : Math.Max(1, Turn - 1));

        /// <summary>次のターンの頭へ移る(記録がある時だけ)</summary>
        internal static void Next() { if (Turn > 0 && Turn < Last) Seek(Turn + 1); }

        /// <summary>記録の通りに、選んだ速さで進める。until = このターンの番が終わるまで(0 = 最後まで)</summary>
        internal static void Follow(bool once, int until)
        {
            if (Turn == 0 || On || !More) return;
            Set(false);
            int goal = until > 0 ? Math.Max(until, Turn) + 1 : int.MaxValue;
            _goal = once ? 0 : goal;
            try { Say = ModRoll?.Invoke(null, new object[] { goal, (Func<double>)(() => Gap), once }) as string ?? T("記録の通りに進めています", "Following the recorded moves"); } catch (Exception e) { Say = (e.InnerException ?? e).Message; }
            Pace();
        }

        public static async Task Main(Action<string> note)
        {
            try
            {
                for (int i = 0; NGame.Instance == null && i < 3600; i++) await Assist.Frames(1);
                await NGame.Instance!.GameStartupComplete;
                for (int i = 0; Entry.Loop == null && i < 3600; i++) await Assist.Frames(1);
                if (Entry.Loop == null) { note("観戦: Sts2Coach が動いていません"); return; }
                bool want = System.Environment.GetEnvironmentVariable(Env) == "1", bar = false, rolled = false;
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
                    if (!Ready || !CombatManager.Instance.IsInProgress)
                    {
                        if (On && plays > 0 && Ready) { Set(false, T("戦闘が終わりました", "The fight is over")); note($"観戦: {plays}手で戦闘が終わりました"); plays = 0; }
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
                    if (Until > 0 && Turn > Until) { int done = Until; Until = 0; Set(false, T($"{done}ターン目まで打ちました。ここから自分で打てます", $"Played through turn {done}. Your turn")); continue; }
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
                    if (ok) { plays++; tries = 0; if (Once) Set(false, Say); }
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
                until.AddItem(T("このターンまで", "This turn"), 1000);
                for (int i = 1; i <= 15; i++) until.AddItem(T($"{i}ターン目まで", $"Through turn {i}"), i);
                until.GuiInput += Drag;
                until.Pressed += () => { if (slid) until.GetPopup().Hide(); else { step = false; was = ""; } };
                until.ItemSelected += _ => { step = false; was = ""; };
                row.AddChild(until);
                Button play = Key(row, "", "", () =>
                {
                    if (AutoPlay.On || AutoPlay.Rolling) { AutoPlay.Stop(); return; }
                    int to = until.GetSelectedId();
                    go(step, to == 0 ? 0 : Math.Max(AutoPlay.Turn, to == 1000 ? 0 : to));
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
            Action<bool, bool, string> watch = Play(T("AIの観戦", "Watch the AI"), T("▶ を押すたびに、AIが1手だけ打ちます", "Each ▶ plays one move by the AI"), T("▶ を押すと、選んだターンまでAIが打ちます", "▶ lets the AI play through the chosen turn"), T("AIが打つ", "Let the AI play"),
                (once, to) => { (AutoPlay.Once, AutoPlay.Until) = (once, to); AutoPlay.Set(true); });
            Action<bool, bool, string>? tape = !AutoPlay.CanFollow ? null : Play(T("記録の観戦", "Watch replay"), T("▶ を押すたびに、記録の手を1つ進めます", "Each ▶ plays one recorded move"), T("▶ を押すと、選んだターンまで記録の通りに進めます", "▶ plays the recorded moves through the chosen turn"), T("記録の通りに進める", "Play the recorded moves"), AutoPlay.Follow);
            HBoxContainer pace = Row(), trip = Row();
            // ＋/－ は、一番上の段の右はしに置く
            HBoxContainer top = (HBoxContainer)rows.GetChild(0);
            Button fold = Key(top, "", T("小さくする / 広げる", "Minimize / expand"), () => small = !small);
            if (tape != null) rows.GetChild(1).AddChild(new Control { CustomMinimumSize = new Vector2(32, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
            Word1(pace, T("速さ", "Speed"));
            string[] names = { T("等倍", "×1"), T("2倍", "×2"), T("超高速", "Instant") };
            Button[] speeds = Enumerable.Range(0, 3).Select(k => Key(pace, names[k], "", () => { AutoPlay.Speed = k; AutoPlay.Pace(); })).ToArray();
            foreach (Button b in speeds) b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            MenuButton jump = new() { TooltipText = T("好きなターンの始まりへ移ります(記録がある所まで)", "Go to the start of any recorded turn"), Flat = false, FocusMode = Control.FocusModeEnum.None };
            jump.ActionMode = BaseButton.ActionModeEnum.Release;
            jump.GuiInput += Drag;
            trip.AddChild(jump);
            jump.AboutToPopup += () => { PopupMenu m = jump.GetPopup(); m.Clear(); for (int i = 1; i <= AutoPlay.Last; i++) m.AddItem(T($"{i}ターン目の始まりへ", $"To the start of turn {i}"), i); };
            jump.GetPopup().IdPressed += id => AutoPlay.Seek((int)id);
            Button first = Key(trip, T("◀◀ 最初", "◀◀ First"), T("戦闘の最初(1ターン目の始まり)へ戻ります", "Back to the start of the fight (turn 1)"), () => AutoPlay.Seek(1));
            Button back = Key(trip, T("◀ 前", "◀ Back"), T("前のターンの頭へ戻ります", "Back to the start of the previous turn"), AutoPlay.Back);
            Button head = Key(trip, T("ターン開始", "Turn start"), T("このターンの頭へ戻ります", "Back to the start of this turn"), () => AutoPlay.Seek(AutoPlay.Turn));
Button next = Key(trip, T("次 ▶", "Next ▶"), T("次のターンの始まりへ移ります(記録がある所まで)", "To the start of the next turn, if it is recorded"), AutoPlay.Next);
            next.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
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
                if (Time.GetTicksMsec() - look2 > 200) { look2 = Time.GetTicksMsec(); at = (AutoPlay.Turn, AutoPlay.CanSeek ? AutoPlay.Last : 0, AutoPlay.Ready, AutoPlay.More); }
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
                tape?.Invoke(AutoPlay.Rolling, can && at.More, at.More || run || !at.Ready ? "" : T("この先の記録がありません(シャッフルした時や、記録と違う手を打った後は使えません)", "Nothing is recorded after this (not available after a shuffle, or once the moves differ from the recording)"));
                fold.Text = small ? "＋" : "－";
                pace.Visible = !small;
                box.CustomMinimumSize = new Vector2(small ? 0 : 440, 0);
                for (int k = 0; k < 3; k++) speeds[k].Modulate = new Color(1, 1, 1, AutoPlay.Speed == k ? 1 : .5f);
                trip.Visible = AutoPlay.CanSeek && !small;
                jump.Text = (at.Turn > 0 ? T($"{at.Turn}ターン目", $"Turn {at.Turn}") : T("戦闘の後", "After the fight")) + " ▼";
                back.Disabled = at.Last == 0 || at.Turn == 1;
                head.Disabled = at.Last == 0 || at.Turn == 0;
                next.Disabled = at.Turn == 0 || at.Turn >= at.Last;
                jump.Disabled = first.Disabled = at.Last == 0;
                say.Text = AutoPlay.Say;
                say.Visible = AutoPlay.Say != "" && (!small || AutoPlay.Warn);
                box.ResetSize();
                if (mine) Put(box.Position);
            }
            Draw();
            tree.ProcessFrame += Draw;
        }
    }
}
