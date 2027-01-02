using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace CoachTest
{
    /// <summary>
    /// リプレイMOD(SpireReplay)が一緒に入っている時の橋渡し。入っていなければ何もしない。
    /// - ロビーの入口を1つにまとめる(リプレイMODのボタンは隠して、こちらの画面から開く)
    /// - ふり返りで見ている戦闘を、リプレイMODの練習で、そのターンから始める
    /// リプレイMOD側は変えずに、名前で探して呼ぶだけ。
    /// </summary>
    internal static class ReplayLink
    {
        private static MethodInfo? _launch;
        private static bool _looked;
        private static readonly Dictionary<string, Task<Dictionary<int, string>>> Found = new();

        public static bool Here
        {
            get
            {
                if (_looked) return _launch != null;
                _looked = true;
                try
                {
                    Type? t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SpireReplay")?.GetType("SpirePractice.Practice");
                    _launch = t?.GetMethod("Launch", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    ParameterInfo[] p = _launch?.GetParameters() ?? Array.Empty<ParameterInfo>();
                    if (p.Length != 3 || p[0].ParameterType != typeof(string) || p[1].ParameterType != typeof(bool) || p[2].ParameterType != typeof(int)) _launch = null;
                }
                catch { _launch = null; }
                return _launch != null;
            }
        }

        /// <summary>リプレイMODがロビーに出しているボタン</summary>
        public static Button? Entrance(Node menu, Button mine) => !Here ? null : menu.GetChildren().OfType<Button>().FirstOrDefault(b => b != mine && b.Text is "リプレイビューア" or "Replay Viewer");

        /// <summary>そのラン(開始時刻)の、階 → 記録ファイル。探すのは裏でやり、見つかるまでは空を返す。done は見つけ終わった時に1回</summary>
        public static Dictionary<int, string> Files(long start, Action done)
        {
            string key = start.ToString();
            if (!Here) return new();
            if (!Found.TryGetValue(key, out Task<Dictionary<int, string>>? t))
            {
                string dir = ProjectSettings.GlobalizePath("user://spire_practice/library");
                Found[key] = t = Task.Run(() => Search(dir, start));
                t.ContinueWith(_ => Callable.From(done).CallDeferred());
            }
            return t.IsCompletedSuccessfully ? t.Result : new();
        }

        /// <summary>戦闘の記録か(休憩所などの記録もあるため)。Files で見つけた物だけ分かる</summary>
        public static bool IsFight(string file) { lock (Fights) return Fights.Contains(file); }
        private static readonly HashSet<string> Fights = new();

        /// <summary>新しいランを遊んだ後のために、覚えた分を忘れる</summary>
        public static void Forget() => Found.Clear();

        private static Dictionary<int, string> Search(string dir, long start)
        {
            Dictionary<int, string> o = new();
            if (!Directory.Exists(dir)) return o;
            DateTime from = DateTimeOffset.FromUnixTimeSeconds(start).UtcDateTime.AddMinutes(-5);
            // 名前の頭が記録した日時(UTC)。ランは何日もまたぐことがあるので、その後の14日分から、開始時刻が同じ物だけを使う
            foreach (string f in Directory.EnumerateFiles(dir, "*.stspuzzle").OrderBy(x => x, StringComparer.Ordinal))
            {
                string n = Path.GetFileName(f);
                if (n.Length < 15 || !DateTime.TryParseExact(n[..15], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out DateTime at) || at < from || at > from.AddDays(14)) continue;
                try
                {
                    using JsonDocument d = JsonDocument.Parse(File.ReadAllBytes(f));
                    JsonElement s = d.RootElement.GetProperty("start");
                    if (s.GetProperty("start_time").GetInt64() != start) continue;
                    bool fight = d.RootElement.TryGetProperty("encounter", out JsonElement e) && e.ValueKind == JsonValueKind.String;
                    // ランの最初の部屋の記録には map_point_history が無い
                    int floor = 1 + (s.TryGetProperty("map_point_history", out JsonElement h) && h.ValueKind == JsonValueKind.Array ? h.EnumerateArray().Sum(a => a.GetArrayLength()) : 0);
                    if (fight) lock (Fights) Fights.Add(f);
                    // 同じ階に2つある時は新しい方。ただし、戦闘の記録を、戦闘でない部屋の記録で消さない
                    if (fight || !o.ContainsKey(floor)) o[floor] = f;
                }
                catch { }
            }
            return o;
        }

        /// <summary>練習を始める(リプレイMODが、別の窓でゲームを立ち上げる)。返り値は失敗の理由か null</summary>
        public static string? Practice(string file, int turn, bool shuffle, bool ai, bool table = false)
        {
            try
            {
                System.Environment.SetEnvironmentVariable(AutoPlay.Env, table ? "table" : ai ? "1" : "0");      // 立ち上がる練習の窓に引きつがれる
                _launch!.Invoke(null, new object[] { file, shuffle, turn });
                return null;
            }
            catch (Exception e) { return (e.InnerException ?? e).Message; }
            finally { System.Environment.SetEnvironmentVariable(AutoPlay.Env, null); }
        }
    }
}
