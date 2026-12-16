// 4일차: 가짜 Meshy 서버로 DogCreationPipeline의 resume·재시도·확인 대기·취소·이중 과금 방지를 자동 점검 (크레딧 사용 없음).
// 에디터: 메뉴 Tools/Meshy Pipeline Fake Check (또는 Meshy Debug 창의 "전체 시나리오 점검")
// 배치:  Unity -batchmode -projectPath . -executeMethod MyLittleAngel.Creation.EditorTools.MeshyPipelineFakeCheck.RunBatch -logFile <log>
// 작업 폴더: Temp/MeshyFakeCheck (매번 비움)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.EditorTools
{
    public static class MeshyPipelineFakeCheck
    {
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "MeshyFakeCheck"));
        static string StatePath => Path.Combine(Root, "state.json");
        static string BaseDir => Path.Combine(Root, "base");
        static string PhotoPath => Path.Combine(Root, "photo.png");
        static string[] Photos => new[] { PhotoPath };

        const string I2I = StageNames.ImageToImage, Gen = StageNames.MultiImageTo3D, Remesh = StageNames.Remesh,
            Check = StageNames.RigCheck, Rig = StageNames.Rig;

        [MenuItem("Tools/Meshy Pipeline Fake Check")]
        static async void RunMenu()
        {
            var (ok, report) = await Run();
            Debug.Log(report);
            EditorUtility.DisplayDialog("Meshy Pipeline Fake Check", ok ? "모두 통과 (콘솔 참고)" : "실패 항목 있음 (콘솔 참고)", "확인");
        }

        public static void RunBatch()
        {
            var task = Run();
            EditorApplication.update += Wait;

            void Wait()
            {
                if (!task.IsCompleted) return;
                EditorApplication.update -= Wait;
                bool ok = !task.IsFaulted && task.Result.ok;
                Debug.Log(task.IsFaulted ? $"[MeshyPipelineFakeCheck] 예외: {task.Exception}" : task.Result.report);
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        // =====================================================================

        class Scenario
        {
            public readonly List<(bool ok, string text)> Lines = new();
            public bool Ok => Lines.All(l => l.ok);

            public void E(bool ok, string text) => Lines.Add((ok, text));
        }

        /// <param name="onScenario">시나리오 하나가 끝날 때마다 (이름, 통과 여부)</param>
        public static async Task<(bool ok, string report)> Run(Action<string, bool> onScenario = null)
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            Directory.CreateDirectory(Root);
            MakePhoto();

            var scenarios = new (string name, Func<Scenario, Task> body)[]
            {
                ("1. 정상 흐름 (확인 → 완료)", HappyPath),
                ("2. 확인 대기 중 앱 재시작 → POST 없이 확인 대기 유지", ResumeAwaitingConfirm),
                ("3. 다시 만들기", Regenerate),
                ("4. 이미지 생성 중 취소 → 재개 (이어서 폴링)", CancelDuringPreview),
                ("5. 리메시 폴링 중 취소 → 재개 (앞 단계 재사용, 리메시 이어서 폴링)", CancelDuringRemesh),
                ("6. 이미지 작업 만료 → 이미지부터 새로, 뒤 단계 비움, 다시 확인 대기", ExpiredImage),
                ("7. 리메시 만료 → 생성은 재사용, 리메시부터 새로", ExpiredMiddle),
                ("8. server_error 1회 → 자동 재시도 후 완료", RetryOnce),
                ("9. server_error 계속 → 재시도 1회만, 실패", RetryExhausted),
                ("10. invalid_input → 재시도 안 함", NoRetryInvalidInput),
                ("11. POST 응답 없음, 서버에 생성됨 → 목록에서 찾아 채택 (POST 1)", NoResponseCreated),
                ("12. POST 응답 없음, 서버에 없음 → 다시 보냄 (POST 2)", NoResponseNotCreated),
                ("13. 응답 없음 + 목록 확인 실패 → 중지, 재시작 후 목록에서 찾음 (POST 1)", NoResponseListFailThenResume),
                ("14. POST 직전에 중지 → 재개 때 목록 확인 후 새로 요청", CancelBeforePost),
                ("15. 잔액 40 → 시작 막힘, 잔액 41 → 다시 만들기 막힘", LowBalance),
                ("16. riggable=false → 리깅 안 함, remesh.glb 보관", NotRiggable),
                ("17. 리깅 422 → 실패, remesh.glb 보관", RigPoseFailed),
                ("18. 결과 URL 만료 1회 → GET으로 새 URL 받아 성공", BrokenUrlOnce),
                ("19. 결과 URL 계속 깨짐 → 3회 후 실패, .part 없음", BrokenUrlAlways),
                ("20. 리메시 402 → 중지, 재개 후 완료", Http402ThenResume),
                ("21. 비용 확인 창에서 취소 → POST 없음", SpendDeclined),
                // 6일차: 꼬리 판단 → 자동 수정 최대 1회 → 재판단
                ("22. 꼬리 안 닿음 → 수정 없음, 판단 1회", TailNotTouching),
                ("23. 꼬리 닿음 → 수정 1회 → 떨어짐, 3D는 수정본에서", TailFixedOk),
                ("24. 수정 후에도 닿음 → 더 고치지 않고 수정본으로 진행", TailStillTouching),
                ("25. 꼬리 판단 오류 → 수정 없이 확인 대기", TailCheckError),
                ("26. 수정 작업 server_error → 재시도 없이 원래 이미지로", TailFixFailed),
                ("27. 수정 POST 응답 없음 + 목록에 없음 → 다시 보내지 않음", TailFixNoResponse),
                ("28. 수정 폴링 중 취소 → 재시작 → 같은 수정 작업 이어서 (POST 1)", TailFixCancelResume),
                ("29. 다시 만들기 → 수정 횟수 0으로, 판단 기록은 세트 번호로 쌓임", TailRegenerate),
                ("30. 상한 직접 확인: 횟수 1인 job은 수정 POST 없음", TailFixLimitGuard),
                ("31. 시작 확인 53 (꼬리 판단 있을 때), 잔액 52 → 시작 막힘", TailSpendPlan),
            };

            var sb = new StringBuilder("[MeshyPipelineFakeCheck]\n");
            bool allOk = true;
            foreach (var (name, body) in scenarios)
            {
                var sc = new Scenario();
                var sw = Stopwatch.StartNew();
                try
                {
                    await body(sc);
                }
                catch (Exception e)
                {
                    sc.E(false, $"예상하지 못한 예외: {e.GetType().Name}: {e.Message}");
                    Debug.LogException(e);
                }
                allOk &= sc.Ok;
                sb.AppendLine($"  {(sc.Ok ? "OK  " : "FAIL")} {name} ({sw.Elapsed.TotalSeconds:0.0}s)");
                foreach (var (ok, text) in sc.Lines.Where(l => !l.ok || !sc.Ok))
                    sb.AppendLine($"        {(ok ? "ok  " : "FAIL")} {text}");
                onScenario?.Invoke(name, sc.Ok);
            }
            sb.AppendLine(allOk ? $"  결과: {scenarios.Length}개 모두 통과" : "  결과: 실패 있음");
            return (allOk, sb.ToString());
        }

        // =====================================================================
        // 시나리오
        // =====================================================================

        static async Task HappyPath(Scenario s)
        {
            var f = NewFake();
            var p = NewPipe(f);
            var progress = new List<PipelineProgress>();
            p.Progress += progress.Add;

            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"시작 후 확인 대기 ({job.State})");
            s.E(f.Stats.TotalPosts == 1 && f.Stats.PostsOf(I2I) == 1, $"POST 1 (image-to-image) ({f.Stats})");
            s.E(job.PreviewFiles().Length == 3 && job.PreviewFiles().All(File.Exists), "미리보기 3장 저장");
            s.E(job.InputPhotos().Length == 1, "전처리 사진 input/photo_1.jpg");
            s.E(progress.Last().Phase == PipelinePhase.Preview && progress.Last().Percent >= 100, $"진행률 Preview 100% ({progress.Last()})");

            progress.Clear();
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.Stats.TotalPosts == 5, $"POST 5 ({f.Stats})");
            s.E(File.Exists(job.ModelFile), "model.glb 있음");
            s.E(NoPartFiles(job), ".part 남지 않음");
            var buildPct = progress.Where(x => x.Phase == PipelinePhase.Build).Select(x => x.Percent).ToList();
            s.E(buildPct.Count > 0 && buildPct.Zip(buildPct.Skip(1), (a, b) => b >= a - 0.01f).All(x => x) && buildPct.Last() >= 100,
                $"Build 진행률 0→100 증가만 ({buildPct.FirstOrDefault():0}→{buildPct.LastOrDefault():0})");

            var re = DogCreationJob.Load(job.Dir);
            s.E(re.State == JobState.Done && StageNames.All.All(n => re.Stage(n).Status == "SUCCEEDED"), "job.json 다시 읽기: 모든 단계 SUCCEEDED");
            s.E(re.History.Count == 5, $"history 5개 ({re.History.Count})");
        }

        static async Task ResumeAwaitingConfirm(Scenario s)
        {
            var f = NewFake();
            var job = await NewPipe(f).StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, "확인 대기");

            // 앱 재시작: 객체를 모두 버리고 job.json과 가짜 서버 상태 파일에서 다시 읽음
            var (f2, p2, j2) = Restart(job);
            s.E(j2.State == JobState.AwaitingConfirm, $"다시 읽은 job도 확인 대기 ({j2.State})");
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.AwaitingConfirm, $"RunAsync 후에도 확인 대기 ({j2.State})");
            s.E(f2.Stats.TotalPosts == 1, $"추가 POST 없음 ({f2.Stats})");
            s.E(j2.Stage(I2I).Mode == DogCreationPipeline.ModeReuse, $"image-to-image 재사용 ({j2.Stage(I2I).Mode})");

            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.Stats.TotalPosts == 5, $"진행 → 완료, POST 5 ({j2.State}, {f2.Stats})");
        }

        static async Task Regenerate(Scenario s)
        {
            var f = NewFake();
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var first = job.Stage(I2I).TaskId;

            await p.RegenerateAsync(job);
            var second = job.Stage(I2I).TaskId;
            s.E(job.State == JobState.AwaitingConfirm && !job.Confirmed, $"다시 확인 대기 ({job.State})");
            s.E(second != null && second != first, $"새 작업 id ({first} → {second})");
            s.E(f.Stats.PostsOf(I2I) == 2, $"image-to-image POST 2 ({f.Stats})");
            s.E(job.History.Contains(first) && job.History.Contains(second), "history에 두 작업 모두");
            s.E(job.Downloads.TryGetValue(job.PreviewImages[0], out var from) && from == second, "미리보기는 새 작업 것");

            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.Stats.TotalPosts == 6, $"완료, POST 6 ({f.Stats})");
        }

        static async Task CancelDuringPreview(Scenario s)
        {
            var f = NewFake(sc => sc.StageSeconds = 1.5f);
            var p = NewPipe(f);
            var cts = new CancellationTokenSource();
            DogCreationJob job = null;
            p.JobChanged += j => job = j;
            p.Progress += pr =>
            {
                if (pr.Stage == I2I && job?.Stage(I2I).TaskId != null && pr.Percent > 10) cts.Cancel();
            };
            var ex = await Catch(() => p.StartAsync(Photos, 0.5f, cts.Token));
            s.E(ex is OperationCanceledException, $"취소 예외 ({ex?.GetType().Name})");
            s.E(job?.State == JobState.Paused, $"Paused 저장 ({job?.State})");
            var id = job?.Stage(I2I).TaskId;

            var (f2, p2, j2) = Restart(job);
            await p2.RunAsync(j2);
            s.E(j2.Stage(I2I).Mode == DogCreationPipeline.ModePoll && j2.Stage(I2I).TaskId == id, $"같은 작업 이어서 폴링 ({j2.Stage(I2I).Mode})");
            s.E(j2.State == JobState.AwaitingConfirm, $"확인 대기 ({j2.State})");
            s.E(f2.Stats.PostsOf(I2I) == 1, $"image-to-image POST 1 ({f2.Stats})");
        }

        static async Task CancelDuringRemesh(Scenario s)
        {
            var f = NewFake(sc => sc.StageSeconds = 1.5f);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var cts = new CancellationTokenSource();
            p.Progress += pr =>
            {
                if (pr.Stage == Remesh && job.Stage(Remesh).TaskId != null && pr.Percent > 56) cts.Cancel();
            };
            var ex = await Catch(() => p.ConfirmAsync(job, cts.Token));
            s.E(ex is OperationCanceledException, $"취소 예외 ({ex?.GetType().Name})");
            s.E(job.State == JobState.Paused && job.LastError?.Kind == "Canceled", $"Paused, lastError Canceled ({job.State}, {job.LastError?.Kind})");
            var remeshId = job.Stage(Remesh).TaskId;

            var (f2, p2, j2) = Restart(job);
            await p2.RunAsync(j2);
            s.E(j2.Stage(I2I).Mode == DogCreationPipeline.ModeReuse && j2.Stage(Gen).Mode == DogCreationPipeline.ModeReuse,
                $"이미지·생성 재사용 ({j2.Stage(I2I).Mode}, {j2.Stage(Gen).Mode})");
            s.E(j2.Stage(Remesh).Mode == DogCreationPipeline.ModePoll && j2.Stage(Remesh).TaskId == remeshId,
                $"리메시 같은 작업 이어서 폴링 ({j2.Stage(Remesh).Mode})");
            s.E(f2.Stats.PostsOf(Remesh) == 1 && f2.Stats.PostsOf(Gen) == 1, $"리메시·생성 POST 1 ({f2.Stats})");
            s.E(j2.State == JobState.Done, $"완료 ({j2.State})");
        }

        static async Task ExpiredImage(Scenario s)
        {
            var f = NewFake(sc => sc.StageSeconds = 1.5f);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var cts = new CancellationTokenSource();
            p.Progress += pr => { if (pr.Stage == Remesh && job.Stage(Remesh).TaskId != null) cts.Cancel(); };
            await Catch(() => p.ConfirmAsync(job, cts.Token));
            var oldI2I = job.Stage(I2I).TaskId;

            var (f2, p2, j2) = Restart(job);
            f2.ExpireTask(oldI2I);
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.AwaitingConfirm && !j2.Confirmed, $"다시 확인 대기 ({j2.State}, confirmed={j2.Confirmed})");
            s.E(j2.Stage(I2I).Mode == DogCreationPipeline.ModeNew && j2.Stage(I2I).TaskId != oldI2I, "image-to-image 새로 요청");
            s.E(j2.Stage(Gen).IsEmpty && j2.Stage(Remesh).IsEmpty, "생성·리메시 기록 비움 (다음 진행 때 새로 요청)");
            s.E(f2.Stats.PostsOf(I2I) == 2, $"image-to-image POST 2 ({f2.Stats})");

            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.Stats.PostsOf(Gen) == 2, $"진행 → 생성부터 새로, 완료 ({f2.Stats})");
        }

        static async Task ExpiredMiddle(Scenario s)
        {
            var f = NewFake();
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var cts = new CancellationTokenSource();
            p.Progress += pr => { if (pr.Stage == Check) cts.Cancel(); };
            await Catch(() => p.ConfirmAsync(job, cts.Token));
            s.E(job.State == JobState.Paused, $"리깅 확인 전에 중지 ({job.State})");

            var (f2, p2, j2) = Restart(job);
            f2.ExpireTask(j2.Stage(Remesh).TaskId);
            await p2.RunAsync(j2);
            s.E(j2.Stage(Gen).Mode == DogCreationPipeline.ModeReuse, $"생성 재사용 ({j2.Stage(Gen).Mode})");
            s.E(j2.Stage(Remesh).Mode == DogCreationPipeline.ModeNew && j2.Stage(Check).Mode == DogCreationPipeline.ModeNew
                && j2.Stage(Rig).Mode == DogCreationPipeline.ModeNew, "리메시·리깅 확인·리깅 새로 요청");
            s.E(f2.Stats.PostsOf(Gen) == 1 && f2.Stats.PostsOf(Remesh) == 2, $"생성 POST 1, 리메시 POST 2 ({f2.Stats})");
            s.E(j2.State == JobState.Done, $"완료 ({j2.State})");
        }

        static async Task RetryOnce(Scenario s)
        {
            var f = NewFake(sc => sc.FailOnce[Gen] = "server_error");
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            var r = job.Stage(Gen);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.Stats.PostsOf(Gen) == 2 && r.RetryCount == 1 && r.RetryOf != null, $"생성 POST 2, retryCount 1, retryOf {r.RetryOf} ({f.Stats})");
        }

        static async Task RetryExhausted(Scenario s)
        {
            var f = NewFake(sc => sc.FailAlways[Gen] = "server_error");
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.TaskFailed }, $"TaskFailed ({ex?.Message})");
            s.E(job.State == JobState.Failed, $"Failed 저장 ({job.State})");
            s.E(f.Stats.PostsOf(Gen) == 2 && f.Stats.PostsOf(Remesh) == 0, $"생성 POST 2 (재시도 1회만), 리메시 0 ({f.Stats})");
        }

        static async Task NoRetryInvalidInput(Scenario s)
        {
            var f = NewFake(sc => sc.FailAlways[Gen] = "invalid_input");
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.TaskFailed }, $"TaskFailed ({ex?.Message})");
            s.E(job.State == JobState.Failed && job.LastError?.Message?.Contains("invalid_input") == true, $"Failed, lastError에 invalid_input ({job.LastError})");
            s.E(f.Stats.PostsOf(Gen) == 1, $"생성 POST 1 ({f.Stats})");
        }

        static async Task NoResponseCreated(Scenario s)
        {
            var f = NewFake(sc => sc.PostNoResponse[Remesh] = true);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.Stats.PostsOf(Remesh) == 1 && f.Stats.Lists >= 1, $"리메시 POST 1, 목록 확인 {f.Stats.Lists}회 ({f.Stats})");
            s.E(f.Balance == 977 - 47, $"과금 47 (잔액 {f.Balance})");
        }

        static async Task NoResponseNotCreated(Scenario s)
        {
            var f = NewFake(sc => sc.PostNoResponse[Remesh] = false);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.Stats.PostsOf(Remesh) == 2 && f.Stats.Lists >= 1, $"목록 확인 후 리메시 POST 2 ({f.Stats})");
            s.E(f.Balance == 977 - 47, $"과금 47 (잔액 {f.Balance})");
        }

        static async Task NoResponseListFailThenResume(Scenario s)
        {
            var f = NewFake(sc =>
            {
                sc.PostNoResponse[Remesh] = true;
                sc.ListFailOnce = true;
            });
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Network }, $"네트워크 오류로 멈춤 ({ex?.Message})");
            s.E(job.State == JobState.Paused && job.Stage(Remesh).Status == StageStatus.NoResponse && job.Stage(Remesh).TaskId == null,
                $"Paused, 리메시 NO_RESPONSE 저장 ({job.State}, {job.Stage(Remesh).Status})");

            var (f2, p2, j2) = Restart(job);
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.Done, $"재시작 후 완료 ({j2.State})");
            s.E(f2.Stats.PostsOf(Remesh) == 1, $"리메시 POST 1 (목록에서 찾아 채택) ({f2.Stats})");
            s.E(j2.Stage(Remesh).Mode == DogCreationPipeline.ModePoll, $"리메시 모드 poll ({j2.Stage(Remesh).Mode})");
        }

        static async Task CancelBeforePost(Scenario s)
        {
            var f = NewFake();
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var cts = new CancellationTokenSource();
            p.Progress += pr => { if (pr.Stage == Remesh && pr.Message == "요청 보내는 중") cts.Cancel(); };
            var ex = await Catch(() => p.ConfirmAsync(job, cts.Token));
            s.E(ex is OperationCanceledException, $"취소 ({ex?.GetType().Name})");
            s.E(job.Stage(Remesh).Status == StageStatus.Creating && job.Stage(Remesh).PostSentUtcMs != null, $"리메시 CREATING 저장 ({job.Stage(Remesh).Status})");

            var (f2, p2, j2) = Restart(job);
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.Done, $"완료 ({j2.State})");
            s.E(f2.Stats.Lists >= 1 && f2.Stats.PostsOf(Remesh) == 1, $"목록 확인 후 리메시 POST 1 ({f2.Stats})");
        }

        static async Task LowBalance(Scenario s)
        {
            var f = NewFake(balance: 40);
            var ex = await Catch(() => NewPipe(f).StartAsync(Photos, 0.5f));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits }, $"Credits 예외 ({ex?.Message})");
            s.E(f.Stats.TotalPosts == 0, $"POST 0 ({f.Stats})");
            s.E(!Directory.Exists(DogCreationJob.DogsDir(BaseDir)) || Directory.GetDirectories(DogCreationJob.DogsDir(BaseDir)).Length == 0, "job 폴더 안 만듦");

            f = NewFake(balance: 47);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && f.Balance == 41, $"잔액 47로 시작 → 확인 대기, 잔액 41 ({f.Balance})");
            ex = await Catch(() => p.RegenerateAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits }, $"다시 만들기 Credits 예외 ({ex?.Message})");
            s.E(f.Stats.PostsOf(I2I) == 1 && job.State == JobState.AwaitingConfirm, $"POST 없음, 확인 대기 유지 ({f.Stats}, {job.State})");
        }

        static async Task NotRiggable(Scenario s)
        {
            var f = NewFake(sc => sc.NotRiggable = true);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.NotRiggable && job.Riggable == false, $"NotRiggable ({job.State})");
            s.E(job.RigReasons?.Contains("limbs_not_separated") == true, $"reasons 저장 ({string.Join(",", job.RigReasons ?? new List<string>())})");
            s.E(f.Stats.PostsOf(Rig) == 0, $"리깅 POST 0 ({f.Stats})");
            s.E(File.Exists(job.RemeshFile) && !File.Exists(job.ModelFile), "remesh.glb 보관, model.glb 없음");
        }

        static async Task RigPoseFailed(Scenario s)
        {
            var f = NewFake(sc => sc.RigPoseFailed422 = true);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.PoseFailed }, $"PoseFailed ({ex?.Message})");
            s.E(job.State == JobState.Failed, $"Failed ({job.State})");
            s.E(File.Exists(job.RemeshFile), "remesh.glb 보관");
            s.E(f.Stats.PostsOf(Rig) == 1, $"리깅 POST 1 ({f.Stats})");
        }

        static async Task BrokenUrlOnce(Scenario s)
        {
            var f = NewFake(sc => sc.BrokenUrlType = FakeTypes.Rig);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var getsBefore = f.Stats.Gets;
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && File.Exists(job.ModelFile), $"완료, model.glb 있음 ({job.State})");
            s.E(NoPartFiles(job), ".part 남지 않음");
            s.E(f.Stats.PostsOf(Rig) == 1, $"리깅 POST 1 ({f.Stats})");
            s.E(f.Stats.Gets > getsBefore, "URL을 GET으로 다시 받음");
        }

        static async Task BrokenUrlAlways(Scenario s)
        {
            var f = NewFake(sc =>
            {
                sc.BrokenUrlType = FakeTypes.Rig;
                sc.BrokenUrlAlways = true;
            });
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is DownloadException, $"DownloadException ({ex?.GetType().Name}: {ex?.Message})");
            s.E(job.State == JobState.Failed && job.LastError?.Kind == "Download", $"Failed, lastError Download ({job.State})");
            s.E(!File.Exists(job.ModelFile) && NoPartFiles(job), "model.glb 없음, .part 없음");
            s.E(f.Stats.PostsOf(Rig) == 1, $"리깅 POST 1 ({f.Stats})");
        }

        static async Task Http402ThenResume(Scenario s)
        {
            var f = NewFake(sc => sc.Http402Once.Add(Remesh));
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits }, $"Credits ({ex?.Message})");
            s.E(job.State == JobState.Paused, $"Paused ({job.State})");

            await p.RunAsync(job);
            s.E(job.State == JobState.Done, $"재개 후 완료 ({job.State})");
            s.E(job.Stage(Gen).Mode == DogCreationPipeline.ModeReuse && f.Stats.PostsOf(Gen) == 1, $"생성 재사용 ({f.Stats})");
        }

        static async Task SpendDeclined(Scenario s)
        {
            var f = NewFake();
            var asked = new List<SpendPlan>();
            var p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(false); });
            var ex = await Catch(() => p.StartAsync(Photos, 0.5f));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Canceled }, $"Canceled ({ex?.Message})");
            s.E(f.Stats.TotalPosts == 0, $"POST 0 ({f.Stats})");
            s.E(asked.Count == 1 && asked[0].Credits == 47, $"시작 확인 47크레딧 ({asked.FirstOrDefault()?.Credits})");

            asked.Clear();
            p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(true); });
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"승인하면 완료 ({job.State})");
            s.E(asked.Select(a => a.Credits).SequenceEqual(new[] { 47, 41 }), $"확인 47, 41 ({string.Join(", ", asked.Select(a => a.Credits))})");
        }

        // =====================================================================
        // 6일차: 꼬리 판단·자동 수정
        // =====================================================================

        const FakeTailContactChecker.Answer No = FakeTailContactChecker.Answer.NotTouching,
            Yes = FakeTailContactChecker.Answer.Touching, Err = FakeTailContactChecker.Answer.Error;

        static FakeTailContactChecker Checker(FakeTailContactChecker.Answer original, FakeTailContactChecker.Answer fixedAnswer) =>
            new(original, fixedAnswer) { DelayMs = 10 };

        static bool AllFix(IEnumerable<string> files) =>
            files.Any() && files.All(f => Path.GetFileName(f).StartsWith(DogCreationPipeline.FixPreviewPrefix));

        static async Task TailNotTouching(Scenario s)
        {
            var f = NewFake();
            var c = Checker(No, No);
            var p = NewPipe(f, checker: c);
            var job = await p.StartAsync(Photos, 0.5f, default, 42f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(c.Calls == 1 && job.TailChecks.Count == 1 && job.TailChecks[0].Touching == false, $"판단 1회, 안 닿음 ({c.Calls}, {string.Join(" / ", job.TailChecks)})");
            s.E(f.Stats.TailFixPosts == 0 && f.Stats.PostsOf(I2I) == 1, $"수정 POST 0 ({f.Stats})");
            s.E(!job.TailFixUsed && !AllFix(job.PreviewFiles()) && job.PreviewFiles().Length == 3, "미리보기는 원래 이미지 3장");
            s.E(c.Received[0].Count == 3 && c.Received[0].All(File.Exists), "판단기에 미리보기 3장 경로 전달");
            s.E(DogCreationJob.Load(job.Dir).ShoulderHeightCm == 42f, "어깨 높이 42cm job.json에 저장");

            var (f2, p2, j2) = Restart(job, c);
            await p2.RunAsync(j2);
            s.E(c.Calls == 1 && f2.Stats.TotalPosts == 1, $"재시작 후 이어하기: 다시 판단 안 함, POST 없음 ({c.Calls}, {f2.Stats})");
            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.InputOf(j2.Stage(Gen).TaskId) == j2.Stage(I2I).TaskId, "완료, 3D 입력은 원래 이미지");
            s.E(f2.Balance == 977 - 47, $"과금 47 (잔액 {f2.Balance})");
        }

        static async Task TailFixedOk(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, No);
            var p = NewPipe(f, checker: c);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(f.Stats.TailFixPosts == 1 && f.Stats.PostsOf(I2I) == 2, $"수정 POST 1 ({f.Stats})");
            s.E(f.InputOf(job.Stage(StageNames.TailFix).TaskId) == job.Stage(I2I).TaskId, "수정 입력 = 리깅용 이미지 작업");
            s.E(c.Calls == 2 && job.TailCheck(1, 1)?.Touching == true && job.TailCheck(1, 2)?.Touching == false,
                $"판단 2회: 닿음 → 안 닿음 ({string.Join(" / ", job.TailChecks)})");
            s.E(job.TailFixUsed && job.TailFixAttempts == 1 && AllFix(job.PreviewFiles()), "수정본으로 진행, 미리보기는 fix_");
            s.E(c.Received[1].All(r => Path.GetFileName(r).StartsWith(DogCreationPipeline.FixPreviewPrefix)), "재판단은 수정본 이미지로");

            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix).TaskId, "3D 입력 = 수정 작업");
            s.E(f.Balance == 977 - 53 && c.Calls == 2, $"과금 53, 진행 중 다시 판단 안 함 (잔액 {f.Balance}, 판단 {c.Calls})");
        }

        static async Task TailStillTouching(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, Yes);
            var p = NewPipe(f, checker: c);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(f.Stats.TailFixPosts == 1 && job.TailFixAttempts == 1, $"수정 POST 1만 ({f.Stats})");
            s.E(c.Calls == 2 && job.TailCheck(1, 2)?.Touching == true, $"재판단도 닿음 ({string.Join(" / ", job.TailChecks)})");
            s.E(job.TailFixUsed && AllFix(job.PreviewFiles()), "수정본으로 진행");

            await p.RunAsync(job);
            s.E(f.Stats.TailFixPosts == 1 && c.Calls == 2, $"이어하기해도 추가 수정·판단 없음 ({f.Stats})");
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix).TaskId, "완료, 3D 입력 = 수정 작업");
        }

        static async Task TailCheckError(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Err, Err);
            var job = await NewPipe(f, checker: c).StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            var r = job.TailCheck(1, 1);
            s.E(r != null && r.Touching == null && !string.IsNullOrEmpty(r.Error), $"판단 실패 기록 ({r})");
            s.E(f.Stats.TailFixPosts == 0 && !job.TailFixUsed && job.LastError == null, $"수정 없음, 오류 상태 아님 ({f.Stats})");
        }

        static async Task TailFixFailed(Scenario s)
        {
            var f = NewFake(sc => sc.TailFixFail = "server_error");
            var c = Checker(Yes, No);
            var p = NewPipe(f, checker: c);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(f.Stats.TailFixPosts == 1 && job.Stage(StageNames.TailFix).RetryCount == 0, $"수정 POST 1, 자동 재시도 없음 ({f.Stats})");
            s.E(!job.TailFixUsed && job.PreviewFiles().Length == 3 && !AllFix(job.PreviewFiles()), "원래 이미지로 진행");
            s.E(c.Calls == 1 && job.TailCheck(1, 2) == null, $"재판단 안 함 ({c.Calls})");
            s.E(job.Stage(StageNames.TailFix).Error?.Contains("원래 이미지로 진행") == true, $"수정 단계에 이유 기록 ({job.Stage(StageNames.TailFix).Error})");

            await p.RunAsync(job);
            s.E(f.Stats.TailFixPosts == 1, $"이어하기: 상한에 걸려 다시 안 보냄 ({f.Stats})");
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(I2I).TaskId, "완료, 3D 입력 = 원래 이미지");
        }

        static async Task TailFixNoResponse(Scenario s)
        {
            var f = NewFake(sc => sc.TailFixNoResponse = false);
            var c = Checker(Yes, No);
            var job = await NewPipe(f, checker: c).StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(f.Stats.TailFixPosts == 1 && f.Stats.Lists >= 1, $"목록 확인 후 다시 안 보냄, 수정 POST 1 ({f.Stats})");
            s.E(!job.TailFixUsed && job.TailFixAttempts == 1, "원래 이미지로 진행, 횟수 1");

            var (f2, p2, j2) = Restart(job, c);
            await p2.RunAsync(j2);
            s.E(f2.Stats.TailFixPosts == 1 && j2.State == JobState.AwaitingConfirm, $"재시작 후에도 다시 안 보냄 ({f2.Stats})");
        }

        static async Task TailFixCancelResume(Scenario s)
        {
            var f = NewFake(sc => sc.StageSeconds = 1.5f);
            var c = Checker(Yes, No);
            var p = NewPipe(f, checker: c);
            var cts = new CancellationTokenSource();
            DogCreationJob job = null;
            p.JobChanged += j => job = j;
            p.Progress += pr =>
            {
                if (pr.Stage == StageNames.TailFix && job?.Stage(StageNames.TailFix).TaskId != null && pr.Percent > 70) cts.Cancel();
            };
            var ex = await Catch(() => p.StartAsync(Photos, 0.5f, cts.Token));
            s.E(ex is OperationCanceledException, $"취소 ({ex?.GetType().Name})");
            var fixId = job?.Stage(StageNames.TailFix).TaskId;
            s.E(job?.State == JobState.Paused && fixId != null && job.TailFixAttempts == 1, $"Paused, 수정 작업 id 저장, 횟수 1 ({job?.State})");

            var (f2, p2, j2) = Restart(job, c);
            await p2.RunAsync(j2);
            s.E(j2.Stage(StageNames.TailFix).Mode == DogCreationPipeline.ModePoll && j2.Stage(StageNames.TailFix).TaskId == fixId,
                $"같은 수정 작업 이어서 폴링 ({j2.Stage(StageNames.TailFix).Mode})");
            s.E(f2.Stats.TailFixPosts == 1 && j2.TailFixUsed && j2.State == JobState.AwaitingConfirm, $"수정 POST 1, 수정본으로 확인 대기 ({f2.Stats})");
            s.E(c.Calls == 2 && j2.TailChecks.Count == 2, $"판단 2회 (1차는 재시작 뒤 다시 안 함) ({c.Calls})");
        }

        static async Task TailRegenerate(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, Yes);
            var p = NewPipe(f, checker: c);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.ImageSet == 1 && job.TailFixAttempts == 1, $"세트 1, 수정 1회 ({job.ImageSet}, {job.TailFixAttempts})");

            await p.RegenerateAsync(job);
            s.E(job.State == JobState.AwaitingConfirm && job.ImageSet == 2, $"다시 만들기 → 세트 2 확인 대기 ({job.State}, {job.ImageSet})");
            s.E(f.Stats.TailFixPosts == 2 && job.TailFixAttempts == 1, $"새 세트에서 수정 1회 더 (전체 2), 세트 안에서는 1 ({f.Stats})");
            s.E(job.TailChecks.Count == 4 && job.TailChecks.Count(t => t.ImageSet == 1) == 2 && job.TailChecks.Count(t => t.ImageSet == 2) == 2,
                $"판단 기록 4개 (세트1 2, 세트2 2): {string.Join(" / ", job.TailChecks)}");
            s.E(job.TailCheck(2, 1)?.ImageTaskId == job.Stage(I2I).TaskId, "세트 2 판단은 새 이미지 작업");
            s.E(DogCreationJob.Load(job.Dir).TailChecks.Count == 4, "job.json에도 4개");
        }

        static async Task TailFixLimitGuard(Scenario s)
        {
            // 1차 판단이 닿음으로 기록됐는데 수정 단계 기록이 없고 횟수만 1인 job (예: 응답 없음 뒤 기록이 지워진 경우)
            var f = NewFake();
            var c = Checker(Yes, No);
            var job = await NewPipe(f, checker: c).StartAsync(Photos, 0.5f);
            job.Stages[StageNames.TailFix] = new StageRecord();
            job.TailFixUsed = false;
            job.TailChecks.RemoveAll(t => t.Round == 2);
            job.Save();
            s.E(job.TailFixAttempts == 1, $"횟수 1 ({job.TailFixAttempts})");

            var (f2, p2, j2) = Restart(job, c);
            await p2.RunAsync(j2);
            s.E(f2.Stats.TailFixPosts == 1, $"수정 POST 그대로 1 (더 안 보냄) ({f2.Stats})");
            s.E(!j2.TailFixUsed && j2.State == JobState.AwaitingConfirm && j2.Stage(StageNames.TailFix).Error?.Contains("세트당") == true,
                $"원래 이미지로 확인 대기, 상한 이유 기록 ({j2.Stage(StageNames.TailFix).Error})");
        }

        static async Task TailSpendPlan(Scenario s)
        {
            var asked = new List<SpendPlan>();
            var f = NewFake();
            var p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(true); }, Checker(Yes, No));
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(asked.Count == 1 && asked[0].Credits == 53, $"시작 확인 53 ({asked.FirstOrDefault()?.Credits})");
            s.E(f.Stats.TailFixPosts == 1 && asked.Count == 1, $"자동 수정은 시작 때 받은 확인으로 진행 (추가 확인 없음) ({asked.Count})");

            f = NewFake(balance: 52);
            var ex = await Catch(() => NewPipe(f, checker: Checker(No, No)).StartAsync(Photos, 0.5f));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits } && f.Stats.TotalPosts == 0, $"잔액 52 → Credits, POST 0 ({ex?.Message})");
        }

        // =====================================================================
        // 도움
        // =====================================================================

        static FakeMeshyClient NewFake(Action<FakeScenario> setup = null, int balance = 977)
        {
            var sc = new FakeScenario { StageSeconds = 0.3f, RetryAfterSec = 0, LatencyMs = 15 };
            setup?.Invoke(sc);
            var f = new FakeMeshyClient(StatePath);
            f.Reset(sc, balance);
            if (Directory.Exists(BaseDir)) Directory.Delete(BaseDir, true);
            return f;
        }

        static DogCreationPipeline NewPipe(IMeshyClient client, Func<SpendPlan, Task<bool>> confirmSpend = null, ITailContactChecker checker = null) =>
            new(client, new PipelineOptions { BaseDir = BaseDir, DownloadBackoffSec = 0.05f, ConfirmSpend = confirmSpend, TailChecker = checker });

        /// <summary>앱 재시작 흉내: 가짜 서버는 상태 파일에서, job은 job.json에서 다시 읽음</summary>
        static (FakeMeshyClient, DogCreationPipeline, DogCreationJob) Restart(DogCreationJob job, ITailContactChecker checker = null)
        {
            var f = new FakeMeshyClient(StatePath);
            return (f, NewPipe(f, checker: checker), DogCreationJob.Load(job.Dir));
        }

        static async Task<Exception> Catch(Func<Task> f)
        {
            try
            {
                await f();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        static bool NoPartFiles(DogCreationJob job) =>
            Directory.GetFiles(job.Dir, "*.part", SearchOption.AllDirectories).Length == 0;

        static void MakePhoto()
        {
            var tex = new Texture2D(64, 48, TextureFormat.RGBA32, false);
            try
            {
                var px = Enumerable.Repeat(new Color32(200, 160, 120, 255), 64 * 48).ToArray();
                tex.SetPixels32(px);
                tex.Apply(false);
                File.WriteAllBytes(PhotoPath, tex.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }
    }
}
