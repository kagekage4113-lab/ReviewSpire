using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CoachTest
{
    /// <summary>
    /// ふり返りの「AIが1ターン目から打つと」の表を、裏で作る。ゲームをもう1つ、画面も音も無しで立ち上げて(--headless)、リプレイMODの記録をAIに最後まで打たせる。
    /// 本物のセーブや設定に触らないように、セーブの置き場所(APPDATA)を、このMODのフォルダの中の別の場所にして、Steam とも切り離す。記録は写しを渡す。
    /// 表を書くのは、立ち上がったゲームの中の AutoPlay。ここは、頼んで、見張るだけ。
    /// </summary>
    internal static class TableMaker
    {
        internal const string Queue = "SPIRE_REVIEW_QUEUE", Parent = "SPIRE_REVIEW_PARENT";
        private static Process? _game;
        private static string _asked = "";
        private static string Dir => Path.GetDirectoryName(AutoPlay.Table("x"))!;
        private static string Want => Path.Combine(Dir, "want.txt");
        private static bool Alive { get { try { return _game is { HasExited: false }; } catch { return false; } } }

        private static readonly Assembly? Mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SpireReplay");
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>裏で作れるか(リプレイMODが 1.2.0 以降)</summary>
        internal static bool Can => Mod?.GetType("SpirePractice.Practice")?.GetMethod("Open", Any) != null;

        /// <summary>作っている途中か</summary>
        internal static bool Busy(string file) => _asked == Path.GetFileName(file) && Alive && !AutoPlay.Complete(file) && !File.Exists(AutoPlay.Table(file) + ".fail");

        /// <summary>作れなかった時の、そのわけ</summary>
        internal static string? Why(string file) { try { string f = AutoPlay.Table(file) + ".fail"; return File.Exists(f) ? File.ReadAllText(f) : null; } catch { return null; } }

        internal static void Fail(string file, string why) { try { Directory.CreateDirectory(Dir); File.WriteAllText(AutoPlay.Table(file) + ".fail", why); } catch { } }

        internal static void Forgive(string file) { try { File.Delete(AutoPlay.Table(file) + ".fail"); } catch { } }

        /// <summary>この記録の表を作ってもらう。もう動いていれば、次に作る物として渡すだけ</summary>
        internal static void Ask(string file)
        {
            string name = Path.GetFileName(file);
            try
            {
                if (_asked == name && _game != null && !Alive) { Fail(file, Viewer.Lang() == "jpn" ? "裏で動かしたゲームが、途中で終わりました" : "The background game closed too early"); _game = null; _asked = ""; return; }
                if (_asked == name && Alive) return;
                // ゲームの版が違う記録などは、立ち上げる前に分かる
                try { Mod!.GetType("SpirePractice.Library")!.GetMethod("Read", Any)!.Invoke(null, new object[] { file }); } catch (Exception e) { Fail(file, (e.InnerException ?? e).Message); return; }
                string home = Path.Combine(Dir, "appdata"), user = Path.Combine(home, "SlayTheSpire2"), to = Path.Combine(user, "spire_practice", "library"), coach = Path.Combine(Dir, "practice");
                Directory.CreateDirectory(to);
                if (!Alive) foreach (string old in Directory.GetFiles(to, "*.stspuzzle")) File.Delete(old);      // 前の時に渡した写し
                File.Copy(file, Path.Combine(to, name), true);
                File.WriteAllText(Want, name);
                _asked = name;
                if (Alive) return;
                Settings(Path.Combine(user, "default", "1"));
                Directory.CreateDirectory(coach);
                string from = System.Environment.GetEnvironmentVariable("STS2_COACH_DATA") ?? "";
                File.Copy(Path.Combine(from, "Sts2Coach.config.json"), Path.Combine(coach, "Sts2Coach.config.json"), true);      // 今動いているAIに、つながるように
                string exe = OS.GetExecutablePath();
                ProcessStartInfo s = new(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
                foreach (string x in new[] { "--force-steam=off", "--headless", "--audio-driver", "Dummy" }) s.ArgumentList.Add(x);
                foreach ((string k, string v) in new[] { ("APPDATA", home), ("STS2_COACH_DATA", coach), ("SPIRE_PRACTICE_SESSION", name), ("SPIRE_PRACTICE_SHUFFLE", "0"), ("SPIRE_PRACTICE_TURN", "1"), (AutoPlay.Env, "table"), (Queue, Want), (Parent, System.Environment.ProcessId.ToString()) }) s.Environment[k] = v;
                _game = Process.Start(s);
                try { _game!.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                try { Mod!.GetType("SpirePractice.Practice")!.GetField("Hidden", Any)!.SetValue(null, _game!.Id); } catch { }
            }
            catch (Exception e) { Fail(file, e.Message); _asked = ""; }
        }

        /// <summary>裏のゲームに、終わってもらう。自分で終わる(途中で無理に止めない)</summary>
        private static void Stop() { if (Alive) try { File.WriteAllText(Want, "quit"); } catch { } _asked = ""; _game = null; _left.Clear(); }

        // ---- 1ラン分を、順番に作る ----
        private static readonly List<string> _left = new();
        private static int _all, _dead;
        private static ulong _next, _calm;
        internal static long Fresh;                            // 今終わったラン(開始時刻)。ロビーに戻ったら、自動で作る

        internal static void Start(IEnumerable<string> files)
        {
            bool idle = _left.Count == 0;
            foreach (string f in files) if (!_left.Contains(f) && !AutoPlay.Complete(f)) { Forgive(f); _left.Add(f); _all = idle ? _left.Count : _all + 1; }
            _dead = 0;
        }

        /// <summary>作る物に入っているか。入っていれば、今いくつ目か</summary>
        internal static (int Now, int All)? Job(string file) => _left.Contains(file) ? (_all - _left.Count + 1, _all) : null;

        /// <summary>毎コマ呼ばれる。1つできたら、次を頼む。ランを始めたら、やめる</summary>
        internal static void Tick()
        {
            ulong now = Time.GetTicksMsec();
            if (now < _next) return;
            _next = now + 500;
            if (_left.Count == 0 && Fresh == 0) return;
            if (RunManager.Instance?.State != null) { Stop(); _calm = now; return; }      // 遊んでいる間は動かさない。残りは、ふり返りのボタンで続けられる
            if (!Viewer.PastReady()) { _calm = now; return; }
            if (Fresh != 0 && Can && now - _calm > 4000)
            {
                long run = Fresh;
                bool found = false;
                Dictionary<int, string> files = ReplayLink.Files(run, () => found = true);
                if (files.Count > 0 || found) { Fresh = 0; Start(files.OrderBy(x => x.Key).Select(x => x.Value).Where(ReplayLink.IsFight)); }
            }
            while (_left.Count > 0 && (AutoPlay.Complete(_left[0]) || Why(_left[0]) != null)) _left.RemoveAt(0);
            if (_left.Count == 0) { if (Fresh == 0) Stop(); return; }
            bool was = _asked == Path.GetFileName(_left[0]) && _game != null && !Alive;
            if (was && ++_dead >= 2) { Ask(_left[0]); Stop(); return; }      // 2回続けて途中で終わるなら、残りも同じなので、やめる
            Ask(_left[0]);
        }

        // 今の設定を写して、音と窓だけ変える。MODの入り切りと言語は、今と同じにしないと、記録を開けない
        private static void Settings(string dir)
        {
            JsonObject o = new();
            try { o = JsonNode.Parse(File.ReadAllText(ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath("settings.save")))) as JsonObject ?? o; } catch { }
            o["fullscreen"] = false;
            o["volume_master"] = 0.0;
            o["skip_intro_logo"] = true;
            o["seen_ea_disclaimer"] = true;
            o["fps_limit"] = 60;
            o["limit_fps_in_background"] = false;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "settings.save"), o.ToJsonString());
        }
    }
}
