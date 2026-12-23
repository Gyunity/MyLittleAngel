// 6일차: AI 꼬리 판단 정확도 시험 (메뉴 Tools → Tail Check Test).
// 지금까지 만든 멀티뷰 이미지(persistentDataPath/dogs/*/preview)를 정답표(Docs/tail-check-answers.csv)와 비교.
// 유료 호출: '실행' → "N세트, 예상 비용 약 $X" 확인 창에서 '호출'을 눌러야만 요청함. 창을 열거나 목록을 읽는 것은 무료.
// 결과: Logs/tail-check/{시각}_{모델}_{프롬프트}.csv, .md
// 정답 고르기(무료): 세트마다 [닿음] [안 닿음] [비우기] → 정답표 answer 칸에 바로 저장. 썸네일을 누르면 창 위쪽에 크게 보기 (←/→ 이전·다음)
// 12/23: tc-v5와 시험용 tc-v5s(질문 3만 다름)는 판단 모델을 Haiku 5.5 / Sonnet 5.5 중에 고름 (다른 프롬프트와 파이프라인은 Haiku). 확인 창에 모델별 예상 비용
// 12/23: 곧은 꼬리 검사를 고르면 세트마다 꼬리 뿌리 위치 측정값(%, 코드, 무료)을 보여 주고 결과 파일에도 적음. AI 정확도 집계에는 넣지 않음
// 12/23: 세트마다 꼬리-몸 틈 코드 판정(닿음/안 닿음)과 측정값을 보여 주고(무료, 창이 열려 있는 동안 하나씩 잼) 결과 파일에도 적음.
//   닿음 정답표일 때는 정답과 비교한 줄도 보임 (AI를 부르지 않아도 됨). 새 이미지가 쌓이면 여기서 코드 판정을 다시 비교
// 12/22 밤: 판단 프롬프트로 곧은 꼬리 검사(tc-v5)를 고르면 정답이 [실패] [통과]로 바뀌고 Docs/tail-straight-answers.csv를 씀
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MyLittleAngel.Creation.Meshy;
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
        /// <summary>12/22 밤: 곧은 꼬리 검사(tc-v5 등 IsStraightCheck) 정답표. answer 칸에 통과 / 실패.
        /// 닿음 정답과 기준이 달라서(앞모습 꼬리 보임도 실패) 따로 둠</summary>
        static string StraightAnswersPath => Path.Combine(ProjectRoot, "Docs", "tail-straight-answers.csv");
        static readonly string[] StraightHeader = { "set", "answer", "note" };
        /// <summary>지금 고른 판단 프롬프트가 곧은 꼬리 검사인지. 정답·라벨·집계가 통과/실패로 바뀜 (실패 = true, AI 답 Touching = !pass와 같은 방향)</summary>
        static bool straightMode;
        static string ResultsDir => Path.Combine(ProjectRoot, "Logs", "tail-check");
        static string DogsDir => Path.Combine(Application.persistentDataPath, "dogs");
        static readonly string[] Header = { "set", "dog", "prompt", "answer", "note", "images" };

        class Row
        {
            public string Set, Dog, Prompt, AnswerText, Note;
            public string StraightText, StraightNote; // 곧은 꼬리 정답표 (통과 / 실패)
            public List<string> Images = new();   // 정답표에 적힌 경로 (persistentDataPath 기준 또는 절대 경로)
            public bool InCsv, Found, Selected = true;
            public bool? Answer => straightMode ? ParseStraight(StraightText) : ParseAnswer(AnswerText);
            public string NoteNow => straightMode ? StraightNote : Note;
            /// <summary>trial/{폴더} 세트면 trial.json (판정 칸, 비교 기준)</summary>
            public TailTrial Trial;
            // 결과: 회차마다 하나 (반복 실행)
            public List<RunResult> Runs = new();
            public bool HasResult => Runs.Count > 0;
            public int Judged => Runs.Count(x => x.Ai.HasValue);
            public int TouchCount => Runs.Count(x => x.Ai == true);
            public int Errors => Runs.Count(x => x.Error != null);
            public RunResult Of(int run) => Runs.FirstOrDefault(x => x.Run == run);

            /// <summary>회차를 모아 본 판정: 맞음(모두 맞음) / 틀림(모두 틀림) / 흔들림(섞임) / 정답 없음 / 오류</summary>
            public string Verdict
            {
                get
                {
                    if (Judged == 0) return Errors > 0 ? "오류" : "-";
                    if (!Answer.HasValue) return "(정답 없음)";
                    int ok = Runs.Count(x => x.Ai.HasValue && x.Ai == Answer);
                    return ok == Judged ? "맞음" : ok == 0 ? "틀림" : "흔들림";
                }
            }

            /// <summary>예: "닿음 2/3 (닿음·안 닿음·닿음)", 곧은 꼬리 검사는 "실패 1/3 (…)"</summary>
            public string TouchSummary =>
                $"{AnswerLabel(true)} {TouchCount}/{Judged}" + (Runs.Count > 1 ? $" ({string.Join("·", Runs.Select(x => x.Error != null ? "오류" : AnswerLabel(x.Ai)))})" : "");
        }

        class RunResult
        {
            public int Run;          // 1부터
            public bool? Ai;
            public string Reason, Error;
            public TailCheckOutcome Outcome;
        }

        readonly List<Row> rows = new();
        int repeat = 1;  // 같은 버전을 몇 번 돌릴지 (1~MaxRepeat)
        const int MaxRepeat = 5;
        int lastRuns;    // 마지막 실행의 회차 수 (요약용)
        readonly Dictionary<string, Texture2D> thumbs = new();
        Vector2 scroll;
        string status;
        CancellationTokenSource cts;
        bool running;
        string lastResultFile;
        Row viewing;  // 크게 보기 중인 세트 (null이면 닫힘)
        string promptVersion = ClaudeTailContactChecker.DefaultPromptVersion;
        string straightModel = ClaudeTailContactChecker.DefaultModel; // tc-v5에서 고른 모델
        /// <summary>실제로 쓸 모델: 곧은 꼬리 검사(tc-v5, tc-v5s)만 고른 모델, 나머지는 기본 모델</summary>
        string ModelNow => ClaudeTailContactChecker.IsStraightCheck(promptVersion) && Array.IndexOf(ClaudeTailContactChecker.Models, straightModel) >= 0
            ? straightModel : ClaudeTailContactChecker.DefaultModel;

        // 꼬리 뿌리 위치 측정값 (세트 이름 → 결과). 처음 보일 때 한 번 재고 '정답표 다시 읽기'에서 비움
        static readonly SilhouetteTailBaseMeter tailBaseMeter = new();
        static readonly Dictionary<string, TailBaseResult> tailBase = new();

        static TailBaseResult TailBaseOf(Row r)
        {
            if (!tailBase.TryGetValue(r.Set, out var b)) tailBase[r.Set] = b = tailBaseMeter.Measure(r.Images.Select(Resolve).ToList());
            return b;
        }

        // 꼬리-몸 틈 코드 판정 (세트 이름 → 결과). 모든 세트에 보이므로 창이 멈추지 않게 Update에서 하나씩 잼
        static readonly SilhouetteTailGapMeter tailGapMeter = new();
        static readonly Dictionary<string, TailGapResult> tailGap = new();

        static TailGapResult TailGapOf(Row r)
        {
            if (!tailGap.TryGetValue(r.Set, out var g)) tailGap[r.Set] = g = tailGapMeter.Measure(r.Images.Select(Resolve).ToList());
            return g;
        }

        void Update()
        {
            var next = rows.FirstOrDefault(r => r.Found && !tailGap.ContainsKey(r.Set));
            if (next == null) return;
            TailGapOf(next);
            Repaint();
        }

        /// <summary>예: "틈(코드): 안 닿음 (좁은 구간 0.0%, …) → 정답과 맞음". 곧은 꼬리 정답은 기준이 달라(앞모습·뿌리 위치도 봄) 비교하지 않음</summary>
        static string TailGapLine(Row r)
        {
            if (!tailGap.TryGetValue(r.Set, out var g)) return r.Found ? "틈(코드): 재는 중…" : "틈(코드): 이미지 없음";
            var vs = straightMode || g.Touching == null || !r.Answer.HasValue ? "" : g.Touching == r.Answer ? " → 정답과 맞음" : " → 정답과 다름";
            return $"틈(코드): {g}{vs}";
        }

        /// <summary>닿음 정답이 있는 세트에서 코드 판정이 얼마나 맞는지 (AI 결과와 따로)</summary>
        string TailGapSummary()
        {
            var answered = rows.Where(r => r.Found && r.Answer.HasValue).ToList();
            var done = answered.Where(r => tailGap.ContainsKey(r.Set)).Select(r => (r, touching: tailGap[r.Set].Touching)).ToList();
            var miss = done.Where(x => x.r.Answer == true && x.touching == false).Select(x => x.r.Set).ToList();
            var alarm = done.Where(x => x.r.Answer == false && x.touching == true).Select(x => x.r.Set).ToList();
            int failed = done.Count(x => x.touching == null);
            return $"틈 코드 판정(무료): 정답 있는 {answered.Count}세트 중 {done.Count - failed - miss.Count - alarm.Count} 맞음 · " +
                   $"놓침 {miss.Count}{Names(miss)} · 헛경보 {alarm.Count}{Names(alarm)} · 못 잼 {failed}" +
                   (done.Count < answered.Count ? $" (재는 중 {done.Count}/{answered.Count})" : "");

            static string Names(List<string> sets) => sets.Count == 0 ? "" : $" ({string.Join(", ", sets)})";
        }

        [MenuItem("Tools/Tail Check Test")]
        static void Open() => GetWindow<TailCheckTestWindow>("Tail Check Test").Reload();

        void OnEnable() { if (rows.Count == 0) Reload(); }

        void OnDisable()
        {
            FlushMemo();
            cts?.Cancel();
            foreach (var t in thumbs.Values) if (t) DestroyImmediate(t);
            thumbs.Clear();
        }

        // ---------- 목록 ----------

        void Reload()
        {
            var viewingSet = viewing?.Set;
            FlushMemo();      // 다시 읽기 전에 바뀐 메모 저장
            memoSet = null;   // 다시 읽은 trial.json에서 메모를 새로 읽게
            tailBase.Clear();
            tailGap.Clear();
            rows.Clear();
            foreach (var r in ReadCsv(AnswersPath)) { r.InCsv = true; rows.Add(r); }
            foreach (var s in ScanSets())
            {
                var r = rows.FirstOrDefault(x => x.Set == s.Set);
                if (r == null) rows.Add(s);
                else
                {
                    if (r.Images.Count == 0) r.Images = s.Images;
                    r.Trial ??= s.Trial;
                }
            }
            // 시험 세트: trial.json 연결, 강아지 이름은 원본 job 줄에서
            foreach (var r in rows.Where(x => x.Set.StartsWith(TailTrials.SetPrefix, StringComparison.Ordinal)))
            {
                r.Trial ??= TailTrials.Find(r.Set.Substring(TailTrials.SetPrefix.Length));
                if (r.Trial != null && string.IsNullOrEmpty(r.Dog))
                    r.Dog = rows.FirstOrDefault(x => x.Set == r.Trial.SourceJob)?.Dog ?? "";
            }
            // 곧은 꼬리 정답표: 세트 이름으로 붙임. 목록에 없는 세트는 이미지 없음으로 보임
            foreach (var s in ReadStraightCsv(StraightAnswersPath))
            {
                var r = rows.FirstOrDefault(x => x.Set == s.set);
                if (r == null)
                {
                    r = new Row { Set = s.set, Trial = s.set.StartsWith(TailTrials.SetPrefix, StringComparison.Ordinal) ? TailTrials.Find(s.set.Substring(TailTrials.SetPrefix.Length)) : null };
                    if (r.Trial != null) { r.Images = TailTrials.RelImages(r.Trial); r.Prompt = r.Trial.PromptLabel; }
                    rows.Add(r);
                }
                r.StraightText = s.answer;
                r.StraightNote = s.note;
            }
            foreach (var r in rows) r.Found = r.Images.Count > 0 && r.Images.All(p => File.Exists(Resolve(p)));
            viewing = rows.FirstOrDefault(r => r.Set == viewingSet && r.Found);
            UpdateStatus();
            Repaint();
        }

        void UpdateStatus()
        {
            if (straightMode)
            {
                int pass = rows.Count(r => r.Answer == false), fail = rows.Count(r => r.Answer == true);
                status = $"{rows.Count}세트 · 곧은 꼬리 정답표 {pass + fail} (통과 {pass}, 실패 {fail}, 이미지 없음 {rows.Count(r => r.Answer.HasValue && !r.Found)})";
                return;
            }
            int noAnswer = rows.Count(r => r.InCsv && !r.Answer.HasValue);
            status = $"{rows.Count}세트 (정답표 {rows.Count(r => r.InCsv)}, 정답 비어 있음 {noAnswer}, 정답표에 없음 {rows.Count(r => !r.InCsv)})";
        }

        /// <summary>persistentDataPath/dogs/{id}/preview/의 view_n 이미지. 꼬리 자동 처리본(fix_view_n)은 {id}/fix, 2번째 재생성본(fix2_view_n)은 {id}/fix2 세트로 따로.
        /// job.json의 previewImages는 보여 줄 쪽만 적으므로 폴더를 직접 봄</summary>
        static IEnumerable<Row> ScanSets()
        {
            var dogDirs = Directory.Exists(DogsDir) ? Directory.GetDirectories(DogsDir) : Array.Empty<string>();
            foreach (var dir in dogDirs.OrderBy(d => d))
            {
                var jobPath = Path.Combine(dir, "job.json");
                var previewDir = Path.Combine(dir, "preview");
                if (!File.Exists(jobPath) || !Directory.Exists(previewDir)) continue;
                string version = "", fixVersion = MeshyDefaults.TailFurFixVersion, // tailFixPrompt가 없는 예전 job은 tail-fur-fix
                    fix2Version = MeshyDefaults.TailRegen2Version;
                try
                {
                    var jo = JObject.Parse(File.ReadAllText(jobPath));
                    version = (string)jo["promptVersion"] ?? "";
                    fixVersion = (string)jo["tailFixPrompt"] ?? fixVersion;
                    fix2Version = (string)jo["tailFix2Prompt"] ?? fix2Version;
                }
                catch { /* 버전 모름 */ }
                var id = Path.GetFileName(dir);
                var files = Directory.GetFiles(previewDir).Select(Path.GetFileName)
                    .Where(n => n.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(n => n, StringComparer.Ordinal).ToList();
                var fixPrefix = DogCreationPipeline.FixPreviewPrefix;
                var orig = files.Where(n => n.StartsWith("view_")).ToList();
                var fix = files.Where(n => n.StartsWith(fixPrefix + "view_")).ToList();
                var fix2 = files.Where(n => n.StartsWith(DogCreationPipeline.Fix2PreviewPrefix + "view_")).ToList();
                if (orig.Count > 0)
                    yield return new Row { Set = id, Prompt = version, Images = orig.Select(n => $"dogs/{id}/preview/{n}").ToList() };
                if (fix.Count > 0)
                    yield return new Row { Set = id + "/fix", Prompt = version + "+" + fixVersion, Images = fix.Select(n => $"dogs/{id}/preview/{n}").ToList() };
                if (fix2.Count > 0)
                    yield return new Row { Set = id + "/fix2", Prompt = version + "+" + fix2Version, Images = fix2.Select(n => $"dogs/{id}/preview/{n}").ToList() };
            }
            // Meshy Debug 단계별 탭에서 저장한 시험 세트 (persistentDataPath/trials)
            foreach (var t in TailTrials.All())
                if (t.Images.Count > 0)
                    yield return new Row { Set = t.SetName, Prompt = t.PromptLabel, Images = TailTrials.RelImages(t), Trial = t };
        }

        /// <summary>시험 세트의 비교 기준: 입력이 된 trial이 있으면 그 이미지, 아니면 원본 job의 view_*</summary>
        static (List<string> images, string label) BaseOf(TailTrial t)
        {
            var bt = TailTrials.Find(t.BaseTrial);
            if (bt != null) return (TailTrials.RelImages(bt), $"기준: {bt.SetName} ({bt.PromptLabel}){(bt.VerdictTouching != "" ? $" · 판정 {bt.VerdictTouching}" : "")}");
            var preview = Path.Combine(DogsDir, t.SourceJob ?? "", "preview");
            var imgs = Directory.Exists(preview)
                ? Directory.GetFiles(preview, "view_*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
                    .Select(n => $"dogs/{t.SourceJob}/preview/{n}").ToList()
                : new List<string>();
            return (imgs, $"기준: 원본 job {t.SourceJob} view_*");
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

        /// <summary>곧은 꼬리 정답: 실패 = true (꼬리가 앞에 보이거나 몸에 닿음), 통과 = false</summary>
        static bool? ParseStraight(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            return s switch
            {
                "실패" or "fail" or "x" => true,
                "통과" or "pass" or "o" => false,
                _ => null,
            };
        }

        static string GapLabel(TailGapResult g) => g.Touching is { } t ? (t ? "닿음" : "안 닿음") : g.Error;
        static string AnswerLabel(bool? v) => v == null ? "-" : straightMode ? (v.Value ? "실패" : "통과") : v.Value ? "닿음" : "안 닿음";
        static string Dash(string s) => string.IsNullOrEmpty(s) ? "-" : s;

        // ---------- 화면 ----------

        void OnGUI()
        {
            var price = ClaudeTailContactChecker.UsdPerMTok(ModelNow);
            EditorGUILayout.HelpBox(
                $"모델 {ModelNow} · 프롬프트 {promptVersion} · " +
                $"입력 ${price.Input:0.00}/1M, 출력 ${price.Output:0.00}/1M\n" +
                (straightMode
                    ? "곧은 꼬리 검사: 정답표 Docs/tail-straight-answers.csv (answer 칸에 통과 / 실패. 실패 = 앞모습에 꼬리가 보이거나 옆모습에서 몸에 닿음)\n" +
                      $"뿌리 위치(코드, 무료): 몸 길이의 {TailBaseSilhouette.FailPercent:0}% 이상이면 실패. 파이프라인은 AI 판단과 함께 봄. 아래 정확도는 AI만\n"
                    : "정답표: Docs/tail-check-answers.csv (answer 칸에 닿음 / 안 닿음)\n") +
                $"틈(코드, 무료): 틈이 몸 높이의 {TailGapSilhouette.GapLimit:0}%보다 좁은 구간이 몸 길이의 {TailGapSilhouette.NarrowLimit:0}% 이상, 또는 처져 붙은 높이가 {TailGapSilhouette.HangLimit:0}% 이상이면 닿음 (★ = 기준에 걸린 값)\n" +
                $"이미지: {DogsDir}\n" +
                "'실행'은 유료 호출입니다. 확인 창에서 '호출'을 눌러야만 요청합니다.", MessageType.Info);

            bool keyOk = ClaudeTailContactChecker.TryGetKey(out _, out var keyError);
            if (!keyOk) EditorGUILayout.HelpBox(keyError, MessageType.Warning);

            using (new EditorGUI.DisabledScope(running))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("정답표 다시 읽기")) Reload();
                if (GUILayout.Button("정답표 열기"))
                {
                    var path = straightMode ? StraightAnswersPath : AnswersPath;
                    if (File.Exists(path)) EditorUtility.OpenWithDefaultApp(path);
                }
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
                bool straight = ClaudeTailContactChecker.IsStraightCheck(promptVersion);
                if (straight != straightMode)
                {
                    // 정답 기준이 바뀌므로 이전 결과(다른 기준으로 매긴 것)는 지우고 상태 줄을 새로
                    straightMode = straight;
                    foreach (var r in rows) r.Runs.Clear();
                    UpdateStatus();
                }
                var models = ClaudeTailContactChecker.Models;
                var modelLabels = models.Select(m => ClaudeTailContactChecker.ModelLabel(m) + (m == ClaudeTailContactChecker.DefaultModel ? " (파이프라인 기본값)" : "")).ToArray();
                using (new EditorGUI.DisabledScope(!straight)) // 곧은 꼬리 검사만 고를 수 있음
                {
                    int mi = EditorGUILayout.Popup("판단 모델", Mathf.Max(0, Array.IndexOf(models, ModelNow)), modelLabels);
                    if (straight) straightModel = models[mi];
                }
                var desc = ClaudeTailContactChecker.Describe(promptVersion);
                if (ClaudeTailContactChecker.UsesSideLabel(promptVersion)) desc += ". 가로가 제일 넓은 이미지에 side view 이름표";
                EditorGUILayout.LabelField(desc, EditorStyles.wordWrappedMiniLabel);
                repeat = Mathf.Clamp(EditorGUILayout.IntSlider("반복 횟수", repeat, 1, MaxRepeat), 1, MaxRepeat);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                var picked = rows.Where(r => r.Selected && r.Found).ToList();
                var label = repeat > 1 ? $"실행 (유료, {picked.Count}세트 × {repeat}회 = {picked.Count * repeat}호출)" : $"실행 (유료, {picked.Count}세트)";
                using (new EditorGUI.DisabledScope(running || picked.Count == 0 || !keyOk))
                    if (GUILayout.Button(label, GUILayout.Height(28))) Run(picked, repeat);
                using (new EditorGUI.DisabledScope(!running))
                    if (GUILayout.Button("중지", GUILayout.Width(60), GUILayout.Height(28))) cts?.Cancel();
                using (new EditorGUI.DisabledScope(lastResultFile == null))
                    if (GUILayout.Button("결과 폴더", GUILayout.Width(80), GUILayout.Height(28))) EditorUtility.RevealInFinder(lastResultFile);
            }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            if (!straightMode) EditorGUILayout.LabelField(TailGapSummary(), EditorStyles.wordWrappedLabel);
            DrawSummary();
            DrawViewer();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var r in rows) DrawRow(r);
            EditorGUILayout.EndScrollView();
        }

        /// <summary>회차 하나의 집계</summary>
        struct RunStat
        {
            public int Run, Sets, Scored, Ok, Miss, FalseAlarm, Errors;
            public string Accuracy => Scored > 0 ? $"{Ok}/{Scored} = {100.0 * Ok / Scored:0}%" : "정답 있는 세트 없음";
        }

        static List<RunStat> RunStats(IEnumerable<Row> done, int runs)
        {
            var list = new List<RunStat>();
            for (int run = 1; run <= runs; run++)
            {
                var rs = done.Select(r => (row: r, res: r.Of(run))).Where(x => x.res != null).ToList();
                if (rs.Count == 0) continue;
                var scored = rs.Where(x => x.row.Answer.HasValue && x.res.Ai.HasValue).ToList();
                list.Add(new RunStat
                {
                    Run = run,
                    Sets = rs.Count,
                    Scored = scored.Count,
                    Ok = scored.Count(x => x.res.Ai == x.row.Answer),
                    Miss = scored.Count(x => x.row.Answer == true && x.res.Ai == false),
                    FalseAlarm = scored.Count(x => x.row.Answer == false && x.res.Ai == true),
                    Errors = rs.Count(x => x.res.Error != null),
                });
            }
            return list;
        }

        /// <summary>회차별 값, 평균, 최악(최댓값). 예: "[0, 1, 0] 평균 0.33 최악 1"</summary>
        static string Spread(IEnumerable<int> values)
        {
            var v = values.ToList();
            if (v.Count == 0) return "-";
            if (v.Count == 1) return v[0].ToString();
            return $"[{string.Join(", ", v)}] 평균 {v.Average():0.##} 최악 {v.Max()}";
        }

        void DrawSummary()
        {
            var done = rows.Where(r => r.HasResult).ToList();
            if (done.Count == 0) return;
            var stats = RunStats(done, lastRuns);
            double cost = done.SelectMany(r => r.Runs).Where(x => x.Outcome != null).Sum(x => x.Outcome.CostUsd);
            var acc = stats.Count == 1 ? $"정확도 {stats[0].Accuracy}" : $"정확도(맞은 수) {Spread(stats.Select(s => s.Ok))}";
            EditorGUILayout.HelpBox(
                $"{stats.Count}회 · {acc}\n" +
                $"놓침({AnswerLabel(true)}인데 {AnswerLabel(false)}) {Spread(stats.Select(s => s.Miss))} · 헛경보({AnswerLabel(false)}인데 {AnswerLabel(true)}) {Spread(stats.Select(s => s.FalseAlarm))} · " +
                $"오류 {stats.Sum(s => s.Errors)} · 실제 비용 ${cost:0.0000}",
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
                        if (!string.IsNullOrEmpty(r.NoteNow)) GUILayout.Label($"메모: {r.NoteNow}", EditorStyles.wordWrappedMiniLabel);
                        if (r.Trial != null)
                        {
                            var t = r.Trial;
                            var v = t.IsEdit
                                ? $"꼬리 모양 {Dash(t.VerdictShape)} · 몸에서 {Dash(t.VerdictSeparated)}"
                                : $"재생성 이미지 {Dash(t.VerdictTouching)}";
                            GUILayout.Label($"시험 세트 ({(t.IsEdit ? "고치기" : "재생성")}, 원본 {t.SourceJob}) · 내 판정: {v} · 썸네일을 누르면 원본과 나란히 보고 판정", EditorStyles.wordWrappedMiniLabel);
                        }
                        if (straightMode && r.Found && (r.HasResult || !string.IsNullOrEmpty(r.StraightText)))
                            GUILayout.Label($"뿌리 위치(코드): {TailBaseOf(r)}", EditorStyles.wordWrappedMiniLabel);
                        if (r.Found) GUILayout.Label(TailGapLine(r), EditorStyles.wordWrappedMiniLabel);
                        if (r.HasResult)
                        {
                            GUILayout.Label($"AI: {r.TouchSummary} → {r.Verdict}", EditorStyles.boldLabel);
                            foreach (var x in r.Runs)
                            {
                                var head = r.Runs.Count > 1 ? $"{x.Run}회: " : "";
                                if (x.Error != null)
                                {
                                    GUILayout.Label($"{head}오류: {x.Error}", EditorStyles.wordWrappedLabel);
                                    continue;
                                }
                                if (x.Outcome?.TailTip != null || x.Outcome?.BelowTip != null)
                                    GUILayout.Label($"{head}관찰: 꼬리 끝 {x.Outcome.TailTip} / 아래 {x.Outcome.BelowTip}", EditorStyles.wordWrappedMiniLabel);
                                if (StraightLine(x) is { } sl) GUILayout.Label(head + sl, EditorStyles.wordWrappedMiniLabel);
                                GUILayout.Label($"{head}{AnswerLabel(x.Ai)} · 이유: {x.Reason}", EditorStyles.wordWrappedLabel);
                                if (x.Outcome != null)
                                    GUILayout.Label($"토큰 입력 {x.Outcome.InputTokens} / 출력 {x.Outcome.OutputTokens} · ${x.Outcome.CostUsd:0.00000} · {x.Outcome.Seconds:0.0}s", EditorStyles.miniLabel);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>곧은 꼬리 검사 결과의 두 질문 답과 관찰 칸 (없으면 null)</summary>
        static string StraightLine(RunResult x)
        {
            var res = x.Outcome?.Result;
            if (res == null || (res.Pass == null && res.FrontNote == null && res.SideNote == null && res.BaseNote == null)) return null;
            string yn(bool? b, string t, string f) => b == null ? "-" : b.Value ? t : f;
            return $"앞모습 꼬리 {yn(res.FrontTailVisible, "보임", "안 보임")} · 옆모습 {yn(res.TailTouchingBody, "닿음", "안 닿음")} · " +
                   $"뿌리 {yn(res.TailBaseMisplaced, "등 중간", "엉덩이 끝")} · " +
                   $"관찰 앞: {Dash(res.FrontNote)} / 뿌리: {Dash(res.BaseNote)} / 옆: {Dash(res.SideNote)}";
        }

        /// <summary>[닿음] [안 닿음] [비우기] (곧은 꼬리 검사면 [실패] [통과]). 누르면 정답표에 바로 저장. 지금 정답은 색으로 표시</summary>
        void AnswerButtons(Row r, float height = 20)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("정답:", GUILayout.Width(34), GUILayout.Height(height));
                AnswerButton(r, true, AnswerLabel(true), height);
                AnswerButton(r, false, AnswerLabel(false), height);
                var raw = straightMode ? r.StraightText : r.AnswerText;
                using (new EditorGUI.DisabledScope(!r.Answer.HasValue && string.IsNullOrEmpty(raw)))
                    if (GUILayout.Button("비우기", GUILayout.Width(60), GUILayout.Height(height)))
                    {
                        if (straightMode) SaveStraightAnswer(r, "");
                        else
                        {
                            SaveAnswer(r, "");
                            SyncTrialFromAnswer(r, null);
                        }
                    }
                GUILayout.FlexibleSpace();
            }
        }

        void AnswerButton(Row r, bool value, string label, float height)
        {
            var bg = GUI.backgroundColor;
            if (r.Answer == value) GUI.backgroundColor = value ? new Color(1f, 0.55f, 0.45f) : new Color(0.5f, 0.85f, 0.55f);
            var text = r.Answer == value ? "● " + label : label;
            if (GUILayout.Button(text, GUILayout.Width(80), GUILayout.Height(height)) && r.Answer != value)
            {
                if (straightMode) SaveStraightAnswer(r, label); // 곧은 꼬리 정답은 trial.json 닿음 판정과 기준이 달라 맞추지 않음
                else
                {
                    SaveAnswer(r, label);
                    SyncTrialFromAnswer(r, value);
                }
            }
            GUI.backgroundColor = bg;
        }

        /// <summary>정답 버튼으로 바꾼 닿음 여부를 시험 세트의 trial.json 판정에도 맞춤 (판정 버튼 → 정답표의 반대 방향).
        /// 재생성: 닿음/안 닿음 그대로, 고치기: 닿음 → 안 떨어짐, 안 닿음 → 떨어짐. null = 비움</summary>
        static void SyncTrialFromAnswer(Row r, bool? touching)
        {
            var t = r.Trial;
            if (t == null) return;
            if (t.IsEdit) t.VerdictSeparated = touching == null ? "" : touching.Value ? "안 떨어짐" : "떨어짐";
            else t.VerdictTouching = touching == null ? "" : touching.Value ? "닿음" : "안 닿음";
            try { TailTrials.Save(t); }
            catch (IOException e) { Debug.LogWarning($"[TailCheck] trial.json 저장 실패 ({t.Folder}): {e.Message}"); }
        }

        (string set, List<string> images, string label) baseCache;

        void DrawImageStrip(List<string> imgs, float boxH)
        {
            float boxW = (position.width - 30) / Mathf.Max(1, imgs.Count) - 4;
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
        }

        // ---------- 시험 세트 판정 (trial.json) ----------

        static readonly string[] TouchOpts = { "닿음", "안 닿음" };
        static readonly string[] ShapeOpts = { "유지", "변형" };
        static readonly string[] SeparatedOpts = { "떨어짐", "안 떨어짐" };

        /// <summary>사용자 판정을 trial.json에 저장. 닿음 여부는 정답표 answer 칸과 맞춤
        /// (재생성: 닿음/안 닿음 그대로, 고치기: 떨어짐 → 안 닿음, 안 떨어짐 → 닿음)</summary>
        void TrialVerdicts(Row r)
        {
            var t = r.Trial;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label($"내 판정 (trials/{t.Folder}/trial.json)", EditorStyles.miniBoldLabel);
                if (!t.IsEdit)
                {
                    VerdictRow("재생성 이미지", t.VerdictTouching, TouchOpts, v =>
                    {
                        t.VerdictTouching = v;
                        SaveTrial(r, v);
                    });
                }
                else
                {
                    VerdictRow("꼬리 모양", t.VerdictShape, ShapeOpts, v =>
                    {
                        t.VerdictShape = v;
                        SaveTrial(r, null);
                    });
                    VerdictRow("몸에서", t.VerdictSeparated, SeparatedOpts, v =>
                    {
                        t.VerdictSeparated = v;
                        SaveTrial(r, v == "떨어짐" ? "안 닿음" : v == "안 떨어짐" ? "닿음" : "");
                    });
                }
                // 메모: 세트마다 따로. 예전에는 DelayedTextField 하나를 모든 세트가 같이 써서, 입력 중에 세트를 넘기면
                // IMGUI 편집 버퍼(같은 control id)가 다음 세트 칸에 남았다가 확정될 때 그 세트 trial.json에 써졌음.
                // 이제: 보고 있는 세트(memoSet)의 trial.json에서 읽은 버퍼를 쓰고, 세트가 바뀌면 편집을 끊고 새로 읽음.
                // 저장은 '메모 저장' 또는 세트를 넘길 때, 버퍼를 읽어 온 그 세트(memoSet)의 trial.json에만.
                if (memoSet != r.Set)
                {
                    FlushMemo();
                    StopTextEditing();
                    memoSet = r.Set;
                    memoText = t.VerdictNote ?? "";
                    memoDirty = false;
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    memoText = EditorGUILayout.TextField("메모", memoText);
                    if (EditorGUI.EndChangeCheck()) memoDirty = true;
                    using (new EditorGUI.DisabledScope(!memoDirty))
                        if (GUILayout.Button(memoDirty ? "메모 저장*" : "메모 저장", GUILayout.Width(80))) FlushMemo();
                }
            }
        }

        // 메모 편집 버퍼: 어느 세트에서 읽었는지(memoSet)와 함께 둠
        string memoSet, memoText;
        bool memoDirty;

        /// <summary>바뀐 메모를 버퍼를 읽어 온 세트(memoSet)의 trial.json에만 저장. 지금 보고 있는 세트가 아니어도 그 세트로 감</summary>
        void FlushMemo()
        {
            if (!memoDirty || memoSet == null) return;
            var row = rows.FirstOrDefault(x => x.Set == memoSet);
            memoDirty = false;
            if (row?.Trial == null) return;
            row.Trial.VerdictNote = memoText ?? "";
            try
            {
                TailTrials.Save(row.Trial);
                status = $"메모 저장: trials/{row.Trial.Folder}/trial.json";
            }
            catch (IOException e) { status = $"메모 저장 실패 ({row.Trial.Folder}): {e.Message}"; }
        }

        /// <summary>입력 중인 칸을 끊음 (다른 세트로 넘어갈 때 편집 버퍼가 따라가지 않게)</summary>
        static void StopTextEditing()
        {
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
        }

        static void VerdictRow(string title, string current, string[] options, Action<string> set)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(title, GUILayout.Width(90));
                foreach (var o in options)
                {
                    var bg = GUI.backgroundColor;
                    bool on = current == o;
                    if (on) GUI.backgroundColor = new Color(0.55f, 0.75f, 1f);
                    if (GUILayout.Button(on ? "● " + o : o, GUILayout.Width(90)) && !on) set(o);
                    GUI.backgroundColor = bg;
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(current)))
                    if (GUILayout.Button("비우기", GUILayout.Width(60))) set("");
                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>trial.json 저장. answer가 null이 아니면 정답표 answer 칸도 같이 (빈 문자열이면 비움)</summary>
        void SaveTrial(Row r, string answer)
        {
            try { TailTrials.Save(r.Trial); }
            catch (IOException e) { status = $"trial.json 저장 실패: {e.Message}"; return; }
            if (answer != null) SaveAnswer(r, answer);
            else status = $"저장: trials/{r.Trial.Folder}/trial.json";
            if (baseCache.set != null) baseCache = default; // 기준 trial 판정이 바뀌었을 수 있음
            Repaint();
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
            // 글자를 입력하는 중에는 ←/→를 칸 안 커서 이동으로 둠 (세트를 넘기지 않음)
            if (e.type == EventType.KeyDown && !EditorGUIUtility.editingTextField)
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

                // 이미지 칸: 폭을 장수로 나누고, 높이는 창 높이의 절반까지. 비율은 유지.
                // 시험 세트는 비교 기준(입력이 된 trial 또는 원본 job view_*)을 위에, 이 세트를 아래에 나란히 (높이를 나눔)
                float boxH = Mathf.Clamp(position.height * 0.5f, 200, 700);
                if (viewing.Trial != null)
                {
                    if (baseCache.set != viewing.Set)
                    {
                        var (bi, bl) = BaseOf(viewing.Trial);
                        baseCache = (viewing.Set, bi, bl);
                    }
                    boxH = Mathf.Clamp(position.height * 0.3f, 160, 450);
                    GUILayout.Label(baseCache.label, EditorStyles.miniBoldLabel);
                    if (baseCache.images.Count > 0) DrawImageStrip(baseCache.images, boxH);
                    else GUILayout.Label("기준 이미지를 찾지 못함", EditorStyles.miniLabel);
                    GUILayout.Label($"이 세트: {viewing.Set} ({viewing.Prompt})", EditorStyles.miniBoldLabel);
                }
                DrawImageStrip(viewing.Images, boxH);

                if (viewing.Trial != null) TrialVerdicts(viewing);
                AnswerButtons(viewing, 26);
                if (!string.IsNullOrEmpty(viewing.NoteNow)) GUILayout.Label($"메모: {viewing.NoteNow}", EditorStyles.wordWrappedLabel);
                if (straightMode) GUILayout.Label($"뿌리 위치(코드): {TailBaseOf(viewing)}", EditorStyles.wordWrappedLabel);
                GUILayout.Label(TailGapLine(viewing), EditorStyles.wordWrappedLabel);
                if (viewing.HasResult)
                {
                    GUILayout.Label($"AI: {viewing.TouchSummary} → {viewing.Verdict}", EditorStyles.boldLabel);
                    foreach (var x in viewing.Runs.Where(rr => rr.Ai.HasValue))
                    {
                        var head = viewing.Runs.Count > 1 ? $"{x.Run}회: " : "";
                        if (StraightLine(x) is { } sl) GUILayout.Label(head + sl, EditorStyles.wordWrappedMiniLabel);
                        GUILayout.Label($"{head}{AnswerLabel(x.Ai)} · 이유: {x.Reason}", EditorStyles.wordWrappedLabel);
                    }
                }
                GUILayout.Label("←/→ 키로 이전·다음, Esc로 닫기 (창을 한 번 클릭한 뒤)", EditorStyles.miniLabel);
            }

            if (target != viewing)
            {
                // 넘기기 전에: 바뀐 메모는 원래 세트에 저장하고, 편집 중인 칸을 끊음
                FlushMemo();
                StopTextEditing();
                memoSet = null;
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

        /// <summary>곧은 꼬리 정답표(set,answer,note)에서 그 세트의 answer 칸만 바꿔 저장. 없으면 줄을 덧붙임. UTF-8 BOM</summary>
        void SaveStraightAnswer(Row r, string answer)
        {
            try
            {
                if (!File.Exists(StraightAnswersPath)) File.WriteAllText(StraightAnswersPath, string.Join(",", StraightHeader) + "\r\n", new UTF8Encoding(true));
                var text = File.ReadAllText(StraightAnswersPath, Encoding.UTF8).TrimStart('\uFEFF');
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
                var head = ParseCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();
                int setCol = head.IndexOf("set"), ansCol = head.IndexOf("answer");
                if (setCol < 0 || ansCol < 0) throw new IOException("곧은 꼬리 정답표 첫 줄에 set·answer 열이 없음");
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
                    var f = head.Select(h => h switch { "set" => r.Set, "answer" => answer, "note" => r.StraightNote ?? "", _ => "" });
                    int last = lines.Count;
                    while (last > 1 && string.IsNullOrEmpty(lines[last - 1])) last--;
                    lines.Insert(last, string.Join(",", f.Select(Csv)));
                }
                File.WriteAllText(StraightAnswersPath, string.Join(nl, lines), new UTF8Encoding(true));
                r.StraightText = answer;
                status = $"저장 (곧은 꼬리): {r.Set} → {(answer == "" ? "비움" : answer)}";
            }
            catch (IOException ex)
            {
                status = $"곧은 꼬리 정답 저장 실패 ({ex.Message}). 엑셀 등에서 정답표를 열어 두었으면 닫고 다시 눌러 주세요.";
                Debug.LogWarning($"[TailCheck] {status}");
            }
            Repaint();
        }

        static List<(string set, string answer, string note)> ReadStraightCsv(string path)
        {
            var list = new List<(string, string, string)>();
            if (!File.Exists(path)) return list;
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0) return list;
            var head = ParseCsvLine(lines[0].TrimStart('\uFEFF')).Select(h => h.Trim().ToLowerInvariant()).ToList();
            string Get(List<string> f, string n) { int i = head.IndexOf(n); return i >= 0 && i < f.Count ? f[i].Trim() : ""; }
            foreach (var line in lines.Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#")) continue;
                var f = ParseCsvLine(line);
                var set = Get(f, "set");
                if (set.Length > 0) list.Add((set, Get(f, "answer"), Get(f, "note")));
            }
            return list;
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

        /// <summary>picked 세트를 runs회 판단. 회차 순서로 돎 (1회차 전체 → 2회차 전체 …): 중지해도 끝난 회차는 온전히 남음</summary>
        async void Run(List<Row> picked, int runs)
        {
            var version = promptVersion;
            var model = ModelNow;
            // 예상 비용 (호출 없음)
            long estIn = 0, estOut = 0;
            foreach (var r in picked)
            {
                ClaudeTailContactChecker.EstimateCost(r.Images.Select(Resolve).ToList(), out var i, out var o, version, model);
                estIn += i;
                estOut += o;
            }
            estIn *= runs;
            estOut *= runs;
            double est = ClaudeTailContactChecker.Cost(model, estIn, estOut);
            // 고를 수 있는 모델별 예상 비용 (같은 토큰 수로 계산. 지금 고른 모델에 ▶)
            var costLines = ClaudeTailContactChecker.IsStraightCheck(version)
                ? "모델별 예상 비용 (같은 토큰 수 가정):\n" + string.Concat(ClaudeTailContactChecker.Models.Select(m =>
                    $"{(m == model ? "▶ " : "    ")}{ClaudeTailContactChecker.ModelLabel(m)}: 약 ${ClaudeTailContactChecker.Cost(m, estIn, estOut):0.000}{(m == model ? " (이번 실행)" : "")}\n")) + "\n"
                : "";
            int calls = picked.Count * runs;
            var sideNote = "";
            if (ClaudeTailContactChecker.UsesSideLabel(version))
            {
                var noSide = picked.Where(r => ClaudeTailContactChecker.FindSideView(r.Images.Select(Resolve).ToList(), out _) < 0).Select(r => r.Set).ToList();
                sideNote = noSide.Count == 0
                    ? "옆 이미지 이름표: 모든 세트에 붙임.\n"
                    : $"옆 이미지 이름표: {noSide.Count}세트는 구분이 안 돼 이름표 없이 보냄 ({string.Join(", ", noSide)}).\n";
            }
            var msg = (runs > 1 ? $"{picked.Count}세트 × {runs}회 = {calls}호출" : $"{picked.Count}세트") + $", 예상 비용 약 ${est:0.000}\n\n" + costLines +
                      $"모델 {model}, 프롬프트 {version}, 세트마다 회차당 1회 호출 (자동 재시도 없음).\n" + sideNote +
                      $"예상 토큰: 입력 약 {estIn:N0} (이미지 ⌈w/28⌉×⌈h/28⌉ + 텍스트 {ClaudeTailContactChecker.EstTextTokensOf(version)}/회), " +
                      $"출력 약 {estOut:N0} ({ClaudeTailContactChecker.EstOutputTokensOf(version)}/회).\n" +
                      "실제 비용은 응답의 usage로 결과에 적습니다.";
            if (!EditorUtility.DisplayDialog("꼬리 판단 시험 (유료 호출)", msg, "호출", "취소")) return;

            running = true;
            cts = new CancellationTokenSource();
            var checker = new ClaudeTailContactChecker(version, model);
            var started = DateTime.Now;
            foreach (var r in rows) r.Runs.Clear();
            lastRuns = runs;
            int n = 0;
            try
            {
                for (int run = 1; run <= runs && !cts.IsCancellationRequested; run++)
                {
                    for (int i = 0; i < picked.Count; i++)
                    {
                        if (cts.IsCancellationRequested) break;
                        var r = picked[i];
                        n++;
                        status = runs > 1
                            ? $"판단 중 {run}/{runs}회차, {i + 1}/{picked.Count}세트 (전체 {n}/{calls}): {r.Set}"
                            : $"판단 중 {i + 1}/{picked.Count}: {r.Set}";
                        Repaint();
                        var res = new RunResult { Run = run };
                        try
                        {
                            var o = await checker.CheckDetailedAsync(r.Images.Select(Resolve).ToList(), cts.Token);
                            res.Outcome = o;
                            res.Ai = o.Result.Touching;
                            res.Reason = o.Result.Reason;
                            r.Runs.Add(res);
                        }
                        catch (OperationCanceledException) { break; } // 중지: 이 세트 결과는 남기지 않음
                        catch (Exception e)
                        {
                            res.Error = e.Message;
                            r.Runs.Add(res);
                            Debug.LogWarning($"[TailCheck] {run}회 {r.Set}: {e.Message}");
                        }
                        Repaint();
                    }
                }
            }
            finally
            {
                running = false;
                var done = rows.Where(r => r.HasResult).ToList();
                if (done.Count > 0)
                {
                    lastResultFile = SaveResults(done, started, version, model, runs, picked.Count);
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

        /// <summary>결과 저장. CSV는 회차마다 한 줄 (run 열), tc-v4 관찰 칸과 답 원문(raw)도 남김.
        /// md는 회차별 놓침·헛경보, 평균·최악, 세트별 "닿음 k/N". 반복이면 파일 이름 끝에 _xN</summary>
        static string SaveResults(List<Row> done, DateTime started, string version, string model, int runs, int pickedCount)
        {
            Directory.CreateDirectory(ResultsDir);
            var name = $"{started:yyyyMMdd-HHmmss}_{model}_{version}" + (runs > 1 ? $"_x{runs}" : "");
            var csvPath = Path.Combine(ResultsDir, name + ".csv");
            var mdPath = Path.Combine(ResultsDir, name + ".md");
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            var csv = new StringBuilder();
            csv.AppendLine("set,dog,prompt,answer,run,ai,correct,tail_tip,below_tip,front_tail_visible,tail_touching_body,tail_base_misplaced,front_note,base_note,side_note,reason,error,input_tokens,output_tokens,cost_usd,seconds,tail_base_pct,tail_base_limit,tail_base,tail_gap,tail_gap_narrow_pct,tail_gap_min_px,tail_gap_limit_px,tail_gap_root_pct,tail_gap_root_share_pct,tail_gap_hang_pct,raw");
            foreach (var pair in done.SelectMany(row => row.Runs.Select(rr => (row, rr))).OrderBy(t => t.rr.Run))
            {
                var r = pair.row;
                var res = pair.rr;
                var o = res.Outcome;
                var tb = straightMode ? TailBaseOf(r) : null;
                var tg = TailGapOf(r);
                var gv = tg.Value;
                csv.AppendLine(string.Join(",", new[]
                {
                    r.Set, r.Dog, r.Prompt, AnswerLabel(r.Answer), res.Run.ToString(), res.Ai.HasValue ? AnswerLabel(res.Ai) : "",
                    r.Answer.HasValue && res.Ai.HasValue ? (r.Answer == res.Ai ? "맞음" : "틀림") : "",
                    o?.TailTip, o?.BelowTip,
                    o?.Result?.FrontTailVisible?.ToString() ?? "", o?.Result?.TailTouchingBody?.ToString() ?? "", o?.Result?.TailBaseMisplaced?.ToString() ?? "",
                    o?.Result?.FrontNote, o?.Result?.BaseNote, o?.Result?.SideNote,
                    res.Reason, res.Error,
                    o?.InputTokens.ToString() ?? "", o?.OutputTokens.ToString() ?? "",
                    o != null ? o.CostUsd.ToString("0.000000", inv) : "",
                    o != null ? o.Seconds.ToString("0.0", inv) : "",
                    tb?.Percent?.ToString("0.0", inv) ?? "", tb != null ? TailBaseSilhouette.FailPercent.ToString("0", inv) : "",
                    tb == null ? "" : tb.Pass is { } tbPass ? (tbPass ? "통과" : "실패") : tb.Error,
                    GapLabel(tg), gv?.Narrow.ToString("0.00", inv) ?? "", gv?.MinGapPx?.ToString() ?? "", gv?.GapLimitPx.ToString("0.0", inv) ?? "",
                    gv?.Root.ToString("0.0", inv) ?? "", gv?.RootShare.ToString("0", inv) ?? "", gv?.Hang?.ToString("0.0", inv) ?? "",
                    o?.RawText,
                }.Select(Csv)));
            }
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true)); // BOM: 엑셀에서 한글이 깨지지 않게

            var stats = RunStats(done, runs);
            var all = done.SelectMany(r => r.Runs).ToList();
            var md = new StringBuilder();
            md.AppendLine($"# 꼬리 판단 시험 {started:yyyy-MM-dd HH:mm}");
            md.AppendLine();
            md.AppendLine($"- 모델 `{model}`, effort {ClaudeTailContactChecker.Effort}, 프롬프트 {version} (원문 Docs/day6-plan.md)");
            md.AppendLine($"- 회차 {stats.Count}/{runs}, 세트 {pickedCount}" +
                          (stats.Any(s => s.Sets < pickedCount) ? $" (중간에 멈춘 회차: {string.Join(", ", stats.Where(s => s.Sets < pickedCount).Select(s => $"{s.Run}회 {s.Sets}세트"))})" : ""));
            if (straightMode) md.AppendLine("- 곧은 꼬리 검사: 정답표 Docs/tail-straight-answers.csv (통과 / 실패)");
            if (straightMode) md.AppendLine($"- 뿌리 위치: 코드로 잰 값 (몸 길이의 {TailBaseSilhouette.FailPercent:0}% 이상 실패). 아래 놓침·헛경보·정확도는 AI만");
            md.AppendLine($"- 틈: 코드로 잰 꼬리-몸 틈의 닿음 판정 (틈 폭 {TailGapSilhouette.GapLimit:0}%, 좁은 구간 {TailGapSilhouette.NarrowLimit:0}%, 처짐 {TailGapSilhouette.HangLimit:0}%). 아래 놓침·헛경보·정확도에는 넣지 않음");
            md.AppendLine($"- 놓침({AnswerLabel(true)}인데 {AnswerLabel(false)}) {Spread(stats.Select(s => s.Miss))}");
            md.AppendLine($"- 헛경보({AnswerLabel(false)}인데 {AnswerLabel(true)}) {Spread(stats.Select(s => s.FalseAlarm))}");
            md.AppendLine($"- 정확도(맞은 수) {(stats.Count == 1 ? stats[0].Accuracy : Spread(stats.Select(s => s.Ok)))}, 오류 {stats.Sum(s => s.Errors)}");
            md.AppendLine($"- 실제 비용 ${all.Where(x => x.Outcome != null).Sum(x => x.Outcome.CostUsd):0.0000} (입력 {all.Sum(x => x.Outcome?.InputTokens ?? 0):N0}, 출력 {all.Sum(x => x.Outcome?.OutputTokens ?? 0):N0} 토큰)");
            md.AppendLine();
            if (stats.Count > 1)
            {
                md.AppendLine("| 회차 | 세트 | 정확도 | 놓침 | 헛경보 | 오류 |");
                md.AppendLine("|---|---|---|---|---|---|");
                foreach (var s in stats) md.AppendLine($"| {s.Run} | {s.Sets} | {s.Accuracy} | {s.Miss} | {s.FalseAlarm} | {s.Errors} |");
                md.AppendLine();
            }
            // 닿음 세트를 맨 위에 (놓침 확인용)
            md.AppendLine("| 세트 | 강아지 | 프롬프트 | 정답 | AI | 판정 |" + (straightMode ? " 뿌리 위치 (코드) |" : "") + " 틈 (코드) | 이유 (회차별) |");
            md.AppendLine("|---|---|---|---|---|---|---|---|" + (straightMode ? "---|" : ""));
            foreach (var r in done.OrderBy(row => row.Answer == true ? 0 : 1))
            {
                var mark = r.Verdict is "틀림" or "흔들림" ? $"**{r.Verdict}**" : r.Verdict;
                var why = string.Join(" / ", r.Runs.Select(rr => (runs > 1 ? $"{rr.Run}) " : "") + (rr.Error ?? rr.Reason ?? ""))).Replace("|", "/");
                var tb = straightMode ? TailBaseOf(r) : null;
                var baseCell = tb == null ? "" : tb.Percent is { } pct ? $" {pct.ToString("0.0", inv)}% {(tb.Pass == true ? "통과" : "실패")} |" : $" 못 잼 ({tb.Error}) |";
                md.AppendLine($"| {r.Set} | {r.Dog} | {r.Prompt} | {AnswerLabel(r.Answer)} | {r.TouchSummary} | {mark} |{baseCell} {TailGapOf(r)} | {why} |");
            }
            File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));
            return mdPath;
        }
    }
}
