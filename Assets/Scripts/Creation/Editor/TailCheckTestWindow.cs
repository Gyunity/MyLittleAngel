// 6일차: AI 꼬리 판단 정확도 시험 (메뉴 Tools → Tail Check Test).
// 지금까지 만든 멀티뷰 이미지(persistentDataPath/dogs/*/preview)를 정답표(Docs/tail-check-answers.csv)와 비교.
// 유료 호출: '실행' → "N세트, 예상 비용 약 $X" 확인 창에서 '호출'을 눌러야만 요청함. 창을 열거나 목록을 읽는 것은 무료.
// 결과: Logs/tail-check/{시각}_{모델}_{프롬프트}.csv, .md
// 정답 고르기(무료): 세트마다 [닿음] [안 닿음] [비우기] → 정답표 answer 칸에 바로 저장. 썸네일을 누르면 창 위쪽에 크게 보기 (←/→ 이전·다음)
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
        Row viewing;  // 크게 보기 중인 세트 (null이면 닫힘)
        string promptVersion = ClaudeTailContactChecker.DefaultPromptVersion;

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
            var viewingSet = viewing?.Set;
            rows.Clear();
            foreach (var r in ReadCsv(AnswersPath)) { r.InCsv = true; rows.Add(r); }
            foreach (var s in ScanSets())
            {
                var r = rows.FirstOrDefault(x => x.Set == s.Set);
                if (r == null) rows.Add(s);
                else if (r.Images.Count == 0) r.Images = s.Images;
            }
            foreach (var r in rows) r.Found = r.Images.Count > 0 && r.Images.All(p => File.Exists(Resolve(p)));
            viewing = rows.FirstOrDefault(r => r.Set == viewingSet && r.Found);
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
                $"모델 {ClaudeTailContactChecker.Model} · 프롬프트 {promptVersion} · " +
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

            using (new EditorGUI.DisabledScope(running))
            {
                var versions = ClaudeTailContactChecker.PromptVersions;
                int vi = Mathf.Max(0, Array.IndexOf(versions, promptVersion));
                vi = EditorGUILayout.Popup("판단 프롬프트", vi, versions);
                promptVersion = versions[vi];
                if (promptVersion == ClaudeTailContactChecker.PromptV2)
                    EditorGUILayout.LabelField("tc-v2: 옆 이미지로만 판단, 정면·뒤 겹침은 닿음 아님, 틈이 확실하지 않으면 닿음. 가로가 제일 넓은 이미지에 side view 이름표", EditorStyles.wordWrappedMiniLabel);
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
            DrawViewer();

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
                        // 썸네일을 누르면 크게 보기
                        if (t && GUILayout.Button(new GUIContent(t, "크게 보기"), GUIStyle.none, GUILayout.Width(72), GUILayout.Height(72)))
                            viewing = r;
                    }
                    using (new EditorGUILayout.VerticalScope())
                    {
                        AnswerButtons(r);
                        if (!string.IsNullOrEmpty(r.Note)) GUILayout.Label($"메모: {r.Note}", EditorStyles.wordWrappedMiniLabel);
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

        /// <summary>[닿음] [안 닿음] [비우기]. 누르면 정답표에 바로 저장. 지금 정답은 색으로 표시</summary>
        void AnswerButtons(Row r, float height = 20)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("정답:", GUILayout.Width(34), GUILayout.Height(height));
                AnswerButton(r, true, "닿음", height);
                AnswerButton(r, false, "안 닿음", height);
                using (new EditorGUI.DisabledScope(!r.Answer.HasValue && string.IsNullOrEmpty(r.AnswerText)))
                    if (GUILayout.Button("비우기", GUILayout.Width(60), GUILayout.Height(height))) SaveAnswer(r, "");
                GUILayout.FlexibleSpace();
            }
        }

        void AnswerButton(Row r, bool value, string label, float height)
        {
            var bg = GUI.backgroundColor;
            if (r.Answer == value) GUI.backgroundColor = value ? new Color(1f, 0.55f, 0.45f) : new Color(0.5f, 0.85f, 0.55f);
            var text = r.Answer == value ? "● " + label : label;
            if (GUILayout.Button(text, GUILayout.Width(80), GUILayout.Height(height)) && r.Answer != value)
                SaveAnswer(r, label);
            GUI.backgroundColor = bg;
        }

        /// <summary>창 안 확대 영역: 세트의 이미지를 나란히 크게. 이전/다음 세트, 정답 버튼. 키보드 ←/→ 로도 넘김</summary>
        void DrawViewer()
        {
            if (viewing == null) return;
            var list = rows.Where(x => x.Found).ToList();
            int idx = list.IndexOf(viewing);
            if (idx < 0) { viewing = null; return; }

            // 넘기기·닫기는 이번 이벤트를 다 그린 뒤에 적용 (중간에 바꾸면 IMGUI 레이아웃이 어긋남)
            var prev = list[(idx + list.Count - 1) % list.Count];
            var nextSet = list[(idx + 1) % list.Count];
            var target = viewing;
            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.LeftArrow) { target = prev; e.Use(); }
                else if (e.keyCode == KeyCode.RightArrow) { target = nextSet; e.Use(); }
                else if (e.keyCode == KeyCode.Escape) { target = null; e.Use(); }
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("◀ 이전", GUILayout.Width(70))) target = prev;
                    GUILayout.Label($"{idx + 1}/{list.Count}  {viewing.Set}  {viewing.Dog}  {viewing.Prompt}", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("다음 ▶", GUILayout.Width(70))) target = nextSet;
                    if (GUILayout.Button("닫기", GUILayout.Width(50))) target = null;
                }

                // 이미지 칸: 폭을 장수로 나누고, 높이는 창 높이의 절반까지. 비율은 유지
                var imgs = viewing.Images;
                float boxW = (position.width - 30) / Mathf.Max(1, imgs.Count) - 4;
                float boxH = Mathf.Clamp(position.height * 0.5f, 200, 700);
                using (new EditorGUILayout.HorizontalScope())
                {
                    foreach (var p in imgs)
                    {
                        var rect = GUILayoutUtility.GetRect(boxW, boxH, GUILayout.Width(boxW), GUILayout.Height(boxH));
                        EditorGUI.DrawRect(rect, new Color(0.18f, 0.18f, 0.18f));
                        var t = Thumb(Resolve(p));
                        if (t) GUI.DrawTexture(rect, t, ScaleMode.ScaleToFit);
                        GUI.Label(new Rect(rect.x + 4, rect.y + 2, rect.width, 18), Path.GetFileName(p), EditorStyles.whiteMiniLabel);
                    }
                }

                AnswerButtons(viewing, 26);
                if (!string.IsNullOrEmpty(viewing.Note)) GUILayout.Label($"메모: {viewing.Note}", EditorStyles.wordWrappedLabel);
                if (viewing.Ai.HasValue)
                    GUILayout.Label($"AI: {AnswerLabel(viewing.Ai)} · 이유: {viewing.Reason}", EditorStyles.wordWrappedLabel);
                GUILayout.Label("←/→ 키로 이전·다음, Esc로 닫기 (창을 한 번 클릭한 뒤)", EditorStyles.miniLabel);
            }

            if (target != viewing)
            {
                viewing = target;
                EditorApplication.delayCall += Repaint;
            }
        }

        /// <summary>정답표의 그 세트 줄에서 answer 칸만 바꿔 저장. 다른 줄은 글자 그대로, UTF-8 BOM 유지.
        /// 정답표에 없는 세트면 줄을 새로 덧붙임</summary>
        void SaveAnswer(Row r, string answer)
        {
            try
            {
                if (!File.Exists(AnswersPath)) File.WriteAllText(AnswersPath, string.Join(",", Header) + "\r\n", new UTF8Encoding(true));
                var text = File.ReadAllText(AnswersPath, Encoding.UTF8).TrimStart('﻿');
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
                var head = ParseCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();
                int setCol = head.IndexOf("set"), ansCol = head.IndexOf("answer");
                if (setCol < 0 || ansCol < 0) throw new IOException("정답표 첫 줄에 set·answer 열이 없음");

                bool found = false;
                for (int i = 1; i < lines.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i]) || lines[i].TrimStart().StartsWith("#")) continue;
                    var f = ParseCsvLine(lines[i]);
                    if (setCol >= f.Count || f[setCol].Trim() != r.Set) continue;
                    while (f.Count <= ansCol) f.Add("");
                    f[ansCol] = answer;
                    lines[i] = string.Join(",", f.Select(Csv));
                    found = true;
                    break;
                }
                if (!found)
                {
                    var f = head.Select(h => h switch
                    {
                        "set" => r.Set, "dog" => r.Dog, "prompt" => r.Prompt, "answer" => answer,
                        "note" => r.Note, "images" => string.Join(";", r.Images), _ => "",
                    });
                    int last = lines.Count;
                    while (last > 1 && string.IsNullOrEmpty(lines[last - 1])) last--;
                    lines.Insert(last, string.Join(",", f.Select(Csv)));
                }

                File.WriteAllText(AnswersPath, string.Join(nl, lines), new UTF8Encoding(true));
                r.AnswerText = answer;
                r.InCsv = true;
                status = $"저장: {r.Set} → {(answer == "" ? "비움" : answer)}";
            }
            catch (IOException ex)
            {
                status = $"정답 저장 실패 ({ex.Message}). 엑셀 등에서 정답표를 열어 두었으면 닫고 다시 눌러 주세요.";
                Debug.LogWarning($"[TailCheck] {status}");
            }
            Repaint();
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
            var version = promptVersion;
            var sideNote = "";
            if (version == ClaudeTailContactChecker.PromptV2)
            {
                var noSide = picked.Where(r => ClaudeTailContactChecker.FindSideView(r.Images.Select(Resolve).ToList(), out _) < 0).Select(r => r.Set).ToList();
                sideNote = noSide.Count == 0
                    ? "옆 이미지 이름표: 모든 세트에 붙임.\n"
                    : $"옆 이미지 이름표: {noSide.Count}세트는 구분이 안 돼 이름표 없이 보냄 ({string.Join(", ", noSide)}).\n";
            }
            var msg = $"{picked.Count}세트, 예상 비용 약 ${est:0.000}\n\n" +
                      $"모델 {ClaudeTailContactChecker.Model}, 프롬프트 {version}, 세트마다 1회 호출 (자동 재시도 없음).\n" + sideNote +
                      $"예상 토큰: 입력 약 {estIn:N0} (이미지 ⌈w/28⌉×⌈h/28⌉ + 텍스트 {ClaudeTailContactChecker.EstTextTokens}/회), " +
                      $"출력 약 {estOut:N0} ({ClaudeTailContactChecker.EstOutputTokens}/회).\n" +
                      "실제 비용은 응답의 usage로 결과에 적습니다.";
            if (!EditorUtility.DisplayDialog("꼬리 판단 시험 (유료 호출)", msg, "호출", "취소")) return;

            running = true;
            cts = new CancellationTokenSource();
            var checker = new ClaudeTailContactChecker(version);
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
                    lastResultFile = SaveResults(done, started, version);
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

        static string SaveResults(List<Row> done, DateTime started, string version)
        {
            Directory.CreateDirectory(ResultsDir);
            var name = $"{started:yyyyMMdd-HHmmss}_{ClaudeTailContactChecker.Model}_{version}";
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
            md.AppendLine($"- 모델 `{ClaudeTailContactChecker.Model}`, effort {ClaudeTailContactChecker.Effort}, 프롬프트 {version} (원문 Docs/day6-plan.md)");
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
