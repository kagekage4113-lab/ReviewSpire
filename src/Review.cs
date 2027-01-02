using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor;
using SpireAdvisor.Decisions;
using SpireAdvisor.Net;
using SpireHost.Driver;
using Sts2Coach;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("sts2")]
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("Sts2Coach")]

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute(string assemblyName) : Attribute
    {
        public string AssemblyName { get; } = assemblyName;
    }
}

namespace CoachTest
{
    /// <summary>記録側(Watch.cs)が見る、コーチの今の画面</summary>
    internal static class Driver
    {
        public static ScanResult? Scan => Entry.Loop?._scanner._result;
    }

    internal static class Assist
    {
        public static async Task Frames(int n)
        {
            SceneTree tree = (SceneTree)Engine.GetMainLoop();
            for (int i = 0; i < n; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>
    /// ふり返りMOD(Sts2CoachReview)の入口。Sts2Coach(jkomiyama、MIT)に足す形で入れる。遊んでいる間は記録するだけで、操作はしない。
    /// ランが終わると、Sts2Coach の Python で採点をまとめ、ロビーの「ふり返り」から見られるようにする。
    /// 記録の場所: %LOCALAPPDATA%\Sts2CoachReview (runs = 終わったラン、log = 遊んでいる時の記録)
    /// </summary>
    [ModInitializer("Init")]
    public static class Review
    {
        private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false };
        private static string _mod = "", _home = "", _log = "";

        public static void Init()
        {
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("STS2_COACH_TEST"))) return;      // 自動で回すラボの中では何もしない
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SESSION")))   // リプレイMODの練習の窓。練習は、ふり返りに残さない。AIの観戦だけ動かす
            {
                _home = Home();
                Viewer.Lang = () => Texts.GameLanguage;
                Callable.From(() => { _ = AutoPlay.Main(Note); }).CallDeferred();
                return;
            }
            _mod = Path.GetDirectoryName(typeof(Review).Assembly.Location) ?? "";
            _home = Home();
            Callable.From(() => { _ = Main(); }).CallDeferred();
        }

        private static string Home()
        {
            string? data = System.Environment.GetEnvironmentVariable("STS2_COACH_DATA");
            string plain = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Sts2CoachReview");
            return string.IsNullOrEmpty(data) || Path.GetFileName(data) == "practice" ? plain : Path.Combine(data, "review");      // practice = 練習の窓のために Share() が入れた場所
        }

        private static void Note(string text) { try { File.AppendAllText(Path.Combine(_home, "review.log"), $"{DateTime.Now:s} {text}\n"); } catch { } }

        private static async Task Main()
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(_home, "runs"));
                for (int i = 0; NGame.Instance == null && i < 3600; i++) await Frame();
                await NGame.Instance!.GameStartupComplete;
                for (int i = 0; Entry.Loop == null && i < 3600; i++) await Frame();
                if (Entry.Loop == null) { Note("Sts2Coach が動いていません"); return; }
                bool hide = true;
                string conf = Path.Combine(_home, "review.config.json");
                try
                {
                    if (File.Exists(conf)) { JsonNode? c = JsonNode.Parse(File.ReadAllText(conf)); hide = (bool?)c?["hide_advice"] ?? true; Viewer._autoTable = (bool?)c?["auto_compare"] ?? true; }
                    else File.WriteAllText(conf, "{\n  \"hide_advice\": true\n}\n");          // true = 遊んでいる間は、AIの意見を画面に出さない
                }
                catch (Exception e) { Note("設定が読めません: " + e.Message); }
                Share();
                _log = Path.Combine(_home, "log", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(_log);
                Viewer.Lang = () => Texts.GameLanguage;
                Viewer.Dir = Path.Combine(_home, "runs");
                Viewer.Names = Names.All;
                Viewer.Tip = Names.Tip;
                Viewer.Busy = m => m.SubmenuStack.SubmenusOpen;
                (Viewer.Title, Viewer.Saves, Viewer.PastDir) = (Names.Title, OS.GetUserDataDir(), Path.Combine(_home, "past"));
                Viewer.PastReady = () => Entry.Loop is { _client.Connected: true } && RunManager.Instance.State == null;
                Viewer.PastJudge = Rate;
                Speak();
                Note($"始めました。mod {_mod}、コーチの記録 {Log.Dir}");
                await Watch.Loop(Entry.Loop, new Watch.Later(_log), Tell, async s => { ulong t = Time.GetTicksMsec(); while (Time.GetTicksMsec() - t < s * 1000) await Frame(); }, hide);
            }
            catch (Exception e) { Note("止まりました: " + e); }
        }

        private static string _lang = "";

        /// <summary>
        /// ゲームの表示言語に合わせる(起動の時と、ロビーで言語を変えた時)。言語と、名前の表を書き出して、前のランの文を裏で作り直す。
        /// 前に途中で閉じた計算の続きも、ここから始める
        /// </summary>
        internal static void Speak()
        {
            string lang = Texts.GameLanguage;
            if (lang == _lang || _home == "") return;
            _lang = lang;
            Viewer.Forget();
            try { File.WriteAllText(Path.Combine(_home, "names.json"), JsonSerializer.Serialize(Viewer.Names().Where(x => x.Value.StartsWith("CARD:")).GroupBy(x => x.Value[5..]).ToDictionary(g => g.Key, g => g.First().Key), Plain)); } catch (Exception e) { Note("札の名前: " + e.Message); }
            string? py = Python();
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.Combine(_home, "loc"));
                    foreach (string x in new[] { "jpn", "eng", lang }.Distinct())
                    {
                        string to = Path.Combine(_home, "loc", x + ".json");
                        File.WriteAllText(to + ".tmp", JsonSerializer.Serialize(Names.Loc(x), Plain));
                        File.Move(to + ".tmp", to, true);
                    }
                    File.WriteAllText(Path.Combine(_home, "lang.txt"), lang);
                    if (py == null || !Directory.EnumerateDirectories(Path.Combine(_home, "runs")).Any(d => File.Exists(Path.Combine(d, "engine.jsonl")) || (File.Exists(Path.Combine(d, "replay.jsonl")) && File.Exists(Path.Combine(d, "src", "run.json")) && Said(d) != $"{lang} {Form}"))) return;
                    using (Win32ProcessLauncher.Launch(py, new[] { "-B", Path.Combine(_mod, "review", "again.py"), _home }, _mod, new System.Collections.Generic.Dictionary<string, string?> { ["PYTHONUTF8"] = "1" }, new[] { "PYTHONHOME", "PYTHONPATH" })) { }
                }
                catch (Exception e) { Note("言語の準備: " + e.Message); }
            });
        }

        private const int Form = 2;      // view.json の作り方の版(review/view_replay.py の FORM と同じ数)

        // そのランの view.json が、何語の、どの版の作り方か(例: jpn 2)
        private static string Said(string dir) => File.Exists(Path.Combine(dir, "lang.txt")) ? File.ReadAllText(Path.Combine(dir, "lang.txt")).Trim() : "jpn";

        /// <summary>
        /// リプレイMODの練習は、ゲームをもう1つ立ち上げる。そこの Sts2Coach が2つ目のAIを読み込むと、メモリを倍使ってしまうので、今動いているAIにつながるようにする。
        /// この窓の環境変数を変えるだけ(Sts2Coach は起動の時に1回読むだけなので、この窓には影響しない)。後から立ち上がる練習の窓に引きつがれる
        /// </summary>
        private static void Share()
        {
            try
            {
                if (!ReplayLink.Here || Entry._server is not { } server) return;
                string dir = Path.Combine(_home, "practice");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "Sts2Coach.config.json"), new JsonObject { ["start_server"] = false, ["port"] = server.Port, ["language"] = Entry._config.Language, ["badges"] = false, ["hud_folded"] = true }.ToJsonString());
                System.Environment.SetEnvironmentVariable("STS2_COACH_DATA", dir);
            }
            catch (Exception e) { Note("練習の窓の準備: " + e.Message); }
        }

        // Sts2Coach の Python を借りる
        private static string? Python()
        {
            string dir = Entry._server?._dir ?? "";
            if (dir == "" && File.Exists(Path.Combine(Entry._modDir, "server_dir.txt"))) dir = File.ReadAllText(Path.Combine(Entry._modDir, "server_dir.txt")).Trim();
            string python = Entry._config.Python.Length > 0 ? Entry._config.Python : Path.Combine(dir, ".venv", "Scripts", "python.exe");
            if (File.Exists(python)) return python;
            Note("Python が見つかりません: " + python);
            return null;
        }

        /// <summary>過去のラン1つを採点する。ランが始まったら、すぐやめる</summary>
        private static async Task<string> Rate(string file, string to, Action<int, int> tell, Func<bool> still)
        {
            if (Entry.Loop is not { } loop || !loop._client.Connected || loop._client.Hello is not { } hello) return Viewer.Lang() == "jpn" ? "AIにつながっていません" : "the AI is not connected";
            loop._frames.SetResetFlags((int)hello["reset_flags"]!);
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            string why;
            try { why = await PastRun.Judge(loop._frames, loop._client.Port, $"{(string?)hello["model"]} {(int?)hello["updates"]}", file, to, tell, () => still() && RunManager.Instance.State == null, Frame); }
            catch (Exception e) { Note($"過去のラン {Path.GetFileName(file)}: {e}"); throw; }
            Note($"過去のラン {Path.GetFileName(file)}: {(why == "" ? "できました" : why)} {t.Elapsed.TotalSeconds:0.0}秒");
            return why;
        }

        private static Task Frame() => Assist.Frames(1);

        // 記録と同じ裏の流れから、書いた順に呼ばれる。だから run end が来た時には、記録は全部書き終わっている
        private static void Tell(string what, JsonObject? o)
        {
            File.AppendAllText(Path.Combine(_log, "driver.jsonl"), new JsonObject { ["what"] = what, ["more"] = o?.DeepClone() }.ToJsonString(Plain) + "\n");
            if (what != "run end" || (string?)o?["seed"] is not { Length: > 0 } seed) return;
            string script = Path.Combine(_mod, "review", "finish.py");
            ReplayLink.Forget();
            if (Python() is not { } python) return;
            string[] args = { "-B", script, "--home", _home, "--decisions", Log.Dir, "--saves", OS.GetUserDataDir(), "--seed", seed, "--over", (bool?)o["over"] == true ? "1" : "0", "--now", Path.GetFileName(_log) };
            using Win32ProcessLauncher.SpawnedProcess p = Win32ProcessLauncher.Launch(python, args, _mod, new System.Collections.Generic.Dictionary<string, string?> { ["PYTHONUTF8"] = "1" }, new[] { "PYTHONHOME", "PYTHONPATH" });
            string said = p.StdOut.ReadToEnd(), bad = p.StdErr.ReadToEnd();
            p.WaitForExit(5000);
            Note($"採点({seed}): 終わり方 {p.ExitCode} {said.Trim()} {bad.Trim()}");
            // 終わったばかりのランは、AIとの見比べ表も自動で作る(ロビーに戻ってから、裏で)
            if (Viewer._autoTable && (bool?)o["over"] == true && p.ExitCode == 0)
                try { DirectoryInfo? made = new DirectoryInfo(Path.Combine(_home, "runs")).GetDirectories().Where(d => d.Name.All(char.IsDigit)).OrderByDescending(d => long.Parse(d.Name)).FirstOrDefault(); if (made != null) TableMaker.Fresh = long.Parse(made.Name); } catch { }
        }
    }
}
