// 6일차: 출시 빌드에 개발용 직접 호출 코드·API 키가 들어가지 않게 막는 빌드 가드 (Docs/day6-plan.md 3장).
// 빌드를 시작할 때(IPreprocessBuildWithReport) 아래 중 하나라도 걸리면 BuildFailedException으로 빌드를 멈춤:
//   1. Development Build가 아닌데 ANTHROPIC_DIRECT_CLIENT 또는 MESHY_DIRECT_CLIENT 심볼이 켜져 있음
//   2. Assets/StreamingAssets 또는 Resources 폴더 안 파일에 "sk-ant-" / "ANTHROPIC_API_KEY" / "MESHY_API_KEY" 글자가 있음
//   3. Assets 아래에 .env 또는 *.local.json 파일이 있음
// 메뉴 Tools/Dev Build:
//   - 폰 개발 빌드 설정 / 출시 설정: Android 심볼과 Development Build를 한 번에 바꿈
//   - 빌드 가드 점검 (출시 빌드 가정): 빌드 없이 지금 설정으로 검사만
//   - 빌드 가드 자체 시험: Temp에 일부러 걸리는 가짜 폴더를 만들어 각 검사가 걸리는지 확인 (Assets는 건드리지 않음)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MyLittleAngel.Creation.EditorTools
{
    public class DevKeyBuildGuard : IPreprocessBuildWithReport
    {
        public const string AnthropicSymbol = "ANTHROPIC_DIRECT_CLIENT";
        public const string MeshySymbol = "MESHY_DIRECT_CLIENT";
        public static readonly string[] DevSymbols = { MeshySymbol, AnthropicSymbol };

        /// <summary>StreamingAssets·Resources 안에 있으면 안 되는 글자 (키 앞말, 키 이름)</summary>
        public static readonly string[] SecretMarkers = { "sk-ant-", "ANTHROPIC_API_KEY", "MESHY_API_KEY" };

        public int callbackOrder => -1000; // 다른 빌드 처리보다 먼저

        public void OnPreprocessBuild(BuildReport report)
        {
            var s = report.summary;
            bool development = (s.options & BuildOptions.Development) != 0;
            var defines = ActiveDefines(s.platform, out var sources);
            var problems = Check(development, defines, Application.dataPath);
            if (problems.Count == 0)
            {
                var on = DevSymbols.Where(defines.Contains).ToList();
                Debug.Log($"[BuildGuard] 통과: {(development ? "Development Build" : "출시 빌드")}, " +
                          $"개발 심볼 [{string.Join(", ", on)}] ({sources})");
                return;
            }
            var msg = $"[BuildGuard] 빌드 중단 ({(development ? "Development Build" : "출시 빌드")}, 심볼 출처: {sources}):\n- " +
                      string.Join("\n- ", problems);
            Debug.LogError(msg);
            throw new BuildFailedException(msg);
        }

        // =====================================================================
        // 검사 (빌드·메뉴·자체 시험이 같이 씀)
        // =====================================================================

        /// <param name="assetsRoot">Assets 폴더의 전체 경로 (자체 시험은 Temp 안 가짜 폴더)</param>
        public static List<string> Check(bool development, ICollection<string> defines, string assetsRoot)
        {
            var problems = new List<string>();

            // 1. 출시 빌드에 개발 심볼
            if (!development)
                foreach (var sym in DevSymbols.Where(defines.Contains))
                    problems.Add($"출시 빌드(Development Build 꺼짐)인데 {sym} 심볼이 켜져 있음 → Tools/Dev Build/출시 설정 (심볼 끄기)");

            if (!Directory.Exists(assetsRoot)) return problems;
            var all = Directory.GetFiles(assetsRoot, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // 3. Assets 아래 키 파일
            foreach (var f in all)
            {
                var name = Path.GetFileName(f);
                if (name.Equals(".env", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".local.json", StringComparison.OrdinalIgnoreCase))
                    problems.Add($"Assets 아래에 키 파일이 있음: {Rel(assetsRoot, f)} (프로젝트 루트나 기기 저장소로 옮기기)");
            }

            // 2. APK에 그대로 들어가는 폴더 안의 키 글자
            foreach (var f in all.Where(f => InPackedFolder(assetsRoot, f)))
            {
                var hit = FindMarker(f);
                if (hit != null)
                    problems.Add($"APK에 들어가는 폴더에 \"{hit}\" 글자가 있음: {Rel(assetsRoot, f)}");
            }
            return problems;
        }

        /// <summary>Assets/StreamingAssets 아래이거나, 경로 중간에 Resources 폴더가 있음</summary>
        static bool InPackedFolder(string assetsRoot, string file)
        {
            var parts = Rel(assetsRoot, file).Split('/');
            if (parts.Length > 1 && parts[0].Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < parts.Length - 1; i++)
                if (parts[i].Equals("Resources", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>파일 바이트에서 표시 글자를 찾음 (큰 GLB도 1MB씩 나눠 읽음)</summary>
        static string FindMarker(string path)
        {
            var markers = SecretMarkers.Select(m => (m, bytes: Encoding.ASCII.GetBytes(m))).ToArray();
            int overlap = markers.Max(m => m.bytes.Length) - 1;
            var buf = new byte[(1 << 20) + overlap];
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                int carry = 0;
                while (true)
                {
                    int n = fs.Read(buf, carry, buf.Length - carry);
                    if (n <= 0) break;
                    int len = carry + n;
                    foreach (var (m, bytes) in markers)
                        if (IndexOf(buf, len, bytes) >= 0) return m;
                    carry = Math.Min(overlap, len);
                    Buffer.BlockCopy(buf, len - carry, buf, 0, carry);
                }
            }
            catch (IOException e)
            {
                return $"(읽기 실패: {e.Message})";
            }
            return null;
        }

        static int IndexOf(byte[] hay, int len, byte[] needle)
        {
            for (int i = 0; i <= len - needle.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        static string Rel(string root, string file) =>
            Path.GetFullPath(file).Substring(Path.GetFullPath(root).TrimEnd('\\', '/').Length).TrimStart('\\', '/').Replace('\\', '/');

        // =====================================================================
        // 심볼 읽기: Player Settings + (있으면) 활성 Build Profile의 심볼
        // =====================================================================

        public static HashSet<string> ActiveDefines(BuildTarget target, out string sources)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var group = BuildPipeline.GetBuildTargetGroup(target);
            var named = NamedBuildTarget.FromBuildTargetGroup(group);
            foreach (var d in Split(PlayerSettings.GetScriptingDefineSymbols(named))) set.Add(d);
            sources = $"Player Settings {named.TargetName}";
            var profile = ActiveProfileDefines(out var profileName);
            if (profile != null)
            {
                foreach (var d in profile) set.Add(d);
                sources += $" + Build Profile {profileName}";
            }
            return set;
        }

        static IEnumerable<string> Split(string s) =>
            (s ?? "").Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim());

        /// <summary>Unity 6 Build Profile의 scriptingDefines (API가 버전마다 달라서 리플렉션으로 읽음. 없으면 null)</summary>
        static string[] ActiveProfileDefines(out string name)
        {
            name = null;
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("UnityEditor.Build.Profile.BuildProfile", false))
                    .FirstOrDefault(t => t != null);
                var get = type?.GetMethod("GetActiveBuildProfile", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                var profile = get?.Invoke(null, null) as UnityEngine.Object;
                if (profile == null) return null;
                name = profile.name;
                return type.GetProperty("scriptingDefines")?.GetValue(profile) as string[];
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[BuildGuard] Build Profile 심볼을 읽지 못함 (Player Settings만 검사): {e.Message}");
                return null;
            }
        }

        // =====================================================================
        // 메뉴
        // =====================================================================

        const string MenuRoot = "Tools/Dev Build/";

        [MenuItem(MenuRoot + "폰 개발 빌드 설정 (심볼 켜기 + Development Build)", false, 1)]
        static void UseDevSettings()
        {
            if (!EditorUtility.DisplayDialog("폰 개발 빌드 설정",
                    $"Android Scripting Define Symbols에 {MeshySymbol}, {AnthropicSymbol}를 넣고 Development Build를 켭니다.\n\n" +
                    "이 설정으로 만든 APK는 기기의 meshy.local.json, anthropic.local.json 키 파일로 유료 호출을 합니다.\n" +
                    "출시 빌드 전에는 '출시 설정 (심볼 끄기)'를 누르세요. 잊어도 빌드 가드가 출시 빌드를 막습니다.",
                    "설정", "취소")) return;
            SetAndroidSymbols(true);
            EditorUserBuildSettings.development = true;
            Debug.Log($"[BuildGuard] 폰 개발 빌드 설정: Android 심볼 [{PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android)}], Development Build 켬");
        }

        [MenuItem(MenuRoot + "출시 설정 (심볼 끄기)", false, 2)]
        static void UseReleaseSettings()
        {
            SetAndroidSymbols(false);
            Debug.Log($"[BuildGuard] 출시 설정: Android 심볼 [{PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android)}] " +
                      $"(Development Build는 {(EditorUserBuildSettings.development ? "켜져 있음 — 출시 빌드면 Build Settings에서 끄기" : "꺼져 있음")})");
        }

        static void SetAndroidSymbols(bool on)
        {
            var list = Split(PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android)).Where(d => !DevSymbols.Contains(d)).ToList();
            if (on) list.AddRange(DevSymbols);
            PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, string.Join(";", list));
        }

        [MenuItem(MenuRoot + "빌드 가드 점검 (지금 설정, 출시 빌드 가정)", false, 20)]
        static void CheckNow()
        {
            var defines = ActiveDefines(BuildTarget.Android, out var sources);
            var asRelease = Check(false, defines, Application.dataPath);
            var asDev = Check(true, defines, Application.dataPath);
            var sb = new StringBuilder();
            sb.AppendLine($"[BuildGuard] 점검 (빌드 안 함). 심볼 출처: {sources}");
            sb.AppendLine($"  Android 개발 심볼: [{string.Join(", ", DevSymbols.Where(defines.Contains))}], 지금 Development Build: {(EditorUserBuildSettings.development ? "켬" : "끔")}");
            sb.AppendLine($"  출시 빌드라면: {(asRelease.Count == 0 ? "통과" : "중단")}");
            foreach (var p in asRelease) sb.AppendLine("    - " + p);
            sb.AppendLine($"  개발 빌드라면: {(asDev.Count == 0 ? "통과" : "중단")}");
            foreach (var p in asDev) sb.AppendLine("    - " + p);
            if (asRelease.Count > 0) Debug.LogWarning(sb.ToString());
            else Debug.Log(sb.ToString());
        }

        [MenuItem(MenuRoot + "빌드 가드 자체 시험 (Temp에 일부러 걸리는 파일)", false, 21)]
        static void SelfTest()
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BuildGuardSelfTest"));
            var fakeAssets = Path.Combine(root, "Assets");
            if (Directory.Exists(root)) Directory.Delete(root, true); // 이 시험이 만든 Temp 폴더만 지움
            var results = new List<(bool ok, string line)>();

            void Write(string rel, string text)
            {
                var p = Path.Combine(fakeAssets, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllText(p, text);
            }

            void Expect(string what, bool development, string[] defines, int expected, string mustContain = null)
            {
                var problems = Check(development, defines, fakeAssets);
                bool ok = problems.Count == expected && (mustContain == null || problems.Any(p => p.Contains(mustContain)));
                results.Add((ok, $"{what}: 문제 {problems.Count}개 (기대 {expected}){(problems.Count > 0 ? " — " + string.Join(" | ", problems) : "")}"));
            }

            var none = Array.Empty<string>();
            var both = new[] { "SOME_OTHER", MeshySymbol, AnthropicSymbol };

            // 깨끗한 폴더 (키 글자 없는 StreamingAssets·Resources 파일)
            Write("StreamingAssets/SampleDog.glb", "glTF binary placeholder");
            Write("XR/Resources/Settings.asset", "%YAML 1.1 placeholder");
            Write("Scripts/KeyReader.cs", "const string KeyName = \"ANTHROPIC_API_KEY\"; // 스크립트 폴더는 검사 대상 아님");
            Expect("깨끗함 + 출시 + 심볼 없음", false, none, 0);
            Expect("깨끗함 + 개발 빌드 + 심볼 2개", true, both, 0);
            Expect("깨끗함 + 출시 + 심볼 2개", false, both, 2, AnthropicSymbol);
            Expect("깨끗함 + 출시 + Anthropic 심볼만", false, new[] { AnthropicSymbol }, 1, AnthropicSymbol);

            // 일부러 걸리는 파일
            Write("StreamingAssets/leak.txt", "key=sk-ant-TEST-NOT-A-REAL-KEY");
            Expect("StreamingAssets에 sk-ant-", true, both, 1, "sk-ant-");
            Write("Art/Resources/config.json", "{\"ANTHROPIC_API_KEY\":\"x\"}");
            Expect("+ Resources에 ANTHROPIC_API_KEY", true, both, 2, "ANTHROPIC_API_KEY");
            Write(".env", "ANTHROPIC_API_KEY=x");
            Expect("+ Assets/.env", true, both, 3, ".env");
            Write("Keys/anthropic.local.json", "{}");
            Expect("+ Assets/Keys/anthropic.local.json", true, both, 4, "anthropic.local.json");
            Expect("모두 + 출시 + 심볼 2개", false, both, 6);

            Directory.Delete(root, true);
            int pass = results.Count(r => r.ok);
            var sb = new StringBuilder($"[BuildGuard] 자체 시험: {pass}/{results.Count} 통과\n");
            foreach (var (ok, line) in results) sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {line}");
            if (pass == results.Count) Debug.Log(sb.ToString());
            else Debug.LogError(sb.ToString());
        }
    }
}
