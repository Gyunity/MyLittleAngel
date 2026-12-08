// 4일차: Meshy Debug 창의 "파이프라인 시험" 칸.
// 가짜: FakeMeshyClient (크레딧 없음, 서버 상태는 Temp/MeshyFake/state.json, job은 Temp/MeshyFakeDogs/dogs/{id}/)
// 실제: MeshyDirectClient (유료). 시작 47, 진행 41, 다시 만들기 6크레딧을 확인 창으로 묻고, job은 persistentDataPath/dogs/{id}/
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.EditorTools
{
    public partial class MeshyDebugWindow
    {
        static string FakeDogsBase => Path.Combine(ProjectRoot, "Temp", "MeshyFakeDogs");

        static readonly string[] InjectNames =
        {
            "없음 (정상)",
            "생성 server_error 1회 (자동 재시도)",
            "생성 server_error 계속",
            "생성 invalid_input (재시도 안 함)",
            "리메시 POST 응답 없음 (서버엔 생성됨)",
            "리메시 POST 응답 없음 (서버엔 없음)",
            "리메시 응답 없음 + 목록 실패 (중지 → 이어하기)",
            "리메시 402 1회 (중지 → 이어하기)",
            "riggable=false",
            "리깅 422",
            "walking URL 만료 1회",
            "walking URL 계속 깨짐",
        };

        // 상태 (도메인 리로드 때 사라짐 = 앱 재시작. 이어하기 목록에서 다시 불러옴)
        bool pipeFake = true;
        FakeMeshyClient fake;
        float fakeSeconds = 5f;
        int fakeBalance = 977;
        int injectIdx;
        int expireStageIdx;
        DogCreationPipeline pipeline;
        DogCreationJob job;
        PipelineProgress pipeProgress;
        bool hasPipeProgress;
        List<DogCreationJob> jobList = new();
        int jobPick;
        string pipeCheckLine;
        Texture2D[] previewTex = Array.Empty<Texture2D>();
        string previewKey;

        FakeMeshyClient Fake => fake ??= new FakeMeshyClient();
        string PipeBaseDir => pipeFake ? FakeDogsBase : Application.persistentDataPath;
        DogCreationPipeline Pipe => pipeline ??= NewPipeline();

        DogCreationPipeline NewPipeline()
        {
            IMeshyClient c = pipeFake ? Fake : Client;
            var p = new DogCreationPipeline(c, new PipelineOptions
            {
                BaseDir = PipeBaseDir,
                ConfirmSpend = pipeFake ? null : ConfirmSpendDialog,
            });
            p.Progress += pr =>
            {
                pipeProgress = pr;
                hasPipeProgress = true;
                statusLine = $"파이프라인: {pr}";
                Repaint();
            };
            p.JobChanged += j =>
            {
                job = j;
                Repaint();
            };
            return p;
        }

        static Task<bool> ConfirmSpendDialog(SpendPlan plan)
        {
            var msg = plan.ToString();
            if (plan.Balance < plan.Credits) msg += "\n\n! 잔액이 예상 크레딧보다 적음";
            return Task.FromResult(EditorUtility.DisplayDialog("유료 요청 확인 (실제 Meshy)", msg, "진행", "취소"));
        }

        void RefreshJobs()
        {
            jobList = DogCreationJob.ListAll(PipeBaseDir);
            jobPick = Mathf.Clamp(jobPick, 0, Math.Max(0, jobList.Count - 1));
        }

        // ---------------- GUI ----------------
        void DrawPipeline()
        {
            Section("파이프라인 시험 (4일차, R2)");

            using (new EditorGUI.DisabledScope(busy))
            {
                EditorGUI.BeginChangeCheck();
                var pick = GUILayout.Toolbar(pipeFake ? 0 : 1, new[] { "가짜 (크레딧 없음)", "실제 Meshy (유료)" });
                if (EditorGUI.EndChangeCheck())
                {
                    pipeFake = pick == 0;
                    pipeline = null;
                    job = null;
                    hasPipeProgress = false;
                    RefreshJobs();
                }

                if (pipeFake) DrawFakeControls();
                else EditorGUILayout.HelpBox("실제 Meshy 호출: 시작 47, 진행 41, 다시 만들기 6크레딧. 유료 요청마다 확인 창이 뜸.\njob 위치: persistentDataPath/dogs/{id}/", MessageType.Warning);

                EditorGUILayout.LabelField($"사진: 위 '생성' 칸의 목록 {photos.Count}장 사용 (1~3장), height_meters {rigHeight}", EditorStyles.miniLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(photos.Count < 1 || photos.Count > 3))
                        if (GUILayout.Button("시작")) Run("파이프라인 시작", DoPipeStart);
                    using (new EditorGUI.DisabledScope(job?.State != JobState.AwaitingConfirm))
                        if (GUILayout.Button("진행")) Run("진행", () => Pipe.ConfirmAsync(job, cts.Token));
                    using (new EditorGUI.DisabledScope(job == null || job.State == JobState.Done))
                        if (GUILayout.Button("다시 만들기")) Run("다시 만들기", () => Pipe.RegenerateAsync(job, cts.Token));
                    using (new EditorGUI.DisabledScope(job == null))
                        if (GUILayout.Button("이어하기")) Run("이어하기", () => Pipe.RunAsync(job, cts.Token));
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (jobList.Count > 0)
                    {
                        jobPick = EditorGUILayout.Popup("job", jobPick, jobList.Select(j => $"{j.DogId}  {j.State}").ToArray());
                        if (GUILayout.Button("불러오기", GUILayout.Width(70)))
                        {
                            job = DogCreationJob.Load(jobList[jobPick].Dir);
                            hasPipeProgress = false;
                        }
                    }
                    else EditorGUILayout.LabelField("저장된 job 없음");
                    if (GUILayout.Button("새로고침", GUILayout.Width(70))) RefreshJobs();
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("앱 재시작 흉내")) SimulateRestart();
                    using (new EditorGUI.DisabledScope(job == null))
                        if (GUILayout.Button("폐기")) DiscardJob();
                    if (GUILayout.Button("폴더 열기"))
                    {
                        var dir = job?.Dir ?? DogCreationJob.DogsDir(PipeBaseDir);
                        Directory.CreateDirectory(dir);
                        EditorUtility.RevealInFinder(dir);
                    }
                }
            }

            using (new EditorGUI.DisabledScope(!busy))
                if (GUILayout.Button("중지 (job 저장, 이어하기 가능)")) cts?.Cancel();

            if (job != null) DrawJob(job);

            using (new EditorGUI.DisabledScope(busy))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("전체 시나리오 점검 (가짜, 21개)")) Run("가짜 시나리오 점검", DoFakeCheck);
                    EditorGUILayout.LabelField(pipeCheckLine ?? "", GUILayout.MinWidth(150));
                }
            }
        }

        void DrawFakeControls()
        {
            var sc = Fake.Scenario;
            EditorGUILayout.LabelField($"가짜 서버: 잔액 {Fake.Balance}, 작업 {Fake.TaskCount}개, {Fake.Stats}", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                fakeSeconds = EditorGUILayout.FloatField("단계 소요(초)", fakeSeconds);
                fakeBalance = EditorGUILayout.IntField("잔액", fakeBalance);
            }
            injectIdx = EditorGUILayout.Popup("주입", injectIdx, InjectNames);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("시나리오 적용")) ApplyInject(false);
                if (GUILayout.Button("가짜 서버 초기화")) ApplyInject(true);
            }
            EditorGUILayout.LabelField($"현재: 소요 {sc.StageSeconds}초, 실패1회[{string.Join(",", sc.FailOnce.Keys)}] 실패계속[{string.Join(",", sc.FailAlways.Keys)}] " +
                $"응답없음[{string.Join(",", sc.PostNoResponse.Keys)}] 402[{string.Join(",", sc.Http402Once)}] riggable={!sc.NotRiggable} 422={sc.RigPoseFailed422} " +
                $"URL깨짐={sc.BrokenUrlType ?? "-"}{(sc.BrokenUrlAlways ? "(계속)" : "")} 목록실패={sc.ListFailOnce}", EditorStyles.wordWrappedMiniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                expireStageIdx = EditorGUILayout.Popup("작업 만료", expireStageIdx, StageNames.All);
                using (new EditorGUI.DisabledScope(job?.Stage(StageNames.All[expireStageIdx]).TaskId == null))
                    if (GUILayout.Button("현재 job의 이 단계 만료", GUILayout.Width(160)))
                    {
                        var id = job.Stage(StageNames.All[expireStageIdx]).TaskId;
                        Fake.ExpireTask(id);
                        statusLine = $"가짜 작업 만료: {id}. '이어하기'로 확인";
                    }
            }
        }

        void ApplyInject(bool reset)
        {
            var sc = reset ? new FakeScenario() : Fake.Scenario;
            sc.FailOnce.Clear();
            sc.FailAlways.Clear();
            sc.PostNoResponse.Clear();
            sc.Http402Once.Clear();
            sc.NotRiggable = sc.RigPoseFailed422 = sc.BrokenUrlAlways = sc.ListFailOnce = false;
            sc.BrokenUrlType = null;
            sc.StageSeconds = Mathf.Max(0.1f, fakeSeconds);
            sc.RetryAfterSec = 1;
            sc.LatencyMs = 50;

            switch (injectIdx)
            {
                case 1: sc.FailOnce[FakeTypes.MultiImageTo3D] = "server_error"; break;
                case 2: sc.FailAlways[FakeTypes.MultiImageTo3D] = "server_error"; break;
                case 3: sc.FailAlways[FakeTypes.MultiImageTo3D] = "invalid_input"; break;
                case 4: sc.PostNoResponse[FakeTypes.Remesh] = true; break;
                case 5: sc.PostNoResponse[FakeTypes.Remesh] = false; break;
                case 6: sc.PostNoResponse[FakeTypes.Remesh] = true; sc.ListFailOnce = true; break;
                case 7: sc.Http402Once.Add(FakeTypes.Remesh); break;
                case 8: sc.NotRiggable = true; break;
                case 9: sc.RigPoseFailed422 = true; break;
                case 10: sc.BrokenUrlType = FakeTypes.Rig; break;
                case 11: sc.BrokenUrlType = FakeTypes.Rig; sc.BrokenUrlAlways = true; break;
            }

            if (reset)
            {
                Fake.Reset(sc, fakeBalance);
                statusLine = "가짜 서버 초기화 (작업·호출 횟수 비움)";
            }
            else
            {
                Fake.Balance = fakeBalance; // 저장 포함
                statusLine = $"시나리오 적용: {InjectNames[injectIdx]}";
            }
        }

        void DrawJob(DogCreationJob j)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField($"job {j.DogId}   {j.State}{(j.Confirmed ? " (확인함)" : "")}   사진 {j.PhotoCount}장   height {j.HeightMeters}", EditorStyles.boldLabel);

            float preview = hasPipeProgress && pipeProgress.Phase == PipelinePhase.Preview ? pipeProgress.Percent
                : j.Stage(StageNames.ImageToImage).Status == "SUCCEEDED" && j.PreviewImages.Count > 0 ? 100 : 0;
            float build = hasPipeProgress && pipeProgress.Phase == PipelinePhase.Build ? pipeProgress.Percent
                : j.State == JobState.Done ? 100 : 0;
            var msg = hasPipeProgress ? pipeProgress.Message + (pipeProgress.QueuePosition > 0 ? $" (대기열 {pipeProgress.QueuePosition}번째)" : "") : "";
            Bar(preview, $"리깅용 이미지 {preview:0}%{(hasPipeProgress && pipeProgress.Phase == PipelinePhase.Preview ? "  " + msg : "")}");
            Bar(build, $"3D·리깅 {build:0}%{(hasPipeProgress && pipeProgress.Phase == PipelinePhase.Build ? "  " + msg : "")}");

            foreach (var name in StageNames.All)
            {
                var r = j.Stage(name);
                var id = r.TaskId == null ? "-" : r.TaskId.Length > 12 ? r.TaskId.Substring(0, 12) : r.TaskId;
                var line = $"{name,-18} {r.Mode ?? "-",-6} {id,-13} {r.Status ?? "-"} {r.Progress}%";
                if (r.RetryCount > 0) line += $"  재시도(이전 {r.RetryOf})";
                if (r.Error != null) line += $"  ! {r.Error}";
                EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
            }
            if (j.Riggable == false)
                EditorGUILayout.LabelField($"riggable=false  reasons [{string.Join(", ", j.RigReasons ?? new List<string>())}]", EditorStyles.miniLabel);
            if (j.LastError != null)
                EditorGUILayout.HelpBox(j.LastError.ToString(), j.State == JobState.Paused ? MessageType.Warning : MessageType.Error);
            if (j.State == JobState.Done)
                EditorGUILayout.LabelField($"모델: {j.ModelFile}", EditorStyles.miniLabel);

            DrawPreviews(j);
        }

        static void Bar(float percent, string label)
        {
            var r = EditorGUILayout.GetControlRect(false, 18);
            EditorGUI.ProgressBar(r, Mathf.Clamp01(percent / 100f), label);
        }

        void DrawPreviews(DogCreationJob j)
        {
            var files = j.PreviewFiles();
            var key = string.Join("|", files.Select(f => File.Exists(f) ? f + File.GetLastWriteTimeUtc(f).Ticks : f));
            if (key != previewKey)
            {
                previewKey = key;
                ClearPreviewTextures();
                previewTex = files.Where(File.Exists).Select(f =>
                {
                    var t = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                    t.LoadImage(File.ReadAllBytes(f));
                    return t;
                }).ToArray();
            }
            if (previewTex.Length == 0) return;

            EditorGUILayout.LabelField(j.State == JobState.AwaitingConfirm ? "리깅용 이미지 확인: '진행' 또는 '다시 만들기'" : "리깅용 이미지", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var t in previewTex)
                {
                    var r = GUILayoutUtility.GetRect(128, 128, GUILayout.Width(128), GUILayout.Height(128));
                    GUI.DrawTexture(r, t, ScaleMode.ScaleToFit);
                }
                GUILayout.FlexibleSpace();
            }
        }

        void ClearPreviewTextures()
        {
            foreach (var t in previewTex)
                if (t != null) Object.DestroyImmediate(t);
            previewTex = Array.Empty<Texture2D>();
            previewKey = null;
        }

        // ---------------- 실행 ----------------
        async Task DoPipeStart()
        {
            pipeline = NewPipeline();
            hasPipeProgress = false;
            try
            {
                await pipeline.StartAsync(photos.ToList(), rigHeight, cts.Token);
            }
            finally
            {
                RefreshJobs();
            }
        }

        void SimulateRestart()
        {
            // 파이프라인·가짜 클라이언트 객체를 버리고 job.json과 가짜 서버 상태 파일에서 다시 읽음
            pipeline = null;
            fake = null;
            hasPipeProgress = false;
            if (job != null) job = DogCreationJob.Load(job.Dir);
            RefreshJobs();
            statusLine = "앱 재시작 흉내: job.json과 가짜 서버 상태를 다시 읽음. '이어하기'로 계속";
        }

        void DiscardJob()
        {
            if (!EditorUtility.DisplayDialog("job 폐기", $"{job.DogId} 폴더를 지웁니다.\n{job.Dir}\n\nMeshy 서버 작업은 취소되지 않고, 이미 쓴 크레딧은 돌아오지 않음.", "폐기", "취소"))
                return;
            job.Delete();
            job = null;
            hasPipeProgress = false;
            RefreshJobs();
            statusLine = "job 폐기함";
        }

        async Task DoFakeCheck()
        {
            pipeCheckLine = "실행 중...";
            var (ok, report) = await MeshyPipelineFakeCheck.Run((name, passed) =>
            {
                statusLine = $"점검: {(passed ? "OK" : "FAIL")} {name}";
                Repaint();
            });
            Debug.Log(report);
            pipeCheckLine = ok ? "전체 통과" : "실패 있음 (콘솔 참고)";
            if (!ok) errorLine = report;
        }
    }
}
