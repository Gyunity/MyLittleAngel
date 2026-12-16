// 6일차: AI 꼬리 판단 정확도 시험 (메뉴 Tools → Tail Check Test).
// 지금까지 만든 멀티뷰 이미지(persistentDataPath/dogs/*/preview)를 정답표(Docs/tail-check-answers.csv)와 비교.
// 유료 호출: '실행' → "N세트, 예상 비용 약 $X" 확인 창에서 '호출'을 눌러야만 요청함. 창을 열거나 목록을 읽는 것은 무료.
// 결과: Logs/tail-check/{시각}_{모델}_{프롬프트}.csv, .md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MyLittleAngel.Creation.EditorTools
{
    public class TailCheckTestWindow : EditorWindow
    {
        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string AnswersPath => Path.Combine(ProjectRoot, "Docs", "tail-check-answers.csv");
        static string ResultsDir => Path.Combine(ProjectRoot, "Logs", "tail-check");
        static string DogsDir => Path.Combine(Application.persistentDataPath, "dogs");
        static readonly string[] Header = { "set", "dog", "prompt", "answer", "note", "images" };

        class Row
        {
            public string Set, Dog, Prompt, AnswerText, Note;
            public List<string> Images = new();   // 정답표에 적힌 경로 (persistentDataPath 기준 또는 절대 경로)
            public bool InCsv, Found, Selected = true;
            public bool? Answer => ParseAnswer(AnswerText);
            // 결과
            public bool? Ai;
            public string Reason, Error;
            public TailCheckOutcome Outcome;
            public bool? Correct => Answer.HasValue && Ai.HasValue ? Answer == Ai : null;
        }

        readonly List<Row> rows = new();
        readonly Dictionary<string, Texture2D> thumbs = new();
        Vector2 scroll;
        string status;
        CancellationTokenSource cts;
        bool running;
        string lastResultFile;

        [MenuItem("Tools/Tail Check Test")]
        static void Open() => GetWindow<TailCheckTestWindow>("Tail Check Test").Reload();

        void OnEnable() { if (rows.Count == 0) Reload(); }

        void OnDisable()
        {
            cts?.Cancel();
            foreach (var t in thumbs.Values) if (t) DestroyImmediate(t);
            thumbs.Clear();
        }

        // ---------- 목록 ----------

        void Reload()
        {
            rows.Clear();
            foreach (var r in ReadCsv(AnswersPath)) { r.InCsv = true; rows.Add(r); }
            foreach (var s in ScanSets())
            {
                var r = rows.FirstOrDefault(x => x.Set == s.Set);
                if (r == null) rows.Add(s);
                else if (r.Images.Count == 0) r.Images = s.Images;
            }
            foreach (var r in rows) r.Found = r.Images.Count > 0 && r.Images.All(p => File.Exists(Resolve(p)));
            int noAnswer = rows.Count(r => r.InCsv && !r.Answer.HasValue);
            status = $"{rows.Count}세트 (정답표 {rows.Count(r => r.InCsv)}, 정답 비어 있음 {noAnswer}, 정답표에 없음 {rows.Count(r => !r.InCsv)})";
            Repaint();
        }

        /// <summary>persistentDataPath/dogs/{id}/preview/의 view_n 이미지. 꼬리 자동 수정본(fix_view_n)이 있으면 {id}/fix 세트로 따로.
        /// job.json의 previewImages는 보여 줄 쪽만 적으므로 폴더를 직접 봄</summary>
        static IEnumerable<Row> ScanSets()
        {
            if (!Directory.Exists(DogsDir)) yield break;
            foreach (var dir in Directory.GetDirectories(DogsDir).OrderBy(d => d))
            {
                var jobPath = Path.Combine(dir, "job.json");
                var previewDir = Path.Combine(dir, "preview");
                if (!File.Exists(jobPath) || !Directory.Exists(previewDir)) continue;
                string version = "";
                try { version = (string)JObject.Parse(File.ReadAllText(jobPath))["promptVersion"] ?? ""; } catch { /* 버전 모름 */ }
                var id = Path.GetFileName(dir);
                var files = Directory.GetFiles(previewDir).Select(Path.GetFileName)
                    .Where(n => n.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(n => n, StringComparer.Ordinal).ToList();
                var fixPrefix = DogCreationPipeline.FixPreviewPrefix;
                var orig = files.Where(n => n.StartsWith("view_")).ToList();
                var fix = files.Where(n => n.StartsWith(fixPrefix + "view_")).ToList();
                if (orig.Count > 0)
                    yield return new Row { Set = id, Prompt = version, Images = orig.Select(n => $"dogs/{id}/preview/{n}").ToList() };
                if (fix.Count > 0)
                    yield return new Row { Set = id + "/fix", Prompt = version + "+tail-fur-fix", Images = fix.Select(n => $"dogs/{id}/preview/{n}").ToList() };
            }
        }

        static string Resolve(string p) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Application.persistentDataPath, p));

        static bool? ParseAnswer(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            return s switch
            {
                "닿음" or "예" or "yes" or "y" or "true" or "1" or "o" => true,
                "안닿음" or "아니오" or "no" or "n" or "false" or "0" or "x" => false,
                _ => null,
            };
        }

        static string AnswerLabel(bool? v) => v == null ? "-" : v.Value ? "닿음" : "안 닿음";

        // ---------- 화면 ----------

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                $"모델 {ClaudeTailContactChecker.Model} · 프롬프트 {ClaudeTailContactChecker.PromptVersion} · " +
                $"입력 ${ClaudeTailContactChecker.InputUsdPerMTok}/1M, 출력 ${ClaudeTailContactChecker.OutputUsdPerMTok}/1M\n" +
                $"정답표: Docs/tail-check-answers.csv (answer 칸에 닿음 / 안 닿음)\n이미지: {DogsDir}\n" +
                "'실행'은 유료 호출입니다. 확인 창에서 '호출'을 눌러야만 요청합니다.", MessageType.Info);

            bool keyOk = ClaudeTailContactChecker.TryGetKey(out _, out var keyError);
            if (!keyOk) EditorGUILayout.HelpBox(keyError, MessageType.Warning);

            using (new EditorGUI.DisabledScope(running))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("정답표 다시 읽기")) Reload();
                if (GUILayout.Button("정답표 열기")) { if (File.Exists(AnswersPath)) EditorUtility.OpenWithDefaultApp(AnswersPath); }
                using (new EditorGUI.DisabledScope(!rows.Any(r => !r.InCsv)))
                    if (GUILayout.Button("정답표에 없는 세트 추가")) AppendMissing();
            }
            using (new EditorGUI.DisabledScope(running))
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("선택:", GUILayout.Width(40));
                if (GUILayout.Button("전체")) rows.ForEach(r => r.Selected = r.Found);
                if (GUILayout.Button("정답 있는 것만")) rows.ForEach(r => r.Selected = r.Found && r.Answer.HasValue);
                if (GUILayout.Button("없음")) rows.ForEach(r => r.Selected = false);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                var picked = rows.Where(r => r.Selected && r.Found).ToList();
                using (new EditorGUI.DisabledScope(running || picked.Count == 0 || !keyOk))
                    if (GUILayout.Button($"실행 (유료, {picked.Count}세트)", GUILayout.Height(28))) Run(picked);
                using (new EditorGUI.DisabledScope(!running))
                    if (GUILayout.Button("중지", GUILayout.Width(60), GUILayout.Height(28))) cts?.Cancel();
                using (new EditorGUI.DisabledScope(lastResultFile == null))
                    if (GUILayout.Button("결과 폴더", GUILayout.Width(80), GUILayout.Height(28))) EditorUtility.RevealInFinder(lastResultFile);
            }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            DrawSummary();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var r in rows) DrawRow(r);
            EditorGUILayout.EndScrollView();
        }

        void DrawSummary()
        {
            var done = rows.Where(r => r.Ai.HasValue || r.Error != null).ToList();
            if (done.Count == 0) return;
            var scored = done.Where(r => r.Correct.HasValue).ToList();
            int ok = scored.Count(r => r.Correct == true);
            int miss = scored.Count(r => r.Answer == true && r.Ai == false);
            int falseAlarm = scored.Count(r => r.Answer == false && r.Ai == true);
            double cost = done.Where(r => r.Outcome != null).Sum(r => r.Outcome.CostUsd);
            var acc = scored.Count > 0 ? $"{ok}/{scored.Count} = {100.0 * ok / scored.Count:0}%" : "정답 있는 세트 없음";
            EditorGUILayout.HelpBox(
                $"정확도 {acc} · 놓침(닿음인데 안 닿음) {miss} · 헛경보(안 닿음인데 닿음) {falseAlarm} · 오류 {done.Count(r => r.Error != null)} · 실제 비용 ${cost:0.0000}",
                MessageType.None);
        }

        void DrawRow(Row r)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(running || !r.Found))
                        r.Selected = EditorGUILayout.Toggle(r.Selected && r.Found, GUILayout.Width(16));
                    GUILayout.Label($"{r.Set}  {r.Dog}  {r.Prompt}", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    if (!r.InCsv) GUILayout.Label("정답표에 없음", EditorStyles.miniLabel);
                    if (!r.Found) GUILayout.Label("이미지 없음", EditorStyles.miniLabel);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    foreach (var p in r.Images.Take(4))
                    {
                        var t = Thumb(Resolve(p));
                        if (t) GUILayout.Label(t, GUILayout.Width(72), GUILayout.Height(72));
                    }
                    using (new EditorGUILayout.VerticalScope())
                    {
                        GUILayout.Label($"정답: {AnswerLabel(r.Answer)}{(string.IsNullOrEmpty(r.Note) ? "" : "   메모: " + r.Note)}", EditorStyles.wordWrappedLabel);
                        if (r.Error != null)
                            GUILayout.Label($"오류: {r.Error}", EditorStyles.wordWrappedLabel);
                        else if (r.Ai.HasValue)
                        {
                            var mark = r.Correct == null ? "(정답 없음)" : r.Correct.Value ? "맞음" : "틀림";
                            GUILayout.Label($"AI: {AnswerLabel(r.Ai)} → {mark}", EditorStyles.boldLabel);
                            GUILayout.Label($"이유: {r.Reason}", EditorStyles.wordWrappedLabel);
                            if (r.Outcome != null)
                                GUILayout.Label($"토큰 입력 {r.Outcome.InputTokens} / 출력 {r.Outcome.OutputTokens} · ${r.Outcome.CostUsd:0.00000} · {r.Outcome.Seconds:0.0}s", EditorStyles.miniLabel);
                        }
                    }
                }
            }
        }

        Texture2D Thumb(string path)
        {
            if (thumbs.TryGetValue(path, out var t)) return t;
            t = null;
            if (File.Exists(path))
            {
                t = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                if (!t.LoadImage(File.ReadAllBytes(path))) { DestroyImmediate(t); t = null; }
            }
            thumbs[path] = t;
            return t;
        }

        // ---------- 실행 (유료) ----------

        async void Run(List<Row> picked)
        {
            // 예상 비용 (호출 없음)
            double est = 0;
            long estIn = 0, estOut = 0;
            foreach (var r in picked)
            {
                est += ClaudeTailContactChecker.EstimateCost(r.Images.Select(Resolve).ToList(), out var i, out var o);
                estIn += i;
                estOut += o;
            }
            var msg = $"{picked.Count}세트, 예상 비용 약 ${est:0.000}\n\n" +
                      $"모델 {ClaudeTailContactChecker.Model}, 세트마다 1회 호출 (자동 재시도 없음).\n" +
                      $"예상 토큰: 입력 약 {estIn:N0} (이미지 ⌈w/28⌉×⌈h/28⌉ + 텍스트 {ClaudeTailContactChecker.EstTextTokens}/회), " +
                      $"출력 최대 약 {estOut:N0} ({ClaudeTailContactChecker.EstOutputTokens}/회로 넉넉히 잡음).\n" +
                      "실제 비용은 응답의 usage로 결과에 적습니다.";
            if (!EditorUtility.DisplayDialog("꼬리 판단 시험 (유료 호출)", msg, "호출", "취소")) return;

            running = true;
            cts = new CancellationTokenSource();
            var checker = new ClaudeTailContactChecker();
            var started = DateTime.Now;
            foreach (var r in rows) { r.Ai = null; r.Reason = r.Error = null; r.Outcome = null; }
            try
            {
                for (int i = 0; i < picked.Count; i++)
                {
                    if (cts.IsCancellationRequested) break;
                    var r = picked[i];
                    status = $"판단 중 {i + 1}/{picked.Count}: {r.Set}";
                    Repaint();
                    try
                    {
                        var o = await checker.CheckDetailedAsync(r.Images.Select(Resolve).ToList(), cts.Token);
                        r.Outcome = o;
                        r.Ai = o.Result.Touching;
                        r.Reason = o.Result.Reason;
                    }
                    catch (OperationCanceledException) { r.Error = "중지함"; break; }
                    catch (Exception e) { r.Error = e.Message; Debug.LogWarning($"[TailCheck] {r.Set}: {e.Message}"); }
                    Repaint();
                }
            }
            finally
            {
                running = false;
                var done = rows.Where(r => r.Ai.HasValue || r.Error != null).ToList();
                if (done.Count > 0)
                {
                    lastResultFile = SaveResults(done, started);
                    status = $"끝. 결과 저장: {lastResultFile}";
                    Debug.Log($"[TailCheck] 결과 저장: {lastResultFile}");
                }
                else status = "중지함 (호출 없음)";
                Repaint();
            }
        }

        // ---------- 파일 ----------

        static List<Row> ReadCsv(string path)
        {
            var list = new List<Row>();
            if (!File.Exists(path)) return list;
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0) return list;
            var head = ParseCsvLine(lines[0].TrimStart('﻿')).Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Col(string n) => head.IndexOf(n);
            string Get(List<string> f, string n) { int i = Col(n); return i >= 0 && i < f.Count ? f[i].Trim() : ""; }
            foreach (var line in lines.Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#")) continue;
                var f = ParseCsvLine(line);
                var set = Get(f, "set");
                if (set.Length == 0) continue;
                list.Add(new Row
                {
                    Set = set,
                    Dog = Get(f, "dog"),
                    Prompt = Get(f, "prompt"),
                    AnswerText = Get(f, "answer"),
                    Note = Get(f, "note"),
                    Images = Get(f, "images").Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList(),
                });
            }
            return list;
        }

        static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (c == '"') q = false;
                    else sb.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            fields.Add(sb.ToString());
            return fields;
        }

        static string Csv(string s)
        {
            s ??= "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>정답표에 없는 세트를 빈 정답으로 뒤에 덧붙임 (기존 줄은 그대로)</summary>
        void AppendMissing()
        {
            var missing = rows.Where(r => !r.InCsv).ToList();
            var sb = new StringBuilder();
            if (!File.Exists(AnswersPath)) sb.AppendLine(string.Join(",", Header));
            foreach (var r in missing)
                sb.AppendLine(string.Join(",", new[] { r.Set, r.Dog, r.Prompt, "", "", string.Join(";", r.Images) }.Select(Csv)));
            File.AppendAllText(AnswersPath, sb.ToString(), new UTF8Encoding(!File.Exists(AnswersPath)));
            Reload();
        }

        static string SaveResults(List<Row> done, DateTime started)
        {
            Directory.CreateDirectory(ResultsDir);
            var name = $"{started:yyyyMMdd-HHmmss}_{ClaudeTailContactChecker.Model}_{ClaudeTailContactChecker.PromptVersion}";
            var csvPath = Path.Combine(ResultsDir, name + ".csv");
            var mdPath = Path.Combine(ResultsDir, name + ".md");

            var csv = new StringBuilder();
            csv.AppendLine("set,dog,prompt,answer,ai,correct,reason,error,input_tokens,output_tokens,cost_usd,seconds");
            foreach (var r in done)
                csv.AppendLine(string.Join(",", new[]
                {
                    r.Set, r.Dog, r.Prompt, AnswerLabel(r.Answer), r.Ai.HasValue ? AnswerLabel(r.Ai) : "",
                    r.Correct == null ? "" : r.Correct.Value ? "맞음" : "틀림", r.Reason, r.Error,
                    r.Outcome?.InputTokens.ToString() ?? "", r.Outcome?.OutputTokens.ToString() ?? "",
                    r.Outcome != null ? r.Outcome.CostUsd.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) : "",
                    r.Outcome != null ? r.Outcome.Seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "",
                }.Select(Csv)));
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true)); // BOM: 엑셀에서 한글이 깨지지 않게

            var scored = done.Where(r => r.Correct.HasValue).ToList();
            int ok = scored.Count(r => r.Correct == true);
            var md = new StringBuilder();
            md.AppendLine($"# 꼬리 판단 시험 {started:yyyy-MM-dd HH:mm}");
            md.AppendLine();
            md.AppendLine($"- 모델 `{ClaudeTailContactChecker.Model}`, effort {ClaudeTailContactChecker.Effort}, 프롬프트 {ClaudeTailContactChecker.PromptVersion} (원문 Docs/day6-plan.md)");
            md.AppendLine($"- 정확도: {(scored.Count > 0 ? $"{ok}/{scored.Count} = {100.0 * ok / scored.Count:0}%" : "정답 있는 세트 없음")}");
            md.AppendLine($"- 놓침(닿음인데 안 닿음) {scored.Count(r => r.Answer == true && r.Ai == false)}, 헛경보(안 닿음인데 닿음) {scored.Count(r => r.Answer == false && r.Ai == true)}, 오류 {done.Count(r => r.Error != null)}");
            md.AppendLine($"- 실제 비용 ${done.Where(r => r.Outcome != null).Sum(r => r.Outcome.CostUsd):0.0000} (입력 {done.Sum(r => r.Outcome?.InputTokens ?? 0):N0}, 출력 {done.Sum(r => r.Outcome?.OutputTokens ?? 0):N0} 토큰)");
            md.AppendLine();
            md.AppendLine("| 세트 | 강아지 | 프롬프트 | 정답 | AI | 맞음/틀림 | 이유 |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var r in done)
            {
                var mark = r.Error != null ? "오류" : r.Correct == null ? "-" : r.Correct.Value ? "맞음" : "**틀림**";
                var why = (r.Error ?? r.Reason ?? "").Replace("|", "/");
                md.AppendLine($"| {r.Set} | {r.Dog} | {r.Prompt} | {AnswerLabel(r.Answer)} | {AnswerLabel(r.Ai)} | {mark} | {why} |");
            }
            File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));
            return mdPath;
        }
    }
}
