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
                ("23. 1차 닿음 + 확인 판단 닿음 → v3i5 재생성 1회(input_task_id 없음) → tc-v5 통과(tc-v1·확인 안 함) → 진행, 재시작해도 tc-v5 기록 재사용, 3D는 재생성본에서", TailFixedOk),
                ("24. 수정 후에도 닿음 → 더 고치지 않고 수정본으로 진행", TailStillTouching),
                ("25. 꼬리 판단 오류 → 수정 없이 확인 대기", TailCheckError),
                ("26. 수정 작업 server_error → 재시도 없이 원래 이미지로", TailFixFailed),
                ("27. 수정 POST 응답 없음 + 목록에 없음 → 다시 보내지 않음", TailFixNoResponse),
                ("28. 수정 폴링 중 취소 → 재시작 → 같은 수정 작업 이어서 (POST 1)", TailFixCancelResume),
                ("29. 다시 만들기 → 수정 횟수 0으로, 판단 기록은 세트 번호로 쌓임", TailRegenerate),
                ("30. 상한 직접 확인: 횟수 1인 job은 수정 POST 없음", TailFixLimitGuard),
                ("31. 시작 확인 59 (두 단계, 꼬리 처리 최대 2번), 예전 방식 53, 잔액 58 → 시작 막힘, 다시 만들기 18", TailSpendPlan),
                // 12/22: 두 단계 꼬리 처리 (24~30은 확인 판단기 없이 = tail-detach 경로로 그대로 봄)
                ("32. 1차 닿음 + 확인 안 닿음 → tail-detach (입력 = 리깅용 이미지)", TailConfirmNoDetach),
                ("33. v3i5 재생성본 tc-v5 실패 → v3i5로 2번째 재생성 → tc-v5 통과, 3D는 2번째 재생성본, 과금 59", TailRegenStillTouching),
                ("34. 재생성으로 가야 하는데 사진 없음 → 보내지 않고 원래 이미지, '괜찮아요' 막힘", TailRegenNoPhotos),
                ("35. 예전 tail-detach 작업이 있는 job → 원래 이미지 확인 판단 없이 재사용, 재판단은 둘 다", TailOldDetachJobReuse),
                // 12/22 저녁: 꼬리가 붙은 채로는 3D로 넘어가지 않음
                ("36. 재생성본 2번 모두 tc-v5 실패 → '괜찮아요' 막힘(진행 거절), 이어하기도 막힘, 다시 만들기로 풀림", TailBlockedAfterTwo),
                ("37. tail-detach본 재판단 하나라도 안 닿음(tc-v1만 닿음 / 확인 판단 실패) → 2번째 재생성 없이 진행, tc-v5 안 함", TailRecheckOneSaysNo),
                ("38. 2번째 재생성 폴링 중 취소 → 재시작 → 같은 작업 이어서 (꼬리 처리 POST 2), 앞 판단·tc-v5 기록 다시 안 함", TailFix2CancelResume),
                // 12/22 밤: 재생성 v3i5 + 재생성본은 곧은 꼬리 검사 tc-v5 한 번
                ("39. tail-detach본도 둘 다 닿음 → v3i5 재생성 → tc-v5 통과 → 진행 (판단 5, 세트당 최대 6)", TailDetachThenRegenStraight),
                ("40. 재생성본 tc-v5 오류 → 한 번 다시 판단 (통과면 진행), 2번 모두 오류 → '꼬리 확인을 못 했어요'로 막힘, 이어하기도 다시 판단 안 함", TailStraightCheckError),
                ("41. 예전 v3h-regen 경로 job (확인 전, tc-v5 기록 없음) → 이어하기에서 같은 재생성 작업 재사용, tc-v5로 다시 봄", TailOldRegenRouteResume),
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

        /// <summary>12/22: 1차(tc-v1 자리) 닿음 + 확인(TailCheckers.ConfirmPromptVersion 자리, 12/22부터 tc-v4) 닿음 → 재생성.
        /// 12/22 밤: 재생성 프롬프트 v3i5, 재생성본은 곧은 꼬리 검사(tc-v5 자리) 한 번만</summary>
        static async Task TailFixedOk(Scenario s)
        {
            // 실제 모드 판단기 버전이 판단기에 있는 버전인지 (상수 오타면 실제 모드에서 판단기를 못 만듦). 호출 없음
            s.E(Array.IndexOf(ClaudeTailContactChecker.PromptVersions, TailCheckers.ConfirmPromptVersion) >= 0,
                $"확인 판단기 버전 {TailCheckers.ConfirmPromptVersion}이 ClaudeTailContactChecker.PromptVersions에 있음");
            s.E(Array.IndexOf(ClaudeTailContactChecker.PromptVersions, TailCheckers.StraightPromptVersion) >= 0
                && ClaudeTailContactChecker.IsStraightCheck(TailCheckers.StraightPromptVersion),
                $"곧은 꼬리 검사 버전 {TailCheckers.StraightPromptVersion}이 판단기에 있고 통과/실패 검사임");
            s.E(MeshyDefaults.TailRegenPromptVersion == "v3i5" && MeshyDefaults.PromptText(MeshyDefaults.TailRegenPromptVersion) == MeshyDefaults.R2PromptV3i5
                && MeshyDefaults.DefaultPromptVersion == "v3f",
                $"재생성 프롬프트 v3i5, 기본값은 v3f 그대로 ({MeshyDefaults.TailRegenPromptVersion}, {MeshyDefaults.DefaultPromptVersion})");
            var f = NewFake();
            var c = Checker(Yes, No);   // 재생성본(fix_) 답 No = tc-v5 통과
            var cc = Checker(Yes, Yes); // 확인 판단기: 원래 이미지에 대한 답(Yes)만 씀
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            s.E(f.Stats.TailFixPosts == 1 && f.Stats.PostsOf(I2I) == 2, $"재생성 POST 1 ({f.Stats})");
            var fixId = job.Stage(StageNames.TailFix).TaskId;
            s.E(fixId != null && f.InputOf(fixId) == null && f.IsTailFixTask(fixId), "재생성 요청: input_task_id 없음(사진으로 새로), 꼬리 처리(IsTailFix)로 셈");
            s.E(job.TailFixRoute == TailFixRoutes.Regen && job.TailFixPrompt == MeshyDefaults.TailRegenVersion && MeshyDefaults.TailRegenVersion == "v3i5-regen",
                $"경로·문구 기록 v3i5-regen ({job.TailFixRoute}, {job.TailFixPrompt})");
            s.E(job.TailConfirm(1)?.Touching == true && job.TailConfirm(1).Checker == cc.Name,
                $"원래 이미지 확인 판단 닿음 ({job.TailConfirm(1)})");
            s.E(cc.Received.Count >= 1 && c.Received.Count > 0 && cc.Received[0].SequenceEqual(c.Received[0]), "확인 판단은 1차와 같은 이미지");
            // 재생성본: tc-v5 한 번만 (tc-v1·확인 판단은 안 함)
            var sr = job.TailStraight(1, 2);
            s.E(st.Calls == 1 && sr?.Pass == true && sr.Touching == false && sr.Checker == st.Name,
                $"재생성본 곧은 꼬리 검사 1회, 통과 ({st.Calls}, {sr})");
            s.E(c.Calls == 1 && cc.Calls == 1 && job.TailCheck(1, 2) == null && job.TailConfirm(1, 2) == null,
                $"재생성본은 tc-v1·확인 판단 안 함 (판단 {c.Calls}, 확인 {cc.Calls})");
            s.E(st.Received.Count == 1 && st.Received[0].All(r => Path.GetFileName(r).StartsWith(DogCreationPipeline.FixPreviewPrefix)), "tc-v5는 재생성본 이미지로");
            var saved = DogCreationJob.Load(job.Dir);
            var ss = saved.TailStraight(1, 2);
            s.E(saved.TailChecks.Count == 3 && ss?.Purpose == TailCheckRecord.PurposeStraight && ss.Pass == true
                && ss.FrontTailVisible == false && ss.TailTouchingBody == false && !string.IsNullOrEmpty(ss.FrontNote) && !string.IsNullOrEmpty(ss.SideNote),
                $"job.json: 판단 3개(1차·확인·tc-v5), tc-v5 통과·두 질문 답·관찰 칸 저장 ({saved.TailChecks.Count}, {ss})");
            s.E(job.TailFixUsed && job.TailFixAttempts == 1 && job.TailFix2Attempts == 0 && !job.TailBlocked && AllFix(job.PreviewFiles()), "재생성본으로 진행, 미리보기는 fix_");

            // 앱 재시작 → 이어하기: tc-v5 기록 재사용 (다시 검사 안 함)
            var (f2, p2, j2) = Restart(job, c, cc, st);
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.AwaitingConfirm && st.Calls == 1 && c.Calls == 1 && cc.Calls == 1 && f2.Stats.TailFixPosts == 1,
                $"재시작 → 이어하기: 판단·tc-v5 다시 안 함, POST 없음 (tc-v5 {st.Calls}, {f2.Stats})");

            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done, $"완료 ({j2.State})");
            s.E(f2.InputOf(j2.Stage(Gen).TaskId) == fixId, "3D 입력 = 재생성 작업");
            s.E(f2.Balance == 977 - 53 && c.Calls == 1 && cc.Calls == 1 && st.Calls == 1,
                $"과금 53, 진행 중 다시 판단 안 함 (잔액 {f2.Balance}, 판단 {c.Calls}+확인 {cc.Calls}+tc-v5 {st.Calls})");
        }

        /// <summary>12/22: 1차 닿음 + 확인 안 닿음 → tail-detach (이전 이미지 고치기)</summary>
        static async Task TailConfirmNoDetach(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, No);
            var cc = Checker(No, No);
            var p = NewPipe(f, checker: c, confirm: cc);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm, $"확인 대기 ({job.State})");
            var fixId = job.Stage(StageNames.TailFix).TaskId;
            s.E(f.Stats.TailFixPosts == 1 && f.InputOf(fixId) == job.Stage(I2I).TaskId, $"수정 POST 1, 입력 = 리깅용 이미지 작업 ({f.Stats})");
            s.E(job.TailFixRoute == TailFixRoutes.TailDetach && job.TailFixPrompt == MeshyDefaults.TailDetachVersion,
                $"경로·문구 tail-detach ({job.TailFixRoute}, {job.TailFixPrompt})");
            s.E(job.TailConfirm(1)?.Touching == false, $"확인 판단 안 닿음 ({job.TailConfirm(1)})");
            s.E(c.Calls == 2 && cc.Calls == 2 && job.TailChecks.Count == 4 && job.TailFixUsed && !job.TailBlocked,
                $"재판단 tc-v1·확인 각 1회, 기록 4개, 수정본으로 진행 ({string.Join(" / ", job.TailChecks)})");

            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fixId && f.Balance == 977 - 53, $"완료, 3D 입력 = 수정 작업, 과금 53 (잔액 {f.Balance})");
        }

        /// <summary>판단기: 원래 이미지·1번째 처리본·2번째 재생성본(fix2_)에 각각 답</summary>
        static FakeTailContactChecker Checker3(FakeTailContactChecker.Answer original, FakeTailContactChecker.Answer fixedAnswer, FakeTailContactChecker.Answer fixed2) =>
            new(original, fixedAnswer) { Fixed2 = fixed2, DelayMs = 10 };

        static bool AllFix2(IEnumerable<string> files) =>
            files.Any() && files.All(f => Path.GetFileName(f).StartsWith(DogCreationPipeline.Fix2PreviewPrefix));

        /// <summary>12/22 저녁: 재생성본이 붙어 있음 → 2번째 재생성 → 떨어짐, 3D는 2번째 재생성본에서.
        /// 12/22 밤: 재생성 둘 다 v3i5, 재생성본 판단은 tc-v5 자리 한 번씩</summary>
        static async Task TailRegenStillTouching(Scenario s)
        {
            var f = NewFake();
            var c = Checker3(Yes, Yes, No); // tc-v5 자리: 1번째 재생성본 실패, 2번째 통과
            var cc = Checker3(Yes, Yes, No);
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && job.TailFixRoute == TailFixRoutes.Regen && !job.TailBlocked,
                $"확인 대기, 경로 재생성, 막히지 않음 ({job.State}, {job.TailFixRoute}, {job.TailBlocked})");
            s.E(f.Stats.TailFixPosts == 2 && f.Stats.PostsOf(I2I) == 3 && job.TailFixAttempts == 1 && job.TailFix2Attempts == 1,
                $"꼬리 처리 POST 2 (v3i5 1 + v3i5 1) ({f.Stats}, {job.TailFixAttempts}+{job.TailFix2Attempts})");
            var fix2Id = job.Stage(StageNames.TailFix2).TaskId;
            s.E(fix2Id != null && f.InputOf(fix2Id) == null && f.IsTailFixTask(fix2Id), "2번째 재생성: input_task_id 없음(사진으로 새로), 꼬리 처리로 셈");
            s.E(job.TailFix2Prompt == MeshyDefaults.TailRegen2Version && MeshyDefaults.TailRegen2Version == "v3i5-regen"
                && MeshyDefaults.PromptText(MeshyDefaults.TailRegen2PromptVersion) == MeshyDefaults.R2PromptV3i5,
                $"2번째 문구 v3i5 ({job.TailFix2Prompt})");
            s.E(job.TailStraight(1, 2)?.Pass == false && job.TailStraight(1, 3)?.Pass == true,
                $"1번째 재생성본 tc-v5 실패, 2번째 통과 ({job.TailStraight(1, 2)}, {job.TailStraight(1, 3)})");
            s.E(c.Calls == 1 && cc.Calls == 1 && st.Calls == 2 && job.TailChecks.Count == 4,
                $"판단 4개 (원래 tc-v1·확인 + 재생성본마다 tc-v5) ({string.Join(" / ", job.TailChecks)})");
            s.E(st.Received.Count == 2 && st.Received[1].All(r => Path.GetFileName(r).StartsWith(DogCreationPipeline.Fix2PreviewPrefix)), "2번째 tc-v5는 fix2_ 이미지로");
            s.E(job.TailFix2Used && AllFix2(job.PreviewFiles()) && job.BuildImageStage == StageNames.TailFix2, "2번째 재생성본으로 진행, 미리보기는 fix2_");
            var saved = DogCreationJob.Load(job.Dir);
            s.E(saved.TailFix2Attempts == 1 && saved.TailFix2Used && saved.TailFix2Prompt == MeshyDefaults.TailRegen2Version && saved.TailChecks.Count == 4 && !saved.TailBlocked,
                "job.json: tailFix2Attempts·Used·Prompt, 판단 4개, 막힘 아님");

            await p.RunAsync(job);
            s.E(f.Stats.TailFixPosts == 2 && c.Calls == 1 && cc.Calls == 1 && st.Calls == 2, $"이어하기해도 추가 요청·판단 없음 ({f.Stats}, tc-v5 {st.Calls})");
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fix2Id, "완료, 3D 입력 = 2번째 재생성 작업");
            s.E(f.Balance == 977 - 59, $"과금 59 = 47 + 꼬리 처리 2번 × 6 (잔액 {f.Balance})");
        }

        /// <summary>12/22 저녁: 2번 처리 뒤에도 꼬리가 붙음 → 확인('괜찮아요') 막힘. 다시 만들기만 가능.
        /// 12/22 밤: 재생성본 2개 모두 tc-v5 실패</summary>
        static async Task TailBlockedAfterTwo(Scenario s)
        {
            var f = NewFake();
            var c = Checker3(Yes, Yes, Yes);
            var cc = Checker3(Yes, Yes, Yes);
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && job.TailBlocked && !string.IsNullOrEmpty(job.TailBlockedReason),
                $"확인 대기, 막힘 ({job.State}, {job.TailBlocked}, {job.TailBlockedReason})");
            s.E(f.Stats.TailFixPosts == 2 && job.TailFixTotalAttempts == 2, $"꼬리 처리 POST 2에서 멈춤 (3번째 없음) ({f.Stats})");
            s.E(c.Calls == 1 && cc.Calls == 1 && st.Calls == 2 && job.TailChecks.Count == 4
                && job.TailStraight(1, 2)?.Pass == false && job.TailStraight(1, 3)?.Pass == false,
                $"판단 4개, tc-v5 2번 모두 실패 ({string.Join(" / ", job.TailChecks)})");
            s.E(DogCreationJob.Load(job.Dir).TailBlocked, "job.json에 tailBlocked");

            var before = f.Stats.TotalPosts;
            var ex = await Catch(() => p.ConfirmAsync(job));
            s.E(ex is InvalidOperationException && ex.Message == DogCreationPipeline.TailBlockedMessage && f.Stats.TotalPosts == before && !job.Confirmed,
                $"진행(괜찮아요) 거절, 3D POST 0 ({ex?.Message}, {f.Stats})");

            // 확인을 받은 것처럼 고친 job.json으로 이어해도 3D로 가지 않음
            job.Confirmed = true;
            job.Save();
            var (f2, p2, j2) = Restart(job, c, cc, st);
            await p2.RunAsync(j2);
            s.E(j2.State == JobState.AwaitingConfirm && !j2.Confirmed && j2.TailBlocked && f2.Stats.PostsOf(Gen) == 0 && f2.Stats.TailFixPosts == 2,
                $"확인 표시가 있어도 이어하기 → 막힌 확인 대기, 3D·꼬리 POST 없음 ({j2.State}, {f2.Stats})");

            // 다시 만들기: 새 이미지 세트 → 막힘 풀림
            c.Original = No;
            await p2.RegenerateAsync(j2);
            s.E(j2.ImageSet == 2 && !j2.TailBlocked && j2.TailFixTotalAttempts == 0 && !j2.TailFix2Used && j2.State == JobState.AwaitingConfirm,
                $"다시 만들기 → 세트 2, 막힘 풀림, 꼬리 처리 0 ({j2.ImageSet}, {j2.TailBlocked})");
            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.InputOf(j2.Stage(Gen).TaskId) == j2.Stage(I2I).TaskId, "새 이미지로 완료");
        }

        /// <summary>12/22 저녁: 1번째 처리본 재판단에서 tc-v1만 닿음(확인 안 닿음) → 2번째 재생성 없이 진행.
        /// 12/22 밤: 재생성본은 tc-v5로 보므로 이 규칙은 tail-detach본에만 (원래 이미지 확인 판단 안 닿음 → tail-detach)</summary>
        static async Task TailRecheckOneSaysNo(Scenario s)
        {
            var f = NewFake();
            var c = Checker3(Yes, Yes, Yes);
            var cc = Checker3(No, No, No); // 원래 이미지 확인 안 닿음 → tail-detach, 처리본 확인 안 닿음
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.TailFixRoute == TailFixRoutes.TailDetach && job.TailCheck(1, 2)?.Touching == true && job.TailConfirm(1, 2)?.Touching == false,
                $"tail-detach본 재판단: tc-v1 닿음, 확인 안 닿음 ({job.TailFixRoute}, {job.TailCheck(1, 2)}, {job.TailConfirm(1, 2)})");
            s.E(f.Stats.TailFixPosts == 1 && job.TailFix2Attempts == 0 && job.Stage(StageNames.TailFix2).IsEmpty && !job.TailBlocked,
                $"2번째 재생성 없음, 막히지 않음 ({f.Stats})");
            s.E(job.TailFixUsed && !job.TailFix2Used && AllFix(job.PreviewFiles()) && c.Calls == 2 && cc.Calls == 2 && st.Calls == 0,
                $"1번째 처리본으로 확인 대기, 판단 4개, tail-detach본은 tc-v5 안 함 (tc-v5 {st.Calls})");

            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix).TaskId && f.Balance == 977 - 53,
                $"완료, 3D 입력 = 1번째 처리본, 과금 53 (잔액 {f.Balance})");

            // 재판단 확인 판단이 실패해도 '둘 다 닿음'이 아니므로 진행.
            // NewFake()는 job 폴더(BaseDir)와 가짜 서버 상태를 비우므로 첫 job을 다 쓴 뒤에 부름 (12/22: 앞에 두어 첫 job의 사진이 지워졌음)
            var f3 = NewFake();
            var c3 = Checker3(Yes, Yes, Yes);
            var cc3 = new FakeTailContactChecker(No, Err) { DelayMs = 10 }; // 원래 이미지 안 닿음 → tail-detach, 처리본 확인 판단 실패
            var j3 = await NewPipe(f3, checker: c3, confirm: cc3, straight: c3.StraightChecker).StartAsync(Photos, 0.5f);
            s.E(j3.TailFixRoute == TailFixRoutes.TailDetach && j3.TailConfirm(1, 2)?.Touching == null && f3.Stats.TailFixPosts == 1
                && !j3.TailBlocked && j3.State == JobState.AwaitingConfirm,
                $"재판단 확인 판단 실패 → 그대로 진행 ({j3.TailConfirm(1, 2)}, {f3.Stats})");
        }

        /// <summary>12/22 저녁: 2번째 재생성 폴링 중 취소 → 재시작 → 같은 작업 이어서 (꼬리 처리 POST 2), 앞 판단 다시 안 함.
        /// 12/22 밤: 1번째 재생성본의 tc-v5 기록도 다시 안 봄</summary>
        static async Task TailFix2CancelResume(Scenario s)
        {
            var f = NewFake(sc => sc.StageSeconds = 1.5f);
            var c = Checker3(Yes, Yes, No);
            var cc = Checker3(Yes, Yes, No);
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var cts = new CancellationTokenSource();
            DogCreationJob job = null;
            p.JobChanged += j => job = j;
            p.Progress += pr =>
            {
                if (pr.Stage == StageNames.TailFix2 && job?.Stage(StageNames.TailFix2).TaskId != null) cts.Cancel();
            };
            var ex = await Catch(() => p.StartAsync(Photos, 0.5f, cts.Token));
            s.E(ex is OperationCanceledException, $"취소 ({ex?.GetType().Name})");
            var fix2Id = job?.Stage(StageNames.TailFix2).TaskId;
            s.E(job?.State == JobState.Paused && fix2Id != null && job.TailFix2Attempts == 1 && job.TailChecks.Count == 3 && job.TailStraight(1, 2)?.Pass == false,
                $"Paused, 2번째 재생성 id 저장, 횟수 1, 판단 3 (원래 tc-v1·확인 + 1번째 재생성본 tc-v5 실패) ({job?.State}, {job?.TailChecks.Count})");

            var (f2, p2, j2) = Restart(job, c, cc, st);
            await p2.RunAsync(j2);
            s.E(j2.Stage(StageNames.TailFix2).Mode == DogCreationPipeline.ModePoll && j2.Stage(StageNames.TailFix2).TaskId == fix2Id,
                $"같은 2번째 재생성 작업 이어서 폴링 ({j2.Stage(StageNames.TailFix2).Mode})");
            s.E(f2.Stats.TailFixPosts == 2 && j2.Stage(StageNames.TailFix).Mode == DogCreationPipeline.ModeReuse,
                $"꼬리 처리 POST 2 그대로, 1번째 처리본 재사용 ({f2.Stats})");
            s.E(c.Calls == 1 && cc.Calls == 1 && st.Calls == 2 && j2.TailChecks.Count == 4 && j2.TailStraight(1, 3)?.Pass == true,
                $"재시작 뒤 2번째 재생성본 tc-v5만 (판단 {c.Calls}+확인 {cc.Calls}+tc-v5 {st.Calls}, 기록 {j2.TailChecks.Count})");
            s.E(j2.TailFix2Used && !j2.TailBlocked && j2.State == JobState.AwaitingConfirm && AllFix2(j2.PreviewFiles()), "2번째 재생성본으로 확인 대기");
        }

        /// <summary>12/22 밤: tail-detach본도 tc-v1·확인 둘 다 닿음 → v3i5로 2번째 재생성 → 재생성본이라 tc-v5 → 통과 → 진행.
        /// 판단은 원래 2 + tail-detach본 2 + 2번째 재생성본 1 = 5 (세트당 최대)</summary>
        static async Task TailDetachThenRegenStraight(Scenario s)
        {
            var f = NewFake();
            var c = Checker3(Yes, Yes, No);  // 원래 닿음, tail-detach본 닿음, 2번째 재생성본 tc-v5 통과
            var cc = Checker3(No, Yes, No);  // 원래 확인 안 닿음 → tail-detach, tail-detach본 확인 닿음
            var st = c.StraightChecker;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.TailFixRoute == TailFixRoutes.TailDetach && job.TailCheck(1, 2)?.Touching == true && job.TailConfirm(1, 2)?.Touching == true,
                $"tail-detach본 재판단: tc-v1·확인 둘 다 닿음 ({job.TailFixRoute}, {job.TailCheck(1, 2)}, {job.TailConfirm(1, 2)})");
            var fix2Id = job.Stage(StageNames.TailFix2).TaskId;
            s.E(f.Stats.TailFixPosts == 2 && job.TailFix2Attempts == 1 && fix2Id != null && f.InputOf(fix2Id) == null
                && job.TailFix2Prompt == MeshyDefaults.TailRegen2Version,
                $"2번째는 v3i5 재생성 (사진으로 새로) ({f.Stats}, {job.TailFix2Prompt})");
            s.E(job.TailStraight(1, 2) == null && job.TailStraight(1, 3)?.Pass == true && job.TailCheck(1, 3) == null && job.TailConfirm(1, 3) == null,
                $"tail-detach본은 tc-v5 안 함, 2번째 재생성본은 tc-v5만 ({job.TailStraight(1, 3)})");
            s.E(c.Calls == 2 && cc.Calls == 2 && st.Calls == 1 && job.TailChecks.Count == 5 && TailCheckers.MaxChecksPerSet == 6,
                $"판단 5 (세트당 최대 {TailCheckers.MaxChecksPerSet} = tc-v5 오류 다시 판단 1번 포함) ({string.Join(" / ", job.TailChecks)})");
            s.E(job.TailFix2Used && !job.TailBlocked && job.State == JobState.AwaitingConfirm && AllFix2(job.PreviewFiles()), "2번째 재생성본으로 확인 대기");

            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fix2Id && f.Balance == 977 - 59,
                $"완료, 3D 입력 = 2번째 재생성 작업, 과금 59 (잔액 {f.Balance})");
        }

        /// <summary>12/22 밤 (사용자 결정): 재생성본 tc-v5가 오류 → 한 번 다시 판단. 그래도 오류면 '괜찮아요' 막고 "꼬리 확인을 못 했어요" 안내.
        /// "꼬리가 붙은 채로는 3D로 안 넘어감" 규칙: 확인 못 한 이미지도 넘기지 않음</summary>
        static async Task TailStraightCheckError(Scenario s)
        {
            // ---- 가: 1번 오류 → 다시 판단 → 통과 → 진행 ----
            var f = NewFake();
            var c = Checker(Yes, No);
            c.StraightErrorsFirst = 1;
            var cc = Checker(Yes, Yes);
            var st = c.StraightChecker;
            var job = await NewPipe(f, checker: c, confirm: cc, straight: st).StartAsync(Photos, 0.5f);
            var straightRecs = job.TailChecks.Where(t => t.Purpose == TailCheckRecord.PurposeStraight).ToList();
            s.E(st.Calls == 2 && straightRecs.Count == 2 && straightRecs[0].Pass == null && !string.IsNullOrEmpty(straightRecs[0].Error)
                && job.TailStraight(1, 2)?.Pass == true && job.TailStraightCount(1, 2) == 2,
                $"가: tc-v5 오류 1번 → 다시 판단해 통과, 기록 2개 ({string.Join(" / ", straightRecs)})");
            s.E(f.Stats.TailFixPosts == 1 && job.TailFix2Attempts == 0 && !job.TailBlocked && job.TailFixUsed && job.State == JobState.AwaitingConfirm,
                $"가: 2번째 재생성 없이 재생성본으로 확인 대기, 막히지 않음 ({f.Stats}, {job.State})");

            // ---- 나: 2번 모두 오류 → 막힘 (2번째 재생성도 하지 않음) ----
            // NewFake()는 job 폴더를 비우므로 가 job을 다 본 뒤에 부름
            var f2 = NewFake();
            var c2 = Checker(Yes, No);
            c2.StraightFixed = Err;
            var cc2 = Checker(Yes, Yes);
            var st2 = c2.StraightChecker;
            var p2 = NewPipe(f2, checker: c2, confirm: cc2, straight: st2);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            s.E(st2.Calls == 2 && j2.TailStraightCount(1, 2) == 2 && j2.TailStraight(1, 2)?.Pass == null && j2.TailChecks.Count == 4,
                $"나: tc-v5 2번 모두 오류 (판단 4 = 원래 2 + tc-v5 2) ({string.Join(" / ", j2.TailChecks)})");
            s.E(j2.State == JobState.AwaitingConfirm && j2.TailBlocked && j2.TailBlockedUnchecked
                && DogCreationPipeline.BlockedMessageOf(j2) == DogCreationPipeline.TailUncheckedMessage
                && DogCreationPipeline.TailUncheckedMessage == "꼬리 확인을 못 했어요. 다시 만들기를 눌러 주세요",
                $"나: 확인 대기, 막힘, 안내 '꼬리 확인을 못 했어요' ({j2.State}, {j2.TailBlockedReason})");
            s.E(f2.Stats.TailFixPosts == 1 && j2.TailFix2Attempts == 0 && j2.Stage(StageNames.TailFix2).IsEmpty,
                $"나: 2번째 재생성 안 함 (확인 못 한 것은 붙음이 아님) ({f2.Stats})");
            var saved = DogCreationJob.Load(j2.Dir);
            s.E(saved.TailBlocked && saved.TailBlockedUnchecked, "나: job.json에 tailBlocked·tailBlockedUnchecked");

            var before = f2.Stats.TotalPosts;
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is InvalidOperationException && ex.Message == DogCreationPipeline.TailUncheckedMessage && f2.Stats.TotalPosts == before && !j2.Confirmed,
                $"나: 진행(괜찮아요) 거절, 3D POST 0 ({ex?.Message}, {f2.Stats})");

            // 재시작 → 이어하기: 오류 2번이 기록돼 있으므로 다시 판단하지 않고 그대로 막힘
            var (f3, p3, j3) = Restart(j2, c2, cc2, st2);
            await p3.RunAsync(j3);
            s.E(st2.Calls == 2 && j3.TailBlocked && j3.TailBlockedUnchecked && j3.State == JobState.AwaitingConfirm && f3.Stats.TailFixPosts == 1,
                $"나: 이어하기해도 tc-v5 다시 안 함, 그대로 막힘 (tc-v5 {st2.Calls}, {f3.Stats})");

            // 다시 만들기 → 새 이미지 세트: 막힘 풀림, 꼬리 확인 못 함 표시도 지워짐
            c2.Original = No;
            await p3.RegenerateAsync(j3);
            s.E(!j3.TailBlocked && !j3.TailBlockedUnchecked && j3.ImageSet == 2 && j3.State == JobState.AwaitingConfirm,
                $"나: 다시 만들기 → 막힘·확인 못 함 표시 풀림 (세트 {j3.ImageSet}, {j3.State})");
        }

        /// <summary>12/22 밤: 12/22 밤 전에 만든 job (경로 v3h-regen, 재생성본을 tc-v1·확인으로 봄, 확인 전) → 이어하기:
        /// 같은 재생성 작업 재사용, 재생성본은 tc-v5로 다시 봄 ('괜찮아요' 전에 새 규칙으로)</summary>
        static async Task TailOldRegenRouteResume(Scenario s)
        {
            s.E(TailFixRoutes.IsRegen("v3h-regen") && TailFixRoutes.IsRegen(TailFixRoutes.Regen) && !TailFixRoutes.IsRegen(TailFixRoutes.TailDetach)
                && !TailFixRoutes.IsRegen(TailFixRoutes.None) && !TailFixRoutes.IsRegen(null),
                "IsRegen: v3h-regen·v3i5-regen은 재생성, tail-detach·none·null은 아님");
            var f = NewFake();
            var c = Checker(Yes, No);
            var cc = Checker(Yes, No); // 원래 확인 닿음 → 재생성, 재생성본 확인 안 닿음
            // 12/22 밤 전처럼: 곧은 꼬리 검사기 없이 → 재생성본은 tc-v1·확인으로 봄
            var job = await NewPipe(f, checker: c, confirm: cc).StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && job.TailCheck(1, 2) != null && job.TailConfirm(1, 2) != null && job.TailStraight(1, 2) == null,
                $"예전 방식 1차 실행: 재생성본 tc-v1·확인 기록, tc-v5 없음 ({string.Join(" / ", job.TailChecks)})");
            var fixId = job.Stage(StageNames.TailFix).TaskId;
            job.TailFixRoute = "v3h-regen";
            job.TailFixPrompt = "v3h-regen";
            job.Save();

            var st = c.StraightChecker;
            var (f2, p2, j2) = Restart(job, c, cc, st);
            await p2.RunAsync(j2);
            s.E(j2.TailFixRoute == "v3h-regen" && j2.Stage(StageNames.TailFix).TaskId == fixId && j2.Stage(StageNames.TailFix).Mode == DogCreationPipeline.ModeReuse
                && f2.Stats.TailFixPosts == 1,
                $"예전 경로 그대로, 같은 재생성 작업 재사용, 새 POST 없음 ({j2.TailFixRoute}, {j2.Stage(StageNames.TailFix).Mode}, {f2.Stats})");
            s.E(st.Calls == 1 && j2.TailStraight(1, 2)?.Pass == true && c.Calls == 2 && cc.Calls == 2,
                $"확인 전이라 재생성본을 tc-v5로 다시 봄, 원래 이미지 판단은 다시 안 함 ({j2.TailStraight(1, 2)}, 판단 {c.Calls}+확인 {cc.Calls})");
            s.E(j2.State == JobState.AwaitingConfirm && j2.TailFixUsed && !j2.TailBlocked && j2.TailFix2Attempts == 0, "재생성본으로 확인 대기");
        }

        /// <summary>12/22: 재생성으로 가야 하는데 사진 파일이 없음 → 보내지 않고 원래 이미지로 (FallBackToOriginal)</summary>
        static async Task TailRegenNoPhotos(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, No);
            var cc = Checker(Yes, Yes);
            // 확인 판단 중에 사진이 사라짐 (시작할 때는 있어야 하므로 판단 사이에 지움)
            cc.OnCheck = paths =>
            {
                var jobDir = Path.GetDirectoryName(Path.GetDirectoryName(paths[0]));
                foreach (var ph in Directory.GetFiles(Path.Combine(jobDir, "input"), "photo_*.jpg")) File.Delete(ph);
            };
            var job = await NewPipe(f, checker: c, confirm: cc).StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && job.InputPhotos().Length == 0, $"확인 대기, 사진 없음 ({job.State}, {job.InputPhotos().Length})");
            s.E(f.Stats.TailFixPosts == 0 && f.Stats.PostsOf(I2I) == 1 && job.TailFixAttempts == 0, $"재생성 POST 0 ({f.Stats})");
            s.E(job.TailFixRoute == TailFixRoutes.Regen && !job.TailFixUsed && !AllFix(job.PreviewFiles()), $"경로는 재생성으로 기록, 원래 이미지로 진행 ({job.TailFixRoute})");
            s.E(job.Stage(StageNames.TailFix).Error?.Contains("사진") == true, $"이유 기록 ({job.Stage(StageNames.TailFix).Error})");
            s.E(c.Calls == 1 && job.TailCheck(1, 2) == null, $"재판단 안 함 ({c.Calls})");
            // 12/22 저녁: 원래 이미지에서 둘 다 닿았는데 다시 만들 수 없음 → 붙은 채로 3D에 가지 않음
            s.E(job.TailBlocked && DogCreationJob.Load(job.Dir).TailBlocked, $"'괜찮아요' 막힘 ({job.TailBlockedReason})");
            var ex = await Catch(() => NewPipe(f, checker: c, confirm: cc).ConfirmAsync(job));
            s.E(ex is InvalidOperationException && f.Stats.PostsOf(Gen) == 0, $"진행 거절, 3D POST 0 ({ex?.Message})");
        }

        /// <summary>12/22: 경로 기록이 생기기 전의 job (tail-detach 수정 작업이 이미 있음) → 확인 판단 없이 그 작업 재사용</summary>
        static async Task TailOldDetachJobReuse(Scenario s)
        {
            var f = NewFake();
            var job = await NewPipe(f, checker: Checker(Yes, No)).StartAsync(Photos, 0.5f); // 확인 판단기 없음 = 예전처럼 tail-detach
            var fixId = job.Stage(StageNames.TailFix).TaskId;
            s.E(fixId != null && job.TailFixPrompt == MeshyDefaults.TailDetachVersion && f.Stats.TailFixPosts == 1, $"1차 실행: tail-detach 1회 ({f.Stats})");
            // 12/22 이전 job.json처럼: 경로 기록 없음, 재판단 전에 앱이 꺼짐
            job.TailFixRoute = null;
            job.TailChecks.RemoveAll(t => t.Round == 2);
            job.Save();

            var c2 = Checker(Yes, No);
            var cc = Checker(Yes, Yes); // 불렸다면 v3h로 갔을 답
            var (f2, p2, j2) = Restart(job, c2, cc);
            await p2.RunAsync(j2);
            // 원래 이미지의 확인 판단은 하지 않음 (예전 경로 재사용). 12/22 저녁부터 수정본 재판단은 tc-v1 + 확인 둘 다
            s.E(j2.TailConfirm(1) == null && cc.Calls == 1 && j2.TailConfirm(1, 2) != null,
                $"원래 이미지 확인 판단 안 함, 재판단 확인 1회 ({cc.Calls})");
            s.E(f2.Stats.TailFixPosts == 1 && j2.Stage(StageNames.TailFix).TaskId == fixId && j2.Stage(StageNames.TailFix).Mode == DogCreationPipeline.ModeReuse,
                $"같은 수정 작업 재사용, 새 POST 없음 ({j2.Stage(StageNames.TailFix).Mode}, {f2.Stats})");
            s.E(j2.TailFixRoute == TailFixRoutes.TailDetach && j2.TailFixUsed && j2.State == JobState.AwaitingConfirm,
                $"경로 tail-detach로 채움, 수정본으로 확인 대기 ({j2.TailFixRoute}, {j2.State})");
            s.E(c2.Calls == 1 && j2.TailCheck(1, 2) != null && !j2.TailBlocked && j2.TailFix2Attempts == 0,
                $"재판단 1회 (tc-v1 안 닿음 → 2번째 재생성 없음) ({c2.Calls})");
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
            // 12/22 저녁: 두 단계(확인 판단기 있음)는 꼬리 처리 최대 2번 → 47 + 12 = 59
            s.E(MeshyDefaults.R2MaxCost == 59 && MeshyDefaults.TailFixRounds == 2, $"R2MaxCost 59 ({MeshyDefaults.R2MaxCost}, 꼬리 처리 {MeshyDefaults.TailFixRounds}번)");
            var c31 = Checker3(Yes, Yes, No); // 재생성본 tc-v5: 1번째 실패, 2번째 통과
            var p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(true); }, c31, Checker3(Yes, Yes, No), c31.StraightChecker);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(asked.Count == 1 && asked[0].Credits == 59, $"시작 확인 59 ({asked.FirstOrDefault()?.Credits})");
            s.E(asked.Count == 1 && asked[0].Stages.Contains(MeshyDefaults.AutoTailFixSpendLabel) && asked[0].Reason.Contains("최대 2번"),
                $"단계 이름: {MeshyDefaults.AutoTailFixSpendLabel}, 문구 '{asked.FirstOrDefault()?.Reason}' ({string.Join(" → ", asked.FirstOrDefault()?.Stages ?? new List<string>())})");
            s.E(f.Stats.TailFixPosts == 2 && asked.Count == 1, $"꼬리 처리 2번 모두 시작 때 받은 확인으로 진행 (추가 확인 없음) ({asked.Count}, {f.Stats})");

            // 확인 판단기 없음(예전 방식): 꼬리 처리 최대 1번 → 53
            var asked1 = new List<SpendPlan>();
            await NewPipe(NewFake(), plan => { asked1.Add(plan); return Task.FromResult(true); }, Checker(Yes, No)).StartAsync(Photos, 0.5f);
            s.E(asked1.Count == 1 && asked1[0].Credits == 53, $"확인 판단기 없으면 시작 확인 53 ({asked1.FirstOrDefault()?.Credits})");

            f = NewFake(balance: 58);
            var ex = await Catch(() => NewPipe(f, checker: Checker(No, No), confirm: Checker(No, No)).StartAsync(Photos, 0.5f));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits } && f.Stats.TotalPosts == 0, $"잔액 58 → Credits, POST 0 ({ex?.Message})");

            // 다시 만들기 확인도 6 + 꼬리 처리 최대 2번 12 = 18
            var asked2 = new List<SpendPlan>();
            var p2 = NewPipe(NewFake(), plan => { asked2.Add(plan); return Task.FromResult(true); }, Checker(No, No), Checker(No, No));
            var j2 = await p2.StartAsync(Photos, 0.5f);
            await p2.RegenerateAsync(j2);
            s.E(asked2.Count == 2 && asked2[1].Credits == 18, $"다시 만들기 확인 18 ({string.Join(", ", asked2.Select(a => a.Credits))})");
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

        /// <param name="confirm">12/22 확인 판단기 (실제 모드 TailCheckers.ConfirmPromptVersion 자리). null이면 확인 없이 tail-detach (예전 방식)</param>
        /// <param name="straight">12/22 밤 곧은 꼬리 검사기 (실제 모드 TailCheckers.StraightPromptVersion = tc-v5 자리). null이면 재생성본도 tc-v1·확인 (12/22 저녁 방식)</param>
        static DogCreationPipeline NewPipe(IMeshyClient client, Func<SpendPlan, Task<bool>> confirmSpend = null, ITailContactChecker checker = null,
            ITailContactChecker confirm = null, ITailContactChecker straight = null) =>
            new(client, new PipelineOptions
            {
                BaseDir = BaseDir, DownloadBackoffSec = 0.05f, ConfirmSpend = confirmSpend, TailChecker = checker, TailConfirmChecker = confirm,
                TailStraightChecker = straight,
            });

        /// <summary>앱 재시작 흉내: 가짜 서버는 상태 파일에서, job은 job.json에서 다시 읽음</summary>
        static (FakeMeshyClient, DogCreationPipeline, DogCreationJob) Restart(DogCreationJob job, ITailContactChecker checker = null,
            ITailContactChecker confirm = null, ITailContactChecker straight = null)
        {
            var f = new FakeMeshyClient(StatePath);
            return (f, NewPipe(f, checker: checker, confirm: confirm, straight: straight), DogCreationJob.Load(job.Dir));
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
