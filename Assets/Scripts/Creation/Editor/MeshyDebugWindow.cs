// 3일차: Meshy 호출을 하나씩 실행해 보는 에디터 창. 메뉴 Tools/Meshy Debug.
// 무료(잔액, 조회, 목록)는 바로 실행. 유료(생성)는 예상 크레딧과 잔액을 보여주고 확인을 받음 (run.js confirmPlan).
// 만든 작업 id는 즉시 Library/MeshyDebug/history.json에 저장 (도메인 리로드·창 닫힘에도 남음).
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

        static readonly string[] ListTypes = { "(전체)", "image-to-image", "multi-image-to-3d", "remesh", "rigging" };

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

            using (new EditorGUI.DisabledScope(busy))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("잔액 (무료)")) Run("잔액", DoBalance);
                    EditorGUILayout.LabelField(lastBalance.HasValue ? $"잔액 {lastBalance}" : "", GUILayout.Width(120));
                }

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
                for (int i = 0; i < photos.Count; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(Path.GetFileName(photos[i]));
                        if (GUILayout.Button("x", GUILayout.Width(22))) { photos.RemoveAt(i); break; }
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(photos.Count >= MeshyDefaults.MaxReferenceImages))
                        if (GUILayout.Button("사진 추가")) AddPhoto();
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

            DrawPipeline();

            // 진행·취소
            Section("결과");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(busy ? $"실행 중: {statusLine}" : statusLine);
                using (new EditorGUI.DisabledScope(!busy))
                    if (GUILayout.Button("취소", GUILayout.Width(60))) cts?.Cancel();
            }
            if (!string.IsNullOrEmpty(errorLine)) EditorGUILayout.HelpBox(errorLine, MessageType.Error);
            if (shown != null) DrawTask(shown);

            // 기록
            Section("만든 작업 기록 (Library/MeshyDebug/history.json)");
            foreach (var h in history.AsEnumerable().Reverse().Take(10))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"{h.time}  {h.endpoint}  {h.status}", GUILayout.MinWidth(200));
                    EditorGUILayout.SelectableLabel(h.task_id, GUILayout.Height(16));
                    if (GUILayout.Button("선택", GUILayout.Width(50))) taskId = h.task_id;
                }
            }

            EditorGUILayout.EndScrollView();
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
                case "image-to-image": multiInput = t.Id; break;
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
            var req = new ImageToImageRequest { AiModel = i2iModel };
            foreach (var p in photos)
            {
                var r = PhotoPreprocessor.FromFile(p);
                Debug.Log($"[MeshyDebug] 전처리 {r}");
                req.ReferenceImageUrls.Add(r.DataUri);
            }
            await DoCreate("image-to-image", MeshyDefaults.ImageToImageCost(i2iModel),
                $"사진 {photos.Count}장, {i2iModel}", ct => Client.CreateImageToImage(req, ct));
        }

        /// <summary>유료 생성: 잔액 확인 → 확인 창 → 생성 → 기록 → (자동) 폴링</summary>
        async Task DoCreate(string endpoint, int cost, string summary, Func<CancellationToken, Task<MeshyCreateResult>> create)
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
            SaveHistory();
            statusLine = $"POST /{endpoint}";
            MeshyCreateResult created;
            try
            {
                created = await create(cts.Token);
            }
            catch (MeshyException e)
            {
                entry.status = e.PossiblyCreated ? "NO_RESPONSE(목록 확인)" : $"CREATE_ERROR {e.Kind}";
                SaveHistory();
                throw;
            }
            entry.task_id = created.TaskId;
            entry.status = "CREATED";
            SaveHistory();
            taskId = created.TaskId;
            statusLine = $"생성됨: {created.TaskId}";
            Debug.Log($"[MeshyDebug] {endpoint} task id: {created.TaskId}");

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
            h.status = t.StatusRaw;
            SaveHistory();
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

        void SaveHistory()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath));
            var tmp = HistoryPath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(history, Formatting.Indented));
            if (File.Exists(HistoryPath)) File.Replace(tmp, HistoryPath, null);
            else File.Move(tmp, HistoryPath);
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
