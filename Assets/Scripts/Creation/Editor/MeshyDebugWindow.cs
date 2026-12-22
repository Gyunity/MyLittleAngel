// 3일차: Meshy 호출을 하나씩 실행해 보는 에디터 창. 메뉴 Tools/Meshy Debug.
// 무료(잔액, 조회, 목록)는 바로 실행. 유료(생성)는 예상 크레딧과 잔액을 보여주고 확인을 받음 (run.js confirmPlan).
// 만든 작업 id는 즉시 Library/MeshyDebug/history.json에 저장 (도메인 리로드·창 닫힘에도 남음).
// 배치: 맨 위 키·잔액 → 탭 [단계별] [파이프라인 (실제)] [가짜 시험] → 공통 결과·작업 기록.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace MyLittleAngel.Creation.EditorTools
{
    public partial class MeshyDebugWindow : EditorWindow
    {
        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string HistoryPath => Path.Combine(ProjectRoot, "Library", "MeshyDebug", "history.json");
        static string RunLogPath => Path.Combine(ProjectRoot, "Tools", "meshy-test", "output", "log.json");
        static string DownloadDir => Path.Combine(ProjectRoot, "Temp", "MeshyDebug");

        static readonly string[] ListTypes = { "(전체)", "image-to-image", "multi-image-to-3d", "remesh", "rig-check", "rig" }; // 목록 API의 type 값 (생성 경로 rigging과 다름)

        [Serializable]
        class HistoryEntry
        {
            public string time, endpoint, task_id, status, note;
        }

        /// <summary>401 시험용: 창에서 입력한 키를 대신 씀 (저장하지 않음)</summary>
        class OverrideKeyProvider : IMeshyKeyProvider
        {
            public string Key;
            public bool TryGetKey(out string key, out string source)
            {
                key = Key;
                source = "디버그 창 임시 키";
                return !string.IsNullOrEmpty(key);
            }
        }

        // 상태
        readonly DevKeyProvider devKeys = new();
        readonly OverrideKeyProvider overrideKeys = new();
        bool useOverrideKey;
        string keyStatus;
        int? lastBalance;

        string taskId = "";
        int logPick;
        List<(string label, string id)> logTasks;
        int listTypeIdx;

        List<string> photos = new();
        string i2iModel = MeshyDefaults.ImageModel;
        // [단계별] image-to-image: 리깅용 프롬프트 + 이전 이미지 고치기용 프롬프트
        static readonly (string Version, string Label, string Text)[] StepPrompts =
            MeshyDefaults.R2Prompts.Concat(MeshyDefaults.EditPrompts).ToArray();
        int stepPromptIdx = MeshyDefaults.PromptIndex(MeshyDefaults.DefaultPromptVersion);
        bool i2iFixMode;      // true: 사진 대신 이전 image-to-image 작업 id를 보냄
        string fixInput = "";
        bool showPrompt;

        enum Tab { Steps, Pipeline, Fake }
        static readonly string[] TabNames = { "단계별", "파이프라인 (실제)", "가짜 시험" };
        Tab tab;
        bool showHistory = true;
        string multiInput = "", remeshInput = "", checkInput = "", rigInput = "";
        float rigHeight = MeshyDefaults.DefaultRigHeightMeters;
        bool autoPoll = true;

        bool busy;
        CancellationTokenSource cts;
        string statusLine = "";
        string errorLine = "";
        MeshyTask shown;
        string rawShown = "";
        bool showRaw;
        Vector2 scroll, rawScroll;
        List<HistoryEntry> history;

        [MenuItem("Tools/Meshy Debug")]
        static void Open() => GetWindow<MeshyDebugWindow>("Meshy Debug");

        void OnEnable()
        {
            history = LoadHistory();
            RefreshKeyStatus();
            logTasks = LoadRunLogTasks();
            RefreshJobs();
        }

        void OnDisable()
        {
            cts?.Cancel();
            ClearPreviewTextures();
        }

        IMeshyClient Client => new MeshyDirectClient(useOverrideKey ? overrideKeys : devKeys);

        void RefreshKeyStatus()
        {
            IMeshyKeyProvider p = useOverrideKey ? overrideKeys : devKeys;
            keyStatus = p.TryGetKey(out var k, out var src) ? $"{MeshyKeyUtil.Mask(k)}  ({src})" : $"키 없음  ({src})";
        }

        // ---------------- GUI ----------------
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            // 키·잔액
            EditorGUILayout.LabelField("키", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(keyStatus);
            EditorGUI.BeginChangeCheck();
            useOverrideKey = EditorGUILayout.ToggleLeft("임시 키 사용 (401 시험용, 저장 안 함)", useOverrideKey);
            if (useOverrideKey) overrideKeys.Key = EditorGUILayout.PasswordField("임시 키", overrideKeys.Key ?? "");
            if (EditorGUI.EndChangeCheck()) RefreshKeyStatus();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(busy))
                    if (GUILayout.Button("잔액 (무료)")) Run("잔액", DoBalance);
                EditorGUILayout.LabelField(lastBalance.HasValue ? $"잔액 {lastBalance}" : "", GUILayout.Width(120));
            }

            // 탭 (실행 중에도 보기만 바꾸는 건 됨)
            EditorGUILayout.Space(6);
            tab = (Tab)GUILayout.Toolbar((int)tab, TabNames);
            switch (tab)
            {
                case Tab.Steps: DrawSteps(); break;
                case Tab.Pipeline: DrawPipeline(realSlot); break;
                case Tab.Fake: DrawFakeTab(); break;
            }

            // 공통: 진행·취소, 결과
            Section("결과");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(busy ? $"실행 중: {statusLine}" : statusLine);
                using (new EditorGUI.DisabledScope(!busy))
                    if (GUILayout.Button("취소", GUILayout.Width(60))) cts?.Cancel();
            }
            if (!string.IsNullOrEmpty(errorLine)) EditorGUILayout.HelpBox(errorLine, MessageType.Error);
            if (shown != null) DrawTask(shown);

            // 공통: 기록 (접기)
            EditorGUILayout.Space(8);
            showHistory = EditorGUILayout.Foldout(showHistory, "만든 작업 기록 (Library/MeshyDebug/history.json)", true, EditorStyles.foldoutHeader);
            if (showHistory)
            {
                foreach (var h in history.AsEnumerable().Reverse().Take(10))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"{h.time}  {h.endpoint}  {h.status}", GUILayout.MinWidth(200));
                        EditorGUILayout.SelectableLabel(h.task_id, GUILayout.Height(16));
                        if (GUILayout.Button("선택", GUILayout.Width(50))) taskId = h.task_id;
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        // ---------------- [단계별] ----------------
        void DrawSteps()
        {
            using (new EditorGUI.DisabledScope(busy))
            {
                // 조회
                Section("조회 (무료)");
                taskId = EditorGUILayout.TextField("작업 id", taskId).Trim();
                if (logTasks.Count > 0)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        logPick = EditorGUILayout.Popup("log.json 작업", logPick, logTasks.Select(t => t.label).ToArray());
                        if (GUILayout.Button("선택", GUILayout.Width(50))) taskId = logTasks[logPick].id;
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(taskId)))
                    {
                        if (GUILayout.Button("GET")) Run("조회", () => DoGet(taskId));
                        if (GUILayout.Button("폴링")) Run("폴링", () => DoPoll(taskId, 0));
                    }
                    listTypeIdx = EditorGUILayout.Popup(listTypeIdx, ListTypes, GUILayout.Width(140));
                    if (GUILayout.Button("목록", GUILayout.Width(60))) Run("목록", DoList);
                }

                // 생성
                Section("생성 (유료, 실행 전 확인)");
                autoPoll = EditorGUILayout.ToggleLeft("생성 후 자동 폴링", autoPoll);

                EditorGUILayout.LabelField($"1. image-to-image 멀티뷰 ({MeshyDefaults.ImageToImageCost(i2iModel)}크레딧)", EditorStyles.miniBoldLabel);
                i2iModel = EditorGUILayout.TextField("ai_model", i2iModel);

                EditorGUI.BeginChangeCheck();
                var mode = GUILayout.Toolbar(i2iFixMode ? 1 : 0, new[] { "사진으로 새로", "이전 이미지 고치기" });
                if (EditorGUI.EndChangeCheck())
                {
                    i2iFixMode = mode == 1;
                    // 모드에 맞는 프롬프트로 바꿔 둠 (바꿀 수 있음)
                    var editIdx = Array.FindIndex(StepPrompts, p => p.Version == MeshyDefaults.EditPrompts[0].Version);
                    bool isEdit = stepPromptIdx >= MeshyDefaults.R2Prompts.Length;
                    if (i2iFixMode && !isEdit) stepPromptIdx = editIdx;
                    else if (!i2iFixMode && isEdit) stepPromptIdx = MeshyDefaults.PromptIndex(MeshyDefaults.DefaultPromptVersion);
                }

                DrawTrialContext();
                stepPromptIdx = EditorGUILayout.Popup("프롬프트", stepPromptIdx, StepPrompts.Select(p => p.Label).ToArray());
                showPrompt = EditorGUILayout.Foldout(showPrompt, "프롬프트 원문");
                if (showPrompt)
                    EditorGUILayout.SelectableLabel(StepPrompts[stepPromptIdx].Text, EditorStyles.wordWrappedMiniLabel, GUILayout.Height(90));

                if (i2iFixMode)
                {
                    EditorGUILayout.LabelField("사진 대신 input_task_id를 보냄 (generate_multi_view true). 성공한 image-to-image 작업이어야 함.", EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        fixInput = EditorGUILayout.TextField("이전 image-to-image id", fixInput).Trim();
                        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(fixInput)))
                            if (GUILayout.Button("고치기 생성", GUILayout.Width(90))) Run("image-to-image (고치기)", DoImageToImage);
                    }
                }
                else
                {
                    DrawPhotoList(MeshyDefaults.MaxReferenceImages);
                    using (new EditorGUI.DisabledScope(photos.Count == 0))
                        if (GUILayout.Button("image-to-image 생성")) Run("image-to-image", DoImageToImage);
                }

                CreateRow($"2. multi-image-to-3d ({MeshyDefaults.MultiImageTo3DCost})", "image-to-image id", ref multiInput,
                    "multi-image-to-3d", MeshyDefaults.MultiImageTo3DCost,
                    (c, id, ct) => c.CreateMultiImageTo3D(new MultiImageTo3DRequest { InputTaskId = id }, ct));
                CreateRow($"3. remesh quad 15k ({MeshyDefaults.RemeshCost})", "생성 작업 id", ref remeshInput,
                    "remesh", MeshyDefaults.RemeshCost,
                    (c, id, ct) => c.CreateRemesh(new RemeshRequest { InputTaskId = id }, ct));
                CreateRow($"4. rigging check ({MeshyDefaults.RigCheckCost})", "remesh id", ref checkInput,
                    "rigging/check", MeshyDefaults.RigCheckCost,
                    (c, id, ct) => c.CreateRigCheck(new RigCheckRequest { InputTaskId = id }, ct));
                rigHeight = EditorGUILayout.FloatField("height_meters (전체 높이)", rigHeight);
                CreateRow($"5. rigging quadruped ({MeshyDefaults.RigCost})", "remesh id", ref rigInput,
                    "rigging", MeshyDefaults.RigCost,
                    (c, id, ct) => c.CreateRig(new RigRequest { InputTaskId = id, HeightMeters = rigHeight }, ct));
            }
        }

        /// <summary>사진 목록 (단계별·파이프라인·가짜 시험 탭이 같은 목록을 씀)</summary>
        void DrawPhotoList(int max)
        {
            for (int i = 0; i < photos.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(Path.GetFileName(photos[i]));
                    if (GUILayout.Button("x", GUILayout.Width(22))) { photos.RemoveAt(i); break; }
                }
            }
            using (new EditorGUI.DisabledScope(photos.Count >= max))
                if (GUILayout.Button($"사진 추가 ({photos.Count}/{max})")) AddPhoto();
        }

        static void Section(string title)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        void CreateRow(string title, string inputLabel, ref string input, string endpoint, int cost,
            Func<IMeshyClient, string, CancellationToken, Task<MeshyCreateResult>> create)
        {
            EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                input = EditorGUILayout.TextField(inputLabel, input).Trim();
                var id = input;
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(id)))
                    if (GUILayout.Button("생성", GUILayout.Width(60)))
                        Run(endpoint, () => DoCreate(endpoint, cost, $"input_task_id={id}", ct => create(Client, id, ct)));
            }
        }

        void DrawTask(MeshyTask t)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{t.Id}  type={t.Type}");
            sb.Append($"status={t.StatusRaw}  progress={t.Progress ?? 0}%  credits={t.ConsumedCredits?.ToString() ?? "-"}");
            if (t.PrecedingTasks > 0) sb.Append($"  대기열={t.PrecedingTasks}");
            sb.AppendLine();
            if (t.ExpiresTime is { } exp)
            {
                var left = exp - DateTimeOffset.UtcNow;
                sb.AppendLine($"expires {exp.ToLocalTime():MM-dd HH:mm} ({(left.TotalSeconds > 0 ? $"{left.TotalHours:0.0}시간 남음" : "만료됨")})");
            }
            if (t.TaskError != null && !string.IsNullOrEmpty(t.TaskError.Message)) sb.AppendLine($"task_error: {t.TaskError}");
            var o = t.Output;
            if (o != null)
            {
                if (o.ImageUrls != null) sb.AppendLine($"output.image_urls: {o.ImageUrls.Count}장");
                if (o.ModelUrls?.Glb != null) sb.AppendLine("output.model_urls.glb: 있음");
                if (o.Riggable.HasValue)
                    sb.AppendLine($"riggable={o.Riggable} animatable={o.Animatable} animation_type={o.AnimationType} reasons=[{string.Join(", ", o.Reasons?.Select(r => r.Code) ?? Enumerable.Empty<string>())}]");
                if (o.RiggedCharacterGlbUrl != null) sb.AppendLine("output.rigged_character_glb_url: 있음");
                if (o.BasicAnimations?.WalkingGlbUrl != null) sb.AppendLine("output.basic_animations.walking_glb_url: 있음");
            }
            EditorGUILayout.HelpBox(sb.ToString().TrimEnd(), MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var (name, url) in ResultUrls(t))
                    using (new EditorGUI.DisabledScope(busy))
                        if (GUILayout.Button($"받기 {name}")) Run("다운로드", () => DoDownload(t.Id, name, url));
            }
            DrawTrialButtons(t);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("다음 단계 입력에 넣기")) FillNext(t);
                if (GUILayout.Button("다운로드 폴더 열기")) { Directory.CreateDirectory(DownloadDir); EditorUtility.RevealInFinder(DownloadDir); }
            }

            showRaw = EditorGUILayout.Foldout(showRaw, "원문 JSON");
            if (showRaw)
            {
                rawScroll = EditorGUILayout.BeginScrollView(rawScroll, GUILayout.Height(200));
                EditorGUILayout.TextArea(rawShown);
                EditorGUILayout.EndScrollView();
            }
        }

        static IEnumerable<(string name, string url)> ResultUrls(MeshyTask t)
        {
            var o = t.Output;
            if (o == null) yield break;
            if (o.ImageUrls != null)
                for (int i = 0; i < o.ImageUrls.Count; i++) yield return ($"view_{i + 1}", o.ImageUrls[i]);
            if (o.ModelUrls?.Glb != null) yield return ("model.glb", o.ModelUrls.Glb);
            if (o.RiggedCharacterGlbUrl != null) yield return ("rigged.glb", o.RiggedCharacterGlbUrl);
            if (o.BasicAnimations?.WalkingGlbUrl != null) yield return ("walking.glb", o.BasicAnimations.WalkingGlbUrl);
        }

        void FillNext(MeshyTask t)
        {
            switch (t.Type)
            {
                case "image-to-image": multiInput = t.Id; fixInput = t.Id; break;
                case "multi-image-to-3d":
                case "image-to-3d": remeshInput = t.Id; break;
                case "remesh": checkInput = t.Id; rigInput = t.Id; break;
                default: statusLine = $"{t.Type}는 다음 단계가 없음"; break;
            }
        }

        void AddPhoto()
        {
            var path = EditorUtility.OpenFilePanelWithFilters("사진 선택", "", new[] { "이미지", "jpg,jpeg,png" });
            if (!string.IsNullOrEmpty(path)) photos.Add(path);
        }

        // ---------------- 실행 ----------------
        async void Run(string what, Func<Task> action)
        {
            if (busy) return;
            busy = true;
            errorLine = "";
            statusLine = what;
            cts = new CancellationTokenSource();
            Repaint();
            try
            {
                await action();
            }
            catch (OperationCanceledException)
            {
                statusLine = $"{what}: 취소됨";
            }
            catch (MeshyException e)
            {
                errorLine = $"[{e.Kind}] {e.Message}\n→ {e.Hint}";
                Debug.LogWarning($"[MeshyDebug] {errorLine}");
            }
            catch (Exception e)
            {
                errorLine = e.ToString();
                Debug.LogException(e);
            }
            finally
            {
                busy = false;
                cts.Dispose();
                cts = null;
                Repaint();
            }
        }

        async Task DoBalance()
        {
            lastBalance = (await Client.GetBalance(cts.Token)).Balance;
            statusLine = $"잔액 {lastBalance}";
        }

        async Task DoGet(string id)
        {
            var r = await Client.GetTask(id, cts.Token);
            Show(r.Task);
            statusLine = $"조회: {r.Task.StatusRaw}";
        }

        async Task DoPoll(string id, int firstWait)
        {
            var progress = new Progress<MeshyTask>(t =>
            {
                Show(t);
                statusLine = $"폴링 {t.Id}: {t.StatusRaw} {t.Progress ?? 0}%{(t.PrecedingTasks > 0 ? $" (대기열 {t.PrecedingTasks})" : "")}";
                Repaint();
            });
            var task = await MeshyTaskPoller.PollUntilTerminal(Client, id, firstWait, progress, cts.Token);
            Show(task);
            UpdateHistory(task);
            statusLine = $"완료: {task.StatusRaw}, credits {task.ConsumedCredits}";
            var err = MeshyErrorClassifier.FromTask(task);
            if (err != null) errorLine = $"[{err.Kind}] {err.Message}\n→ {err.Hint}";
            else if (task.Output?.Riggable == false)
                errorLine = $"[NotRiggable] reasons: {string.Join(", ", task.Output.Reasons?.Select(r => $"{r.Code}") ?? Array.Empty<string>())}";
            else FillNext(task);
        }

        async Task DoList()
        {
            var type = listTypeIdx == 0 ? null : ListTypes[listTypeIdx];
            var list = await Client.ListTasks(type, 10, cts.Token);
            shown = null;
            rawShown = PrettyJson(list.RawJson);
            showRaw = true;
            statusLine = $"목록: {list.Tasks.Count}개 (응답 형태는 원문 JSON 확인)";
        }

        async Task DoImageToImage()
        {
            var prompt = StepPrompts[stepPromptIdx];
            var req = new ImageToImageRequest { AiModel = i2iModel, Prompt = prompt.Text, GenerateMultiView = true };
            string summary;
            if (i2iFixMode)
            {
                // 이전 이미지 고치기: 사진은 보내지 않음 (null은 직렬화에서 빠짐)
                req.ReferenceImageUrls = null;
                req.InputTaskId = fixInput;
                summary = $"이전 이미지 고치기 input_task_id={fixInput}\n멀티뷰, {i2iModel}, 프롬프트 {prompt.Version}";
            }
            else if (SendPhotosRaw)
            {
                // 시험: job input 사진은 이미 전처리본이라 파이프라인처럼 그대로 보냄 (DogCreationPipeline.BuildRequest와 같음)
                foreach (var p in photos)
                    req.ReferenceImageUrls.Add("data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(p)));
                summary = $"job {trialCtx.JobId} 사진 {photos.Count}장(전처리본 그대로), {i2iModel}, 프롬프트 {prompt.Version}";
            }
            else
            {
                foreach (var p in photos)
                {
                    var r = PhotoPreprocessor.FromFile(p);
                    Debug.Log($"[MeshyDebug] 전처리 {r}");
                    req.ReferenceImageUrls.Add(r.DataUri);
                }
                summary = $"사진 {photos.Count}장, {i2iModel}, 프롬프트 {prompt.Version}";
            }
            if (trialCtx != null) summary += "\n(시험 세트로 기록함)";
            await DoCreate("image-to-image", MeshyDefaults.ImageToImageCost(i2iModel), summary, ct => Client.CreateImageToImage(req, ct),
                id => RecordTrialRequest(id, prompt.Version, req));
        }

        /// <summary>유료 생성: 잔액 확인 → 확인 창 → 생성 → 기록 → (자동) 폴링. onCreated는 작업 id를 받은 직후 (폴링 전)</summary>
        async Task DoCreate(string endpoint, int cost, string summary, Func<CancellationToken, Task<MeshyCreateResult>> create,
            Action<string> onCreated = null)
        {
            statusLine = "잔액 확인";
            lastBalance = (await Client.GetBalance(cts.Token)).Balance;
            var msg = $"POST /{endpoint}\n{summary}\n\n예상 {cost}크레딧 (잔액 {lastBalance})\n실패한 작업은 환불됨.";
            if (cost > lastBalance) msg += "\n\n! 잔액이 예상 크레딧보다 적음";
            if (!EditorUtility.DisplayDialog("유료 요청 확인", msg, "진행", "취소"))
            {
                statusLine = "취소함. 유료 요청을 보내지 않았음.";
                return;
            }

            var entry = new HistoryEntry { time = DateTime.Now.ToString("MM-dd HH:mm:ss"), endpoint = endpoint, status = "CREATING", note = summary };
            history.Add(entry);
            // 요청 전 기록에 실패하면 보내지 않음 (응답을 잃었을 때 찾을 단서가 없으므로). 크레딧은 쓰지 않음.
            if (!TrySaveHistory(out var preErr))
            {
                history.Remove(entry);
                errorLine = $"작업 기록(history.json) 저장 실패로 POST /{endpoint}를 보내지 않음. 크레딧 안 씀. 다시 누르면 됨.\n{preErr}";
                statusLine = "요청 안 보냄 (기록 저장 실패)";
                return;
            }
            statusLine = $"POST /{endpoint}";
            MeshyCreateResult created;
            try
            {
                created = await create(cts.Token);
            }
            catch (MeshyException e)
            {
                entry.status = e.PossiblyCreated ? "NO_RESPONSE(목록 확인)" : $"CREATE_ERROR {e.Kind}";
                TrySaveHistory(out _);
                throw;
            }

            // 요청이 나간 뒤: id를 먼저 화면·콘솔·입력칸에 남기고, 기록 저장은 그다음 (실패해도 예외 없이 계속)
            entry.task_id = created.TaskId;
            entry.status = "CREATED";
            taskId = created.TaskId;
            statusLine = $"생성됨: {created.TaskId}";
            Debug.Log($"[MeshyDebug] {endpoint} task id: {created.TaskId}");
            onCreated?.Invoke(created.TaskId);
            if (!TrySaveHistory(out var postErr))
            {
                errorLine = $"요청은 나갔고 작업 id는 {created.TaskId} ({endpoint}). history.json 저장만 실패함 (창에는 남아 있고 다음 저장 때 다시 씀).\n{postErr}";
                Debug.LogError($"[MeshyDebug] 기록 저장 실패. {endpoint} task id: {created.TaskId}\n{postErr}");
            }

            if (autoPoll) await DoPoll(created.TaskId, created.RetryAfterSec ?? MeshyDefaults.DefaultPollSec);
        }

        async Task DoDownload(string id, string name, string url)
        {
            var ext = Path.GetExtension(new Uri(url).AbsolutePath);
            var file = Path.Combine(DownloadDir, id, Path.HasExtension(name) ? name : name + (string.IsNullOrEmpty(ext) ? ".png" : ext));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var part = file + ".part";
            using (var req = new UnityWebRequest(url, "GET") { downloadHandler = new DownloadHandlerFile(part), timeout = 300 })
            {
                using (cts.Token.Register(() => req.Abort()))
                    await req.SendWebRequest();
                cts.Token.ThrowIfCancellationRequested();
                if (req.result != UnityWebRequest.Result.Success)
                    throw new Exception($"다운로드 실패: {req.responseCode} {req.error} (URL 만료면 GET으로 다시 조회)");
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            statusLine = $"저장: {file}";
            Debug.Log($"[MeshyDebug] 저장 {file}");
        }

        void Show(MeshyTask t)
        {
            shown = t;
            rawShown = PrettyJson(t.RawJson);
        }

        void UpdateHistory(MeshyTask t)
        {
            var h = history.LastOrDefault(x => x.task_id == t.Id);
            if (h == null) return;
            if (h.status == t.StatusRaw) return; // 폴링마다 다시 쓰지 않음
            h.status = t.StatusRaw;
            if (!TrySaveHistory(out var err))
                Debug.LogWarning($"[MeshyDebug] 상태 기록 저장 실패 ({t.Id} {t.StatusRaw}). 다음 저장 때 다시 씀.\n{err}");
        }

        static string PrettyJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            try { return JToken.Parse(json).ToString(Formatting.Indented); }
            catch { return json; }
        }

        // ---------------- 파일 ----------------
        static List<HistoryEntry> LoadHistory()
        {
            try
            {
                if (File.Exists(HistoryPath))
                    return JsonConvert.DeserializeObject<List<HistoryEntry>>(File.ReadAllText(HistoryPath)) ?? new();
            }
            catch (Exception e) { Debug.LogWarning($"[MeshyDebug] history.json 읽기 실패: {e.Message}"); }
            return new();
        }

        /// <summary>
        /// history.json 저장. 예외를 던지지 않음.
        /// 예전 SaveHistory는 고정 이름 .tmp를 쓰자마자 File.Replace를 한 번만 시도해서, 백신(MsMpEng) 등이 방금 쓴 .tmp를
        /// 잠깐 열고 있으면 IOException(sharing violation)으로 바로 실패했음. 창 안 저장은 busy 플래그·메인 스레드라 겹치지 않음.
        /// 파이프라인 job.json과 같은 AtomicFile(매번 다른 .tmp 이름, 최대 약 2초 재시도)을 쓰고, 그래도 안 되면 직접 덮어씀.
        /// </summary>
        bool TrySaveHistory(out string error)
        {
            error = null;
            string json;
            try { json = JsonConvert.SerializeObject(history, Formatting.Indented); }
            catch (Exception e) { error = e.Message; return false; }

            try
            {
                AtomicFile.WriteAllText(HistoryPath, json);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // 마지막 수단: 원자적이진 않지만 .tmp를 거치지 않고 바로 씀
                try
                {
                    File.WriteAllText(HistoryPath, json);
                    Debug.LogWarning($"[MeshyDebug] history.json 교체가 계속 막혀 직접 덮어씀: {e.Message}");
                    return true;
                }
                catch (Exception e2)
                {
                    error = $"{e.Message} / 직접 쓰기도 실패: {e2.Message}";
                    return false;
                }
            }
        }

        /// <summary>run.js log.json에서 작업 id 목록 (무료 조회 시험용)</summary>
        static List<(string, string)> LoadRunLogTasks()
        {
            var result = new List<(string, string)>();
            try
            {
                if (!File.Exists(RunLogPath)) return result;
                var log = JObject.Parse(File.ReadAllText(RunLogPath).TrimStart('﻿'));
                var seen = new HashSet<string>();
                foreach (var run in (log["runs"] as JArray ?? new JArray()).Reverse())
                foreach (var t in run["tasks"] as JArray ?? new JArray())
                {
                    var id = (string)t["task_id"];
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                    var route = (string)run["route"];
                    // Popup에서 '/'는 하위 메뉴가 되므로 쓰지 않음
                    result.Add(($"{run["dog"]} {run["step"]}{(route != null ? " " + route : "")} · {t["label"]} · {t["status"]} · {id.Substring(0, Math.Min(8, id.Length))}", id));
                }
            }
            catch (Exception e) { Debug.LogWarning($"[MeshyDebug] log.json 읽기 실패: {e.Message}"); }
            return result;
        }
    }
}
