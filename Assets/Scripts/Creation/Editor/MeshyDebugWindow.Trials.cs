// Meshy Debug 창: 꼬리 수정·이미지 프롬프트 시험 세트 (12/22). 저장 형식은 TailTrials.cs.
// 흐름 (모두 단계별 탭, 유료 요청은 기존 확인 창을 거침):
//   1. 파이프라인 탭 job 화면 "이 job 사진으로 다시 만들기 시험" → 단계별 탭에 job 사진·프롬프트(v3f/v3h)를 채움 (요청 안 보냄)
//   2. 'image-to-image 생성'(6) → 성공하면 결과 칸의 '시험 세트로 저장'(다운로드, 무료) → trials/{폴더}
//   3. 저장한 세트의 "이 결과에 tail-detach 걸기" → 고치기 모드 채움 → '고치기 생성'(6) → '시험 세트로 저장'
//   꼬리 판단은 하지 않음: 판단 결과와 상관없이 tail-detach를 걸 수 있음.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace MyLittleAngel.Creation.EditorTools
{
    public partial class MeshyDebugWindow
    {
        static string TrialRequestsPath => Path.Combine(ProjectRoot, "Library", "MeshyDebug", "trial-requests.json");

        /// <summary>단계별 탭에 채운 시험 문맥 (요청을 보낼 때 이 값으로 trial 요청을 기록)</summary>
        class TrialContext
        {
            public string Kind;          // TailTrial.KindRegen / KindEdit
            public string JobId, JobDir;
            public List<string> Photos;  // regen: job input 사진 (절대 경로)
            public string BaseTrial;     // edit: 입력 작업을 만든 trial 폴더
            public string BaseTaskId;    // edit: 그 trial의 작업 id
        }

        /// <summary>시험으로 보낸 image-to-image 요청. 작업 id → 내용. 창이 다시 열려도 저장할 수 있게 파일에 둠</summary>
        class TrialRequest
        {
            public string kind, sourceJob, prompt, imageModel, inputTaskId, baseTrial, savedTrial;
            public List<string> photos;
        }

        TrialContext trialCtx;
        Dictionary<string, TrialRequest> trialRequests;
        Dictionary<string, TrialRequest> TrialRequests => trialRequests ??= LoadTrialRequests();

        static Dictionary<string, TrialRequest> LoadTrialRequests()
        {
            try
            {
                if (File.Exists(TrialRequestsPath))
                    return JsonConvert.DeserializeObject<Dictionary<string, TrialRequest>>(File.ReadAllText(TrialRequestsPath)) ?? new();
            }
            catch (Exception e) { Debug.LogWarning($"[MeshyDebug] trial-requests.json 읽기 실패: {e.Message}"); }
            return new();
        }

        void SaveTrialRequests()
        {
            try { AtomicFile.WriteAllText(TrialRequestsPath, JsonConvert.SerializeObject(TrialRequests, Formatting.Indented)); }
            catch (Exception e) { Debug.LogWarning($"[MeshyDebug] trial-requests.json 저장 실패: {e.Message}"); }
        }

        // ---------- 채우기 (요청 안 보냄) ----------

        /// <summary>job 화면: 이 job의 input 사진으로 리깅용 이미지를 다시 만드는 시험을 단계별 탭에 채움</summary>
        /// <param name="promptVersion">처음 골라 둘 R2 프롬프트 (null = 기본값 v3f). 창에서 바꿀 수 있음</param>
        void PrepareRegenTrial(DogCreationJob j, string promptVersion = null)
        {
            var files = j.InputPhotos();
            if (files.Length == 0)
            {
                errorLine = $"job {j.DogId}에 input 사진이 없음";
                return;
            }
            i2iFixMode = false;
            photos.Clear();
            photos.AddRange(files);
            var version = promptVersion ?? MeshyDefaults.DefaultPromptVersion;
            stepPromptIdx = MeshyDefaults.PromptIndex(version);
            i2iModel = j.ImageModel ?? MeshyDefaults.ImageModel;
            // 이 이미지로 단계별 탭에서 리깅까지 이어 갈 때 job과 같은 높이를 쓰게 (12/22: v3i2 → 3D 시험)
            if (j.HeightMeters > 0) rigHeight = j.HeightMeters;
            showPrompt = true;
            trialCtx = new TrialContext { Kind = TailTrial.KindRegen, JobId = j.DogId, JobDir = j.Dir, Photos = files.ToList() };
            tab = Tab.Steps;
            statusLine = $"시험 준비: job {j.DogId} 사진 {files.Length}장(전처리본 그대로), {i2iModel}, 프롬프트 {version} 골라 둠 " +
                         $"(창에서 v3f/v3h/v3h2/v3i/v3i2/v3i3/v3i4/v3i5로 바꿀 수 있음). 'image-to-image 생성'을 누르면 확인 창이 뜸 ({MeshyDefaults.ImageToImageCost(i2iModel)}크레딧)";
        }

        /// <summary>저장한 trial의 작업에 수정 프롬프트(기본 tail-detach)를 거는 고치기 모드를 채움</summary>
        void PrepareEditOnTrial(TailTrial t, string editVersion)
        {
            var idx = Array.FindIndex(StepPrompts, p => p.Version == editVersion);
            if (idx < 0) { errorLine = $"수정 프롬프트 없음: {editVersion}"; return; }
            i2iFixMode = true;
            fixInput = t.TaskId;
            stepPromptIdx = idx;
            i2iModel = t.ImageModel ?? MeshyDefaults.ImageModel;
            showPrompt = true;
            trialCtx = new TrialContext { Kind = TailTrial.KindEdit, JobId = t.SourceJob, BaseTrial = t.Folder, BaseTaskId = t.TaskId };
            tab = Tab.Steps;
            statusLine = $"고치기 준비: trial {t.Folder} (작업 {t.TaskId}) → {editVersion}. '고치기 생성'을 누르면 확인 창이 뜸";
        }

        // ---------- 단계별 탭 표시 ----------

        void DrawTrialContext()
        {
            if (trialCtx == null) return;
            var what = trialCtx.Kind == TailTrial.KindRegen
                ? $"job {trialCtx.JobId} 사진으로 다시 만들기 (사진 목록이 job 사진 그대로면 전처리 없이 보냄)"
                : $"trial {trialCtx.BaseTrial ?? "-"}의 작업을 고치기 (job {trialCtx.JobId})";
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.HelpBox($"시험 세트 기록 중: {what}. 성공하면 결과 칸의 '시험 세트로 저장'으로 trials/에 저장.", MessageType.Info);
                if (GUILayout.Button("해제", GUILayout.Width(50), GUILayout.Height(38))) trialCtx = null;
            }
        }

        /// <summary>DoImageToImage에서: 지금 요청이 시험 문맥이면 사진을 job 전처리본 그대로 보낼지</summary>
        bool SendPhotosRaw => trialCtx?.Kind == TailTrial.KindRegen && trialCtx.Photos != null && trialCtx.Photos.SequenceEqual(photos);

        /// <summary>요청이 나간 직후(작업 id를 받은 때) 시험 요청을 기록</summary>
        void RecordTrialRequest(string createdId, string promptVersion, ImageToImageRequest req)
        {
            if (trialCtx == null || string.IsNullOrEmpty(createdId)) return;
            var r = new TrialRequest
            {
                kind = i2iFixMode ? TailTrial.KindEdit : TailTrial.KindRegen,
                sourceJob = trialCtx.JobId,
                prompt = promptVersion,
                imageModel = req.AiModel,
            };
            if (i2iFixMode)
            {
                r.inputTaskId = req.InputTaskId;
                r.baseTrial = req.InputTaskId == trialCtx.BaseTaskId ? trialCtx.BaseTrial : null;
            }
            else
            {
                // job 폴더 안 사진은 job 기준 상대 경로로
                r.photos = photos.Select(p => trialCtx.JobDir != null && Path.GetFullPath(p).StartsWith(Path.GetFullPath(trialCtx.JobDir), StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(trialCtx.JobDir, p).Replace('\\', '/') : p).ToList();
            }
            TrialRequests[createdId] = r;
            SaveTrialRequests();
        }

        /// <summary>결과 칸(DrawTask): 시험으로 보낸 image-to-image 작업이면 저장·다음 시험 버튼</summary>
        void DrawTrialButtons(MeshyTask t)
        {
            if (t.Type != "image-to-image" || !TrialRequests.TryGetValue(t.Id, out var req)) return;
            var saved = req.savedTrial != null ? TailTrials.Find(req.savedTrial) : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (saved == null)
                {
                    using (new EditorGUI.DisabledScope(busy || t.Status != MeshyTaskStatus.Succeeded || t.Output?.ImageUrls == null))
                        if (GUILayout.Button($"시험 세트로 저장 ({(req.kind == TailTrial.KindEdit ? $"고치기 {req.prompt}" : $"{req.prompt} 재생성")}, 다운로드만·무료)"))
                            Run("시험 세트 저장", () => DoSaveTrial(t, req));
                }
                else
                {
                    EditorGUILayout.LabelField($"시험 세트 저장됨: trials/{saved.Folder}", EditorStyles.miniLabel);
                    if (GUILayout.Button("폴더", GUILayout.Width(50))) EditorUtility.RevealInFinder(Path.Combine(saved.Dir, TailTrials.FileName));
                    if (!saved.IsEdit && GUILayout.Button($"이 결과에 {MeshyDefaults.TailDetachVersion} 걸기 (채우기만)", GUILayout.Width(230)))
                        PrepareEditOnTrial(saved, MeshyDefaults.TailDetachVersion);
                }
            }
        }

        async Task DoSaveTrial(MeshyTask t, TrialRequest req)
        {
            // 다운로드 URL은 시간이 지나면 바뀌므로 저장 직전에 다시 조회 (무료)
            var fresh = (await Client.GetTask(t.Id, cts.Token)).Task;
            Show(fresh);
            var urls = fresh.Output?.ImageUrls;
            if (fresh.Status != MeshyTaskStatus.Succeeded || urls == null || urls.Count == 0)
                throw new InvalidOperationException($"작업 {t.Id}가 성공 상태가 아니거나 image_urls가 없음 ({fresh.StatusRaw})");

            var trial = new TailTrial
            {
                Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Kind = req.kind,
                SourceJob = req.sourceJob,
                Prompt = req.prompt,
                ImageModel = req.imageModel,
                TaskId = t.Id,
                InputTaskId = req.inputTaskId,
                BaseTrial = req.baseTrial,
                Photos = req.photos,
                Dir = TailTrials.NewDir(req.sourceJob, req.kind == TailTrial.KindEdit ? req.prompt : req.prompt + "-regen"),
            };
            Directory.CreateDirectory(trial.Dir);
            for (int i = 0; i < urls.Count; i++)
            {
                var ext = Path.GetExtension(new Uri(urls[i]).AbsolutePath);
                var name = $"view_{i + 1}{(string.IsNullOrEmpty(ext) ? ".png" : ext)}";
                statusLine = $"시험 세트 받는 중 {i + 1}/{urls.Count}";
                Repaint();
                await DownloadTo(urls[i], Path.Combine(trial.Dir, name));
                trial.Images.Add(name);
            }
            TailTrials.Save(trial);
            TailTrials.AppendAnswerCandidate(trial);
            req.savedTrial = trial.Folder;
            SaveTrialRequests();
            statusLine = $"시험 세트 저장: trials/{trial.Folder} (정답표 후보 줄 추가). Tools/Tail Check Test에서 원본과 나란히 볼 수 있음";
            Debug.Log($"[MeshyDebug] {statusLine}");
        }

        async Task DownloadTo(string url, string file)
        {
            var part = file + ".part";
            using (var req = new UnityWebRequest(url, "GET") { downloadHandler = new DownloadHandlerFile(part), timeout = 300 })
            {
                using (cts.Token.Register(() => req.Abort()))
                    await req.SendWebRequest();
                cts.Token.ThrowIfCancellationRequested();
                if (req.result != UnityWebRequest.Result.Success)
                    throw new Exception($"다운로드 실패: {req.responseCode} {req.error}");
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
        }

        /// <summary>job 화면: 저장된 이미지 작업의 만료 시각 (job.json 기준, 네트워크 없음)</summary>
        static string ExpiryNote(StageRecord r, out bool expired)
        {
            expired = false;
            if (MeshyTask.ToTime(r.ExpiresAt) is not { } t) return "만료 시각 기록 없음";
            expired = t <= DateTimeOffset.UtcNow;
            return expired ? $"만료됨 ({t.ToLocalTime():MM-dd HH:mm}, job.json 기준)" : $"만료 {t.ToLocalTime():MM-dd HH:mm}";
        }
    }
}
