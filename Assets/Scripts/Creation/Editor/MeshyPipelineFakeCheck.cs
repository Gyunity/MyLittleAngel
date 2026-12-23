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
                ("15. 잔액 40 → 시작 막힘, 46으로 시작해 40 남음 → 다시 만들기 막힘", LowBalance),
                ("16. 리깅 FAILED → 0크레딧, 오류 코드·이유 기록, NotRiggable, remesh.glb 보관, 이어하기는 리깅만 다시. server_error는 자동 재시도 1회 뒤 Failed(이어하기 가능)", RigFailed),
                ("17. 리깅 POST 422 → 16과 같게 NotRiggable, 0크레딧, remesh.glb 보관", RigPoseFailed),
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
                ("31. 시작 확인 58 (두 단계, 꼬리 처리 최대 2번), 예전 방식 52, 잔액 57 → 시작 막힘, 다시 만들기 18", TailSpendPlan),
                // 12/22: 두 단계 꼬리 처리 (24~30은 확인 판단기 없이 = tail-detach 경로로 그대로 봄)
                ("32. 1차 닿음 + 확인 안 닿음 → tail-detach (입력 = 리깅용 이미지)", TailConfirmNoDetach),
                ("33. v3i5 재생성본 tc-v5 실패 → v3i5로 2번째 재생성 → tc-v5 통과, 3D는 2번째 재생성본, 과금 58", TailRegenStillTouching),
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
                // 12/23: 재생성본의 꼬리 뿌리 위치를 코드로 잼
                ("42. 재생성본 tc-v5 통과 + 뿌리 위치 통과 → 진행, 측정값·기준값 job.json에 기록, 이어하기는 다시 안 잼", TailBasePass),
                ("43. tc-v5는 통과인데 뿌리 위치 실패 → 2번째 재생성 → 통과면 진행, 또 실패면 '괜찮아요' 막힘", TailBaseFail),
                ("44. 뿌리 위치를 못 잼 → 한 번 다시 (재면 진행), 2번 모두 못 재면 '꼬리 확인을 못 했어요'로 막힘, tc-v5 실패면 못 재도 2번째 재생성", TailBaseUnmeasured),
                ("45. 측정이 생기기 전에 만든 확인 대기 job(b907) '괜찮아요' → 뿌리 위치 실패 → 재생성 → 3D로 가지 않고 새 이미지로 다시 확인", TailBaseOldAwaitingJob),
                ("46. 실제 측정기: 그린 옆모습에서 엉덩이 끝 꼬리 통과·등 중간 꼬리 실패(좌우 뒤집어도), 옆모습 없음·빈 이미지는 못 잼", TailBaseRealMeter),
                // 12/23: 꼬리-몸 틈을 코드로 잼 (재생성본·tail-detach본은 판정, 처음 이미지는 기록만)
                ("47. 처음 이미지(v3f)의 틈은 job.json에 기록만: 닿음·못 잼이어도 흐름 그대로, tc-v1·확인이 닿음이면 틈이 안 닿음이어도 재생성", TailGapOriginalRecordOnly),
                ("48. 재생성본이 tc-v5·뿌리 위치 통과인데 틈 실패 → 2번째 재생성 → 통과면 진행, 또 실패면 막힘. 기록 없는 예전 확인 대기 job도 '괜찮아요' 때 잼", TailGapFail),
                ("49. 재생성본의 틈을 못 잼 → 한 번 다시, 2번 모두 못 재면 '꼬리 확인을 못 했어요'로 막힘, 다른 검사가 실패면 못 재도 2번째 재생성", TailGapUnmeasured),
                ("50. tail-detach 뒤 코드 틈 닿음 → tc-v1·확인 답과 상관없이 v3i5 재생성 (그다음은 재생성본 규칙), 안 닿음이면 그대로 진행, 못 재면 막힘, 3D 진행 중인 예전 job은 그대로", TailGapDetach),
                ("51. 실제 틈 측정기: 그린 옆모습에서 떨어진 꼬리·등에 닿은 꼬리·처져 붙은 꼬리·막힌 틈에 남은 흰 배경 (좌우 뒤집어도), 못 읽으면 못 잼", TailGapRealMeter),
                // 12/23: 리깅 확인(rig-check) 단계를 없앰
                ("52. 예전 job의 rig-check 기록(riggable=false로 멈춤 / 확인 도중 꺼짐)은 무시하고 이어하기에서 바로 리깅, 리메시부터 새로면 기록도 지움", OldRigCheckIgnored),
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
            s.E(f.Stats.TotalPosts == 4 && f.Stats.PostsOf(Check) == 0, $"POST 4, 리깅 확인 없음 ({f.Stats})");
            s.E(File.Exists(job.ModelFile), "model.glb 있음");
            s.E(NoPartFiles(job), ".part 남지 않음");
            var buildPct = progress.Where(x => x.Phase == PipelinePhase.Build).Select(x => x.Percent).ToList();
            s.E(buildPct.Count > 0 && buildPct.Zip(buildPct.Skip(1), (a, b) => b >= a - 0.01f).All(x => x) && buildPct.Last() >= 100,
                $"Build 진행률 0→100 증가만 ({buildPct.FirstOrDefault():0}→{buildPct.LastOrDefault():0})");

            var re = DogCreationJob.Load(job.Dir);
            s.E(re.State == JobState.Done && StageNames.All.All(n => re.Stage(n).Status == "SUCCEEDED"), "job.json 다시 읽기: 모든 단계 SUCCEEDED");
            s.E(re.History.Count == 4 && !re.Stages.ContainsKey(Check), $"history 4개, rig-check 단계 없음 ({re.History.Count})");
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
            s.E(j2.State == JobState.Done && f2.Stats.TotalPosts == 4, $"진행 → 완료, POST 4 ({j2.State}, {f2.Stats})");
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
            s.E(job.State == JobState.Done && f.Stats.TotalPosts == 5, $"완료, POST 5 ({f.Stats})");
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
            p.Progress += pr => { if (pr.Stage == Rig) cts.Cancel(); };
            await Catch(() => p.ConfirmAsync(job, cts.Token));
            s.E(job.State == JobState.Paused, $"리깅 전에 중지 ({job.State})");

            var (f2, p2, j2) = Restart(job);
            f2.ExpireTask(j2.Stage(Remesh).TaskId);
            await p2.RunAsync(j2);
            s.E(j2.Stage(Gen).Mode == DogCreationPipeline.ModeReuse, $"생성 재사용 ({j2.Stage(Gen).Mode})");
            s.E(j2.Stage(Remesh).Mode == DogCreationPipeline.ModeNew && j2.Stage(Rig).Mode == DogCreationPipeline.ModeNew, "리메시·리깅 새로 요청");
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
            s.E(f.Balance == 977 - 46, $"과금 46 (잔액 {f.Balance})");
        }

        static async Task NoResponseNotCreated(Scenario s)
        {
            var f = NewFake(sc => sc.PostNoResponse[Remesh] = false);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"완료 ({job.State})");
            s.E(f.Stats.PostsOf(Remesh) == 2 && f.Stats.Lists >= 1, $"목록 확인 후 리메시 POST 2 ({f.Stats})");
            s.E(f.Balance == 977 - 46, $"과금 46 (잔액 {f.Balance})");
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

            f = NewFake(balance: 46);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.State == JobState.AwaitingConfirm && f.Balance == 40, $"잔액 46으로 시작 → 확인 대기, 잔액 40 ({f.Balance})");
            ex = await Catch(() => p.RegenerateAsync(job));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits }, $"다시 만들기 Credits 예외 ({ex?.Message})");
            s.E(f.Stats.PostsOf(I2I) == 1 && job.State == JobState.AwaitingConfirm, $"POST 없음, 확인 대기 유지 ({f.Stats}, {job.State})");
        }

        /// <summary>12/23: 리깅 확인 없이 바로 리깅. 실패하면 0크레딧, 오류 코드·이유를 남기고 NotRiggable, 리메시 보관</summary>
        static async Task RigFailed(Scenario s)
        {
            // ---- 가: 강아지 모습 때문에 실패 ----
            var f = NewFake(sc => sc.FailAlways[Rig] = "pose_estimation_failed");
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            var re = DogCreationJob.Load(job.Dir);
            s.E(re.State == JobState.NotRiggable && re.LastError?.Kind == nameof(MeshyErrorKind.NotRiggable), $"가: NotRiggable로 멈춤 ({re.State}, {re.LastError})");
            s.E(re.RigFailure is { Code: "pose_estimation_failed", Message: "fake pose_estimation_failed" } && re.RigFailure.TaskId == re.Stage(Rig).TaskId
                && re.LastError.Message.Contains("pose_estimation_failed"), $"가: job.json에 오류 코드·이유·작업 id ({re.RigFailure})");
            s.E(f.Stats.PostsOf(Rig) == 1 && f.Stats.PostsOf(Check) == 0, $"가: 리깅 POST 1 (재시도 없음), 리깅 확인 POST 0 ({f.Stats})");
            s.E(re.Stage(Rig).ConsumedCredits == 0 && f.Balance == 977 - 41, $"가: 리깅 0크레딧, 과금 41 = 6 + 30 + 5 (잔액 {f.Balance})");
            s.E(File.Exists(re.RemeshFile) && !File.Exists(re.ModelFile), "가: remesh.glb 보관, model.glb 없음");

            f.Scenario.FailAlways.Clear();
            await p.RunAsync(job);
            s.E(job.State == JobState.Done && job.RigFailure == null && f.Stats.PostsOf(Rig) == 2 && f.Stats.PostsOf(Remesh) == 1 && f.Balance == 977 - 46,
                $"가: 이어하기 → 리깅만 다시 보내 완료, 실패 이유 비움 ({job.State}, {f.Stats}, 잔액 {f.Balance})");

            // ---- 나: Meshy 쪽 일시 오류는 자동 재시도 1회, 그래도 실패면 Failed (사진 탓이 아니므로 이어하기 가능) ----
            var f2 = NewFake(sc => sc.FailAlways[Rig] = "server_error");
            var p2 = NewPipe(f2);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.TaskFailed } && j2.State == JobState.Failed && j2.IsResumable, $"나: server_error 계속 → Failed, 이어하기 가능 ({j2.State})");
            s.E(f2.Stats.PostsOf(Rig) == 2 && j2.RigFailure?.Code == "server_error" && File.Exists(j2.RemeshFile) && f2.Balance == 977 - 41,
                $"나: 리깅 POST 2, 이유 기록, remesh.glb 보관, 리깅 0크레딧 ({f2.Stats}, {j2.RigFailure}, 잔액 {f2.Balance})");
        }

        static async Task RigPoseFailed(Scenario s)
        {
            var f = NewFake(sc => sc.RigPoseFailed422 = true);
            var p = NewPipe(f);
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.NotRiggable && job.LastError?.Kind == nameof(MeshyErrorKind.NotRiggable), $"NotRiggable ({job.State}, {job.LastError})");
            s.E(job.RigFailure is { Code: "pose_estimation_failed", Message: "fake 422", TaskId: null }, $"오류 코드·이유 기록, 작업 id 없음 ({job.RigFailure})");
            s.E(File.Exists(job.RemeshFile) && !File.Exists(job.ModelFile), "remesh.glb 보관, model.glb 없음");
            s.E(f.Stats.PostsOf(Rig) == 1 && f.Balance == 977 - 41, $"리깅 POST 1, 0크레딧 ({f.Stats}, 잔액 {f.Balance})");
        }

        /// <summary>12/23 전 job: 리메시 뒤에 rig-check 기록이 있음. 이어하기는 확인 결과를 보지 않고 바로 리깅 (가짜 서버의 확인 결과는 riggable=false)</summary>
        static async Task OldRigCheckIgnored(Scenario s)
        {
            foreach (var (name, stopped, expired) in new[] { ("가: riggable=false로 멈춘 job", true, false), ("나: 확인 도중 꺼진 job", false, false), ("다: 멈춘 job + 리메시 만료", true, true) })
            {
                var f = NewFake(sc => sc.NotRiggable = true);
                var p = NewPipe(f);
                var old = await p.StartAsync(Photos, 0.5f);
                var cts = new CancellationTokenSource();
                p.Progress += pr => { if (pr.Stage == Rig) cts.Cancel(); };
                await Catch(() => p.ConfirmAsync(old, cts.Token)); // 리메시까지만
                var check = await f.CreateRigCheck(new RigCheckRequest { InputTaskId = old.Stage(Remesh).TaskId });
                old.Stages[Rig] = new StageRecord();
                old.Stages[Check] = new StageRecord { TaskId = check.TaskId, Status = stopped ? "SUCCEEDED" : "IN_PROGRESS" };
                old.History.Add(check.TaskId);
                if (stopped)
                {
                    old.State = JobState.NotRiggable;
                    old.Riggable = false;
                    old.RigReasons = new List<string> { "limbs_not_separated" };
                }
                old.Save();

                var asked = new List<SpendPlan>();
                var f2 = new FakeMeshyClient(StatePath);
                if (expired) f2.ExpireTask(old.Stage(Remesh).TaskId);
                var j2 = DogCreationJob.Load(old.Dir);
                await NewPipe(f2, plan => { asked.Add(plan); return Task.FromResult(true); }).RunAsync(j2);
                s.E(j2.State == JobState.Done && File.Exists(j2.ModelFile) && f2.Stats.PostsOf(Rig) == 1 && f2.Stats.PostsOf(Check) == 1 && f2.Stats.PostsOf(Gen) == 1
                    && f2.Stats.PostsOf(Remesh) == (expired ? 2 : 1), $"{name} → 확인을 다시 안 하고 리깅, 완료 ({j2.State}, {f2.Stats})");
                s.E(asked.Count == 1 && asked[0].Credits == (expired ? 10 : 5), $"{name}: 비용 확인 {(expired ? "10 (리메시 + 리깅)" : "5 (리깅만)")} ({string.Join(", ", asked.Select(a => a.Credits))})");
                s.E(j2.Stages.ContainsKey(Check) == !expired && (j2.Riggable == false) == (stopped && !expired), $"{name}: 예전 기록은 {(expired ? "리메시와 함께 지움" : "그대로 둠")}");
            }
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
            s.E(asked.Count == 1 && asked[0].Credits == 46, $"시작 확인 46크레딧 ({asked.FirstOrDefault()?.Credits})");

            asked.Clear();
            p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(true); });
            var job = await p.StartAsync(Photos, 0.5f);
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done, $"승인하면 완료 ({job.State})");
            s.E(asked.Select(a => a.Credits).SequenceEqual(new[] { 46, 40 }), $"확인 46, 40 ({string.Join(", ", asked.Select(a => a.Credits))})");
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
            s.E(f2.Balance == 977 - 46, $"과금 46 (잔액 {f2.Balance})");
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
            s.E(f2.Balance == 977 - 52 && c.Calls == 1 && cc.Calls == 1 && st.Calls == 1,
                $"과금 52, 진행 중 다시 판단 안 함 (잔액 {f2.Balance}, 판단 {c.Calls}+확인 {cc.Calls}+tc-v5 {st.Calls})");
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
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fixId && f.Balance == 977 - 52, $"완료, 3D 입력 = 수정 작업, 과금 52 (잔액 {f.Balance})");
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
            s.E(f.Balance == 977 - 58, $"과금 58 = 46 + 꼬리 처리 2번 × 6 (잔액 {f.Balance})");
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
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix).TaskId && f.Balance == 977 - 52,
                $"완료, 3D 입력 = 1번째 처리본, 과금 52 (잔액 {f.Balance})");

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
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fix2Id && f.Balance == 977 - 58,
                $"완료, 3D 입력 = 2번째 재생성 작업, 과금 58 (잔액 {f.Balance})");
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

        /// <summary>12/23: 뿌리 위치 통과 → 그대로 진행</summary>
        static async Task TailBasePass(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, No);
            var cc = Checker(Yes, Yes);
            var st = c.StraightChecker;
            var m = c.BaseMeter;
            var job = await NewPipe(f, checker: c, confirm: cc, straight: st, meter: m).StartAsync(Photos, 0.5f);
            s.E(m.Calls == 1 && m.Received[0].Count == 3 && AllFix(m.Received[0]), $"재생성본(fix_) 3장으로 1번 잼 ({m.Calls})");
            s.E(job.State == JobState.AwaitingConfirm && !job.TailBlocked && job.TailFixUsed && f.Stats.TailFixPosts == 1 && st.Calls == 1,
                $"2번째 재생성 없이 확인 대기, tc-v5도 1번 ({job.State}, {f.Stats})");
            var saved = DogCreationJob.Load(job.Dir).TailBase(1, 2);
            s.E(saved?.Percent == FakeTailBaseMeter.PassPercent && saved.FailPercent == TailBaseSilhouette.FailPercent && saved.Pass == true
                && !string.IsNullOrEmpty(saved.SideImage) && saved.ImageTaskId == job.Stage(StageNames.TailFix).TaskId,
                $"job.json: 측정값·기준값·통과 ({saved})");
            var json = File.ReadAllText(job.JobFile);
            s.E(json.Contains("\"tailBaseChecks\"") && json.Contains("\"percent\"") && json.Contains("\"failPercent\""), "job.json 이름 tailBaseChecks·percent·failPercent");
            s.E(job.TailChecks.Count == 3, $"AI 판단 기록(tailChecks)은 그대로 3개 ({job.TailChecks.Count})");

            var (f2, p2, j2) = Restart(job, c, cc, st, m);
            await p2.RunAsync(j2);
            s.E(m.Calls == 1 && j2.TailBaseChecks.Count == 1 && f2.Stats.TailFixPosts == 1, $"이어하기: 다시 안 잼 ({m.Calls})");
            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.InputOf(j2.Stage(Gen).TaskId) == j2.Stage(StageNames.TailFix).TaskId && f2.Balance == 977 - 52 && m.Calls == 1,
                $"완료, 3D 입력 = 재생성본, 과금 52 ({j2.State}, 잔액 {f2.Balance})");
        }

        /// <summary>12/23: tc-v5는 두 번 다 통과(b907/fix처럼 놓침), 뿌리 위치만 실패</summary>
        static async Task TailBaseFail(Scenario s)
        {
            // ---- 가: 1번째 실패, 2번째 통과 ----
            var f = NewFake();
            var c = Checker(Yes, No);
            c.BaseFixed = Yes;
            c.BaseFixed2 = No;
            var cc = Checker(Yes, Yes);
            var st = c.StraightChecker;
            var m = c.BaseMeter;
            var p = NewPipe(f, checker: c, confirm: cc, straight: st, meter: m);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.TailStraight(1, 2)?.Pass == true && job.TailBase(1, 2)?.Pass == false && job.TailBase(1, 2).Percent == FakeTailBaseMeter.FailedPercent,
                $"가: tc-v5 통과, 뿌리 위치 실패 ({job.TailBase(1, 2)})");
            s.E(f.Stats.TailFixPosts == 2 && job.TailFix2Used && AllFix2(job.PreviewFiles()) && job.TailFix2Prompt == MeshyDefaults.TailRegen2Version,
                $"가: v3i5로 2번째 재생성 ({f.Stats}, {job.TailFix2Prompt})");
            s.E(job.TailBase(1, 3)?.Pass == true && m.Calls == 2 && AllFix2(m.Received[1]) && !job.TailBlocked && job.State == JobState.AwaitingConfirm,
                $"가: 2번째 재생성본(fix2_)을 재서 통과, 확인 대기 ({job.TailBase(1, 3)}, {job.State})");
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix2).TaskId && f.Balance == 977 - 58,
                $"가: 완료, 3D 입력 = 2번째 재생성본, 과금 58 ({job.State}, 잔액 {f.Balance})");

            // ---- 나: 2번 모두 실패 → 막힘 ----
            var f2 = NewFake();
            var c2 = Checker(Yes, No);
            c2.BaseFixed = Yes;
            var cc2 = Checker(Yes, Yes);
            var p2 = NewPipe(f2, checker: c2, confirm: cc2, straight: c2.StraightChecker, meter: c2.BaseMeter);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            s.E(j2.TailBlocked && !j2.TailBlockedUnchecked && j2.TailBlockedReason.Contains("뿌리 위치 실패") && f2.Stats.TailFixPosts == 2 && j2.State == JobState.AwaitingConfirm,
                $"나: 막힘, 꼬리 처리 2번에서 멈춤 ({j2.TailBlockedReason}, {f2.Stats})");
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is InvalidOperationException && f2.Stats.PostsOf(Gen) == 0, $"나: 진행 거절, 3D POST 0 ({ex?.Message})");
        }

        /// <summary>12/23: 옆모습을 못 찾거나 윤곽을 못 땀 → 한 번 다시 → 그래도 안 되면 막기</summary>
        static async Task TailBaseUnmeasured(Scenario s)
        {
            // ---- 가: 1번 못 잼 → 다시 재서 통과 ----
            var f = NewFake();
            var c = Checker(Yes, No);
            c.BaseErrorsFirst = 1;
            var job = await NewPipe(f, checker: c, confirm: Checker(Yes, Yes), straight: c.StraightChecker, meter: c.BaseMeter).StartAsync(Photos, 0.5f);
            s.E(c.BaseMeter.Calls == 2 && job.TailBaseCount(1, 2) == 2 && job.TailBaseChecks[0].Pass == null && !string.IsNullOrEmpty(job.TailBaseChecks[0].Error) && job.TailBase(1, 2).Pass == true,
                $"가: 못 잼 1번 → 다시 재서 통과, 기록 2개 ({string.Join(" / ", job.TailBaseChecks)})");
            s.E(!job.TailBlocked && f.Stats.TailFixPosts == 1 && job.State == JobState.AwaitingConfirm, $"가: 막히지 않고 확인 대기 ({f.Stats})");

            // ---- 나: 2번 모두 못 잼 → 막힘, 이어하기해도 다시 안 잼 ----
            var f2 = NewFake();
            var c2 = Checker(Yes, No);
            c2.BaseFixed = Err;
            var cc2 = Checker(Yes, Yes);
            var p2 = NewPipe(f2, checker: c2, confirm: cc2, straight: c2.StraightChecker, meter: c2.BaseMeter);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            s.E(c2.BaseMeter.Calls == 2 && c2.StraightChecker.Calls == 1 && j2.TailBase(1, 2)?.Percent == null, $"나: 2번 재고 멈춤, tc-v5는 1번만 ({c2.BaseMeter.Calls}, {c2.StraightChecker.Calls})");
            s.E(j2.TailBlocked && j2.TailBlockedUnchecked && DogCreationPipeline.BlockedMessageOf(j2) == DogCreationPipeline.TailUncheckedMessage
                && f2.Stats.TailFixPosts == 1 && j2.TailFix2Attempts == 0,
                $"나: '꼬리 확인을 못 했어요'로 막힘, 2번째 재생성 없음 ({j2.TailBlockedReason}, {f2.Stats})");
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is InvalidOperationException && f2.Stats.PostsOf(Gen) == 0, $"나: 진행 거절, 3D POST 0 ({ex?.Message})");
            var (f3, p3, j3) = Restart(j2, c2, cc2, c2.StraightChecker, c2.BaseMeter);
            await p3.RunAsync(j3);
            s.E(c2.BaseMeter.Calls == 2 && j3.TailBlocked && j3.TailBlockedUnchecked && f3.Stats.TailFixPosts == 1, $"나: 이어하기해도 그대로 막힘, 다시 안 잼 ({c2.BaseMeter.Calls})");

            // ---- 다: tc-v5 실패가 분명하면 못 재도 2번째 재생성 ----
            var f4 = NewFake();
            var c4 = Checker3(Yes, Yes, No);
            c4.BaseFixed = Err;
            c4.BaseFixed2 = No;
            var j4 = await NewPipe(f4, checker: c4, confirm: Checker3(Yes, Yes, No), straight: c4.StraightChecker, meter: c4.BaseMeter).StartAsync(Photos, 0.5f);
            s.E(j4.TailFix2Used && !j4.TailBlocked && f4.Stats.TailFixPosts == 2 && j4.TailBase(1, 3)?.Pass == true,
                $"다: tc-v5 실패 + 못 잼 → 2번째 재생성 → 통과 ({f4.Stats}, {j4.TailBase(1, 3)})");
        }

        /// <summary>12/23: 측정이 생기기 전에 확인 대기로 남은 job (실제 b907: tc-v5 통과, 측정 기록 없음).
        /// '괜찮아요'를 누르면 그때 재고, 재생성으로 이미지가 바뀌면 3D로 가지 않고 다시 확인받음</summary>
        static async Task TailBaseOldAwaitingJob(Scenario s)
        {
            var f = NewFake();
            var c = Checker(Yes, No);
            c.BaseFixed = Yes;
            c.BaseFixed2 = No;
            var cc = Checker(Yes, Yes);
            var st = c.StraightChecker;
            var old = await NewPipe(f, checker: c, confirm: cc, straight: st).StartAsync(Photos, 0.5f); // 측정기 없음 = 12/22 밤 방식
            s.E(old.State == JobState.AwaitingConfirm && old.TailStraight(1, 2)?.Pass == true && old.TailBaseChecks.Count == 0, "예전 방식: tc-v5 통과, 측정 기록 없이 확인 대기");

            var (f2, p2, j2) = Restart(old, c, cc, st, c.BaseMeter);
            await p2.ConfirmAsync(j2);
            s.E(j2.TailBase(1, 2)?.Pass == false && j2.TailFix2Used && st.Calls == 2, $"'괜찮아요' → 재서 실패 → 2번째 재생성 ({j2.TailBase(1, 2)}, {f2.Stats})");
            s.E(j2.State == JobState.AwaitingConfirm && !j2.Confirmed && !j2.TailBlocked && f2.Stats.PostsOf(Gen) == 0 && AllFix2(j2.PreviewFiles()),
                $"3D로 가지 않고 새 이미지로 다시 확인 대기 ({j2.State}, {f2.Stats})");
            await p2.ConfirmAsync(j2);
            s.E(j2.State == JobState.Done && f2.InputOf(j2.Stage(Gen).TaskId) == j2.Stage(StageNames.TailFix2).TaskId, $"다시 '괜찮아요' → 완료, 3D 입력 = 새 이미지 ({j2.State})");
        }

        /// <summary>12/23: 실제 측정기 (SilhouetteTailBaseMeter)를 그린 그림으로. 파일 읽기·위아래 뒤집기·옆모습 찾기까지 확인</summary>
        static Task TailBaseRealMeter(Scenario s)
        {
            s.E(TailCheckers.BaseFor(new ClaudeTailContactChecker()) is SilhouetteTailBaseMeter && TailCheckers.BaseFor(null) == null,
                "실제 모드는 SilhouetteTailBaseMeter, 판단기가 없으면 없음");
            var meter = new SilhouetteTailBaseMeter();
            var front = DrawDog("front", 120, 200, (60, 20, 40, 160)); // 폭이 좁은 앞·뒤 이미지
            // 옆모습 400x200 (왼쪽이 엉덩이, 위가 0): 몸통 x 100~320, 등 y 80 / 머리 / 다리 / 꼬리
            (int x, int y, int w, int h)[] body = { (100, 80, 220, 60), (280, 10, 80, 80), (105, 140, 30, 50), (285, 140, 30, 50) };
            foreach (var flip in new[] { false, true })
            {
                var way = flip ? "머리 왼쪽" : "머리 오른쪽";
                var end = meter.Measure(new[] { front, DrawDog("end" + flip, 400, 200, flip, body.Append((20, 85, 90, 20)).ToArray()), front });
                s.E(end.Pass == true && end.Percent < 5, $"{way}: 엉덩이 끝에서 뒤로 뻗은 꼬리 → 통과 ({end})");
                var mid = meter.Measure(new[] { front, DrawDog("mid" + flip, 400, 200, flip, body.Append((20, 50, 170, 40)).ToArray()), front });
                s.E(mid.Pass == false && mid.Percent > 38 && mid.Percent < 44, $"{way}: 등 중간(몸 길이 41%)에서 솟은 꼬리 → 실패 ({mid})");
            }
            var same = meter.Measure(new[] { front, front, front });
            s.E(same.Pass == null && same.Error.Contains("옆모습"), $"폭이 모두 같음 → 옆모습 못 찾음 ({same})");
            var blank = meter.Measure(new[] { front, DrawDog("blank", 400, 200), front });
            s.E(blank.Pass == null && !string.IsNullOrEmpty(blank.Error), $"빈 옆모습 → 못 잼 ({blank})");
            var missing = meter.Measure(new[] { front, Path.Combine(Root, "no_such.png"), front });
            s.E(missing.Pass == null && !string.IsNullOrEmpty(missing.Error), $"파일 없음 → 예외 없이 못 잼 ({missing})");
            s.E(TailBaseSilhouette.IsPass(24.9f) && !TailBaseSilhouette.IsPass(25f) && TailBaseSilhouette.FailPercent == 25f, "기준 25% 이상 실패");
            return Task.CompletedTask;
        }

        /// <summary>12/23: 처음 이미지의 틈은 기록만. 판정은 tc-v1 + 확인 그대로</summary>
        static async Task TailGapOriginalRecordOnly(Scenario s)
        {
            // ---- 가: tc-v1은 안 닿음, 틈은 닿음 → 재생성 없이 진행 ----
            var f = NewFake();
            var c = Checker(No, No);
            c.GapOriginal = Yes;
            var cc = Checker(No, No);
            var g = c.GapMeter;
            var p = NewPipe(f, checker: c, confirm: cc, straight: c.StraightChecker, meter: c.BaseMeter, gap: g);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(g.Calls == 1 && g.Received[0].Count == 3 && !AllFix(g.Received[0]), $"가: 처음 이미지 3장으로 1번 잼 ({g.Calls})");
            s.E(job.State == JobState.AwaitingConfirm && !job.TailBlocked && !job.TailFixUsed && f.Stats.TailFixPosts == 0 && cc.Calls == 0,
                $"가: 틈이 닿음이어도 확인 판단·꼬리 처리 없이 확인 대기 ({job.State}, {f.Stats})");
            var saved = DogCreationJob.Load(job.Dir).TailGap(1, 1);
            s.E(saved?.Touching == true && saved.RecordOnly && saved.NarrowPercent == FakeTailGapMeter.Stuck.Narrow && saved.MinGapPx == 0
                && saved.GapLimitPercent == TailGapSilhouette.GapLimit && saved.NarrowLimitPercent == TailGapSilhouette.NarrowLimit && saved.HangLimitPercent == TailGapSilhouette.HangLimit
                && !string.IsNullOrEmpty(saved.SideImage) && saved.ImageTaskId == job.Stage(I2I).TaskId,
                $"가: job.json에 판정·측정값·기준값, 기록만 표시 ({saved})");
            var json = File.ReadAllText(job.JobFile);
            s.E(json.Contains("\"tailGapChecks\"") && json.Contains("\"recordOnly\"") && json.Contains("\"narrowPercent\"") && json.Contains("\"hangLimitPercent\""),
                "가: job.json 이름 tailGapChecks·recordOnly·narrowPercent·hangLimitPercent");
            var (f2, p2, j2) = Restart(job, c, cc, c.StraightChecker, c.BaseMeter, g);
            await p2.RunAsync(j2);
            await p2.ConfirmAsync(j2);
            s.E(g.Calls == 1 && j2.TailGapChecks.Count == 1 && j2.State == JobState.Done && f2.Balance == 977 - 46,
                $"가: 이어하기·진행에서 다시 안 잼, 완료, 과금 46 ({g.Calls}, {j2.State}, 잔액 {f2.Balance})");

            // ---- 나: 처음 이미지를 못 잼 → 한 번만 재고 그대로 진행 ----
            var f3 = NewFake();
            var c3 = Checker(No, No);
            c3.GapOriginal = Err;
            var j3 = await NewPipe(f3, checker: c3, confirm: Checker(No, No), straight: c3.StraightChecker, meter: c3.BaseMeter, gap: c3.GapMeter).StartAsync(Photos, 0.5f);
            s.E(c3.GapMeter.Calls == 1 && j3.TailGap(1, 1) is { Touching: null, RecordOnly: true } r3 && !string.IsNullOrEmpty(r3.Error) && !j3.TailBlocked && j3.State == JobState.AwaitingConfirm,
                $"나: 못 재도 막지 않음 ({j3.TailGap(1, 1)}, {j3.State})");

            // ---- 다: tc-v1·확인은 닿음, 틈은 안 닿음 → 지금 판정대로 재생성 ----
            var f4 = NewFake();
            var c4 = Checker(Yes, No);
            c4.GapOriginal = No;
            var j4 = await NewPipe(f4, checker: c4, confirm: Checker(Yes, Yes), straight: c4.StraightChecker, meter: c4.BaseMeter, gap: c4.GapMeter).StartAsync(Photos, 0.5f);
            s.E(j4.TailGap(1, 1)?.Touching == false && j4.TailFixUsed && f4.Stats.TailFixPosts == 1, $"다: 틈이 안 닿음이어도 재생성 ({j4.TailGap(1, 1)}, {f4.Stats})");
            s.E(j4.TailGap(1, 2) is { Touching: false, RecordOnly: false } && !j4.TailBlocked, $"다: 재생성본은 판정용으로 잼 → 통과 ({j4.TailGap(1, 2)})");
        }

        /// <summary>12/23: tc-v5·뿌리 위치는 통과, 틈만 실패</summary>
        static async Task TailGapFail(Scenario s)
        {
            // ---- 가: 1번째 실패, 2번째 통과 ----
            var f = NewFake();
            var c = Checker(Yes, No);
            c.GapFixed = Yes;
            c.GapFixed2 = No;
            var cc = Checker(Yes, Yes);
            var g = c.GapMeter;
            var p = NewPipe(f, checker: c, confirm: cc, straight: c.StraightChecker, meter: c.BaseMeter, gap: g);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(job.TailStraight(1, 2)?.Pass == true && job.TailBase(1, 2)?.Pass == true && job.TailGap(1, 2) is { Touching: true, RecordOnly: false },
                $"가: tc-v5·뿌리 위치 통과, 틈 실패 ({job.TailGap(1, 2)})");
            s.E(f.Stats.TailFixPosts == 2 && job.TailFix2Used && AllFix2(job.PreviewFiles()) && job.TailFix2Prompt == MeshyDefaults.TailRegen2Version,
                $"가: v3i5로 2번째 재생성 ({f.Stats}, {job.TailFix2Prompt})");
            s.E(job.TailGap(1, 3)?.Touching == false && g.Calls == 3 && AllFix(g.Received[1]) && AllFix2(g.Received[2]) && !job.TailBlocked && job.State == JobState.AwaitingConfirm,
                $"가: 원래·1번째·2번째를 한 번씩 재고 통과, 확인 대기 ({g.Calls}, {job.TailGap(1, 3)}, {job.State})");
            await p.ConfirmAsync(job);
            s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == job.Stage(StageNames.TailFix2).TaskId && f.Balance == 977 - 58 && g.Calls == 3,
                $"가: 완료, 3D 입력 = 2번째 재생성본, 과금 58 ({job.State}, 잔액 {f.Balance})");

            // ---- 나: 2번 모두 실패 → 막힘 ----
            var f2 = NewFake();
            var c2 = Checker(Yes, No);
            c2.GapFixed = Yes;
            var p2 = NewPipe(f2, checker: c2, confirm: Checker(Yes, Yes), straight: c2.StraightChecker, meter: c2.BaseMeter, gap: c2.GapMeter);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            s.E(j2.TailBlocked && !j2.TailBlockedUnchecked && DogCreationPipeline.BlockedMessageOf(j2) == DogCreationPipeline.TailBlockedMessage
                && j2.TailBlockedReason.Contains("틈 실패") && f2.Stats.TailFixPosts == 2 && j2.State == JobState.AwaitingConfirm,
                $"나: 막힘, 꼬리 처리 2번에서 멈춤 ({j2.TailBlockedReason}, {f2.Stats})");
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is InvalidOperationException && f2.Stats.PostsOf(Gen) == 0, $"나: 진행 거절, 3D POST 0 ({ex?.Message})");

            // ---- 다: 틈 측정이 생기기 전에 확인 대기로 남은 job → '괜찮아요' 때 재서 실패 → 재생성 → 새 이미지로 다시 확인 ----
            var f3 = NewFake();
            var c3 = Checker(Yes, No);
            c3.GapFixed = Yes;
            c3.GapFixed2 = No;
            var cc3 = Checker(Yes, Yes);
            var old = await NewPipe(f3, checker: c3, confirm: cc3, straight: c3.StraightChecker, meter: c3.BaseMeter).StartAsync(Photos, 0.5f);
            s.E(old.State == JobState.AwaitingConfirm && old.TailGapChecks.Count == 0, "다: 예전 방식은 틈 기록 없이 확인 대기");
            var (f4, p4, j4) = Restart(old, c3, cc3, c3.StraightChecker, c3.BaseMeter, c3.GapMeter);
            await p4.ConfirmAsync(j4);
            s.E(j4.TailGap(1, 2)?.Touching == true && j4.TailFix2Used && j4.State == JobState.AwaitingConfirm && !j4.Confirmed && !j4.TailBlocked && f4.Stats.PostsOf(Gen) == 0,
                $"다: 재서 실패 → 2번째 재생성 → 3D로 가지 않고 다시 확인 대기 ({j4.TailGap(1, 2)}, {j4.State}, {f4.Stats})");
        }

        /// <summary>12/23: 재생성본의 틈을 못 잼 → 한 번 다시 → 그래도 안 되면 막기</summary>
        static async Task TailGapUnmeasured(Scenario s)
        {
            // ---- 가: 1번 못 잼 → 다시 재서 통과 ----
            var f = NewFake();
            var c = Checker(Yes, No);
            c.GapErrorsFirst = 1;
            var job = await NewPipe(f, checker: c, confirm: Checker(Yes, Yes), straight: c.StraightChecker, meter: c.BaseMeter, gap: c.GapMeter).StartAsync(Photos, 0.5f);
            s.E(job.TailGapCount(1, 1) == 1 && job.TailGapCount(1, 2) == 2 && job.TailGap(1, 2).Touching == false && job.TailGapChecks.Count(r => r.Touching == null && !string.IsNullOrEmpty(r.Error)) == 1,
                $"가: 못 잼 1번 → 다시 재서 통과 ({string.Join(" / ", job.TailGapChecks)})");
            s.E(!job.TailBlocked && f.Stats.TailFixPosts == 1 && job.State == JobState.AwaitingConfirm, $"가: 막히지 않고 확인 대기 ({f.Stats})");

            // ---- 나: 2번 모두 못 잼 → 막힘, 이어하기해도 다시 안 잼 ----
            var f2 = NewFake();
            var c2 = Checker(Yes, No);
            c2.GapFixed = Err;
            var cc2 = Checker(Yes, Yes);
            var p2 = NewPipe(f2, checker: c2, confirm: cc2, straight: c2.StraightChecker, meter: c2.BaseMeter, gap: c2.GapMeter);
            var j2 = await p2.StartAsync(Photos, 0.5f);
            s.E(j2.TailGapCount(1, 2) == 2 && c2.StraightChecker.Calls == 1 && c2.BaseMeter.Calls == 1, $"나: 2번 재고 멈춤, tc-v5·뿌리 위치는 1번만 ({j2.TailGapCount(1, 2)}, {c2.StraightChecker.Calls}, {c2.BaseMeter.Calls})");
            s.E(j2.TailBlocked && j2.TailBlockedUnchecked && DogCreationPipeline.BlockedMessageOf(j2) == DogCreationPipeline.TailUncheckedMessage
                && f2.Stats.TailFixPosts == 1 && j2.TailFix2Attempts == 0,
                $"나: '꼬리 확인을 못 했어요'로 막힘, 2번째 재생성 없음 ({j2.TailBlockedReason}, {f2.Stats})");
            var ex = await Catch(() => p2.ConfirmAsync(j2));
            s.E(ex is InvalidOperationException && f2.Stats.PostsOf(Gen) == 0, $"나: 진행 거절, 3D POST 0 ({ex?.Message})");
            int calls = c2.GapMeter.Calls;
            var (f3, p3, j3) = Restart(j2, c2, cc2, c2.StraightChecker, c2.BaseMeter, c2.GapMeter);
            await p3.RunAsync(j3);
            s.E(c2.GapMeter.Calls == calls && j3.TailBlocked && j3.TailBlockedUnchecked && f3.Stats.TailFixPosts == 1, $"나: 이어하기해도 그대로 막힘, 다시 안 잼 ({c2.GapMeter.Calls})");

            // ---- 다: 뿌리 위치 실패가 분명하면 틈을 못 재도 2번째 재생성 ----
            var f4 = NewFake();
            var c4 = Checker(Yes, No);
            c4.BaseFixed = Yes;
            c4.BaseFixed2 = No;
            c4.GapFixed = Err;
            c4.GapFixed2 = No;
            var j4 = await NewPipe(f4, checker: c4, confirm: Checker(Yes, Yes), straight: c4.StraightChecker, meter: c4.BaseMeter, gap: c4.GapMeter).StartAsync(Photos, 0.5f);
            s.E(j4.TailFix2Used && !j4.TailBlocked && f4.Stats.TailFixPosts == 2 && j4.TailGap(1, 3)?.Touching == false,
                $"다: 뿌리 위치 실패 + 틈 못 잼 → 2번째 재생성 → 통과 ({f4.Stats}, {j4.TailGap(1, 3)})");
        }

        /// <summary>12/23 (사용자 결정): tail-detach본도 틈으로 판정. 닿음이면 tc-v1·확인(tc-v4 자리) 답과 상관없이 v3i5 재생성</summary>
        static async Task TailGapDetach(Scenario s)
        {
            // ---- 가: 확인 판단이 또 안 닿음이라고 함 (붙은 꼬리가 확인 화면까지 가던 경우), 틈은 닿음 → 재생성 → 통과 ----
            // ---- 나: tc-v1·확인 둘 다 안 닿음이어도 틈이 닿음이면 재생성 ----
            foreach (var (name, main) in new[] { ("가", Yes), ("나", No) })
            {
                var f = NewFake();
                var c = Checker3(Yes, main, No);
                c.GapFixed = Yes;
                c.GapFixed2 = No;
                var cc = Checker(No, No);
                var st = c.StraightChecker;
                var p = NewPipe(f, checker: c, confirm: cc, straight: st, meter: c.BaseMeter, gap: c.GapMeter);
                var job = await p.StartAsync(Photos, 0.5f);
                s.E(job.TailFixRoute == TailFixRoutes.TailDetach && job.TailCheck(1, 2)?.Touching == (main == Yes) && job.TailConfirm(1, 2)?.Touching == false
                    && job.TailGap(1, 2) is { Touching: true, RecordOnly: false },
                    $"{name}: tail-detach본 tc-v1 {(main == Yes ? "닿음" : "안 닿음")}, 확인 안 닿음, 틈 닿음 ({job.TailFixRoute}, {job.TailGap(1, 2)})");
                var fix2Id = job.Stage(StageNames.TailFix2).TaskId;
                s.E(f.Stats.TailFixPosts == 2 && fix2Id != null && f.InputOf(fix2Id) == null && job.TailFix2Prompt == MeshyDefaults.TailRegen2Version,
                    $"{name}: v3i5로 재생성 (사진으로 새로) ({f.Stats}, {job.TailFix2Prompt})");
                s.E(job.TailStraight(1, 2) == null && job.TailBase(1, 2) == null && job.TailStraight(1, 3)?.Pass == true && job.TailBase(1, 3)?.Pass == true && job.TailGap(1, 3)?.Touching == false,
                    $"{name}: tail-detach본은 tc-v5·뿌리 위치 안 봄, 재생성본은 tc-v5·뿌리 위치·틈 모두 통과");
                var log = job.TailLog().Select(x => x.text).ToList();
                s.E(log.Count == 9 && log[0].Contains("3차 틈") && log.Count(x => x.StartsWith("(코드) ")) == 4 && log.Any(x => x.Contains("3차 뿌리 위치")) && log.Last().Contains("1차 ["),
                    $"{name}: 화면 기록 = AI 5 + 코드 4(뿌리 위치 1, 틈 3), 최근 것부터 ({log.Count}줄, 첫 줄 '{log[0]}')");
                s.E(job.TailFix2Used && !job.TailBlocked && job.State == JobState.AwaitingConfirm && AllFix2(job.PreviewFiles()), $"{name}: 재생성본으로 확인 대기 ({job.State})");
                await p.ConfirmAsync(job);
                s.E(job.State == JobState.Done && f.InputOf(job.Stage(Gen).TaskId) == fix2Id && f.Balance == 977 - 58, $"{name}: 완료, 3D 입력 = 재생성본, 과금 58 (잔액 {f.Balance})");
            }

            // ---- 다: 재생성본도 틈이 닿음 → 막힘 (재생성본 규칙 그대로) ----
            {
                var f = NewFake();
                var c = Checker(Yes, No);
                c.GapFixed = Yes;
                var p = NewPipe(f, checker: c, confirm: Checker(No, No), straight: c.StraightChecker, meter: c.BaseMeter, gap: c.GapMeter);
                var job = await p.StartAsync(Photos, 0.5f);
                var ex = await Catch(() => p.ConfirmAsync(job));
                s.E(job.TailBlocked && !job.TailBlockedUnchecked && job.TailBlockedReason.Contains("틈 실패") && f.Stats.TailFixPosts == 2 && ex is InvalidOperationException && f.Stats.PostsOf(Gen) == 0,
                    $"다: 재생성본도 닿음 → 막힘, 꼬리 처리 2번에서 멈춤, 진행 거절 ({job.TailBlockedReason}, {f.Stats})");
            }

            // ---- 라: 틈이 안 닿음 → 지금처럼 tail-detach본으로 진행 ----
            {
                var f = NewFake();
                var c = Checker3(Yes, Yes, No);
                var st = c.StraightChecker;
                var job = await NewPipe(f, checker: c, confirm: Checker(No, No), straight: st, meter: c.BaseMeter, gap: c.GapMeter).StartAsync(Photos, 0.5f);
                s.E(job.TailGap(1, 2)?.Touching == false && f.Stats.TailFixPosts == 1 && !job.TailBlocked && AllFix(job.PreviewFiles()) && st.Calls == 0 && job.State == JobState.AwaitingConfirm,
                    $"라: 틈 안 닿음 + 확인 안 닿음 → 재생성 없이 tail-detach본으로 확인 대기 ({job.TailGap(1, 2)}, {f.Stats})");
            }

            // ---- 마: 틈을 못 잼 → 한 번 다시, 2번 모두 못 재면 막힘 ----
            {
                var f = NewFake();
                var c = Checker(Yes, No);
                c.GapErrorsFirst = 1;
                var job = await NewPipe(f, checker: c, confirm: Checker(No, No), straight: c.StraightChecker, meter: c.BaseMeter, gap: c.GapMeter).StartAsync(Photos, 0.5f);
                s.E(job.TailGapCount(1, 2) == 2 && job.TailGap(1, 2).Touching == false && !job.TailBlocked && f.Stats.TailFixPosts == 1, $"마: 못 잼 1번 → 다시 재서 통과, 진행 ({f.Stats})");

                var f2 = NewFake();
                var c2 = Checker(Yes, No);
                c2.GapFixed = Err;
                var j2 = await NewPipe(f2, checker: c2, confirm: Checker(No, No), straight: c2.StraightChecker, meter: c2.BaseMeter, gap: c2.GapMeter).StartAsync(Photos, 0.5f);
                s.E(j2.TailGapCount(1, 2) == 2 && j2.TailBlocked && j2.TailBlockedUnchecked && f2.Stats.TailFixPosts == 1, $"마: 2번 모두 못 잼 → '꼬리 확인을 못 했어요'로 막힘 ({j2.TailBlockedReason}, {f2.Stats})");
            }

            // ---- 바: 이 판정이 생기기 전에 확인받고 3D로 넘어간 job → 다시 판정하지 않고 끝까지 (기록 없음 / 기록만 하던 때의 기록) ----
            foreach (var withRecord in new[] { false, true })
            {
                var f = NewFake(sc => sc.StageSeconds = 1f);
                var c = Checker(Yes, No);
                c.GapFixed = Yes;
                var cc = Checker(No, No);
                var p = NewPipe(f, checker: c, confirm: cc, straight: c.StraightChecker, meter: c.BaseMeter); // 틈 측정기 없음 = 예전 방식
                var old = await p.StartAsync(Photos, 0.5f);
                var cts = new CancellationTokenSource();
                p.Progress += pr => { if (pr.Stage == Gen && old.Stage(Gen).TaskId != null) cts.Cancel(); };
                await Catch(() => p.ConfirmAsync(old, cts.Token));
                if (withRecord)
                {
                    old.TailGapChecks.Add(new TailGapRecord { ImageSet = 1, Round = 2, RecordOnly = true, Touching = true });
                    old.Save();
                }
                var (f2, p2, j2) = Restart(old, c, cc, c.StraightChecker, c.BaseMeter, c.GapMeter);
                await p2.RunAsync(j2);
                s.E(j2.State == JobState.Done && c.GapMeter.Calls == 0 && f2.Stats.TailFixPosts == 1 && f2.Stats.PostsOf(Gen) == 1,
                    $"바: 3D 진행 중이던 job({(withRecord ? "기록만 있음" : "기록 없음")})은 재생성 없이 완료 ({j2.State}, {f2.Stats})");
            }
        }

        /// <summary>12/23: 실제 틈 측정기 (SilhouetteTailGapMeter)를 그린 그림으로</summary>
        static Task TailGapRealMeter(Scenario s)
        {
            s.E(TailCheckers.GapFor(new ClaudeTailContactChecker()) is SilhouetteTailGapMeter && TailCheckers.GapFor(null) == null,
                "실제 모드는 SilhouetteTailGapMeter, 판단기가 없으면 없음");
            s.E(TailGapSilhouette.GapLimit == 1f && TailGapSilhouette.NarrowLimit == 1f && TailGapSilhouette.HangLimit == 25f, "기준: 틈 폭 1%, 좁은 구간 1%, 처짐 붙은 높이 25%");
            s.E(TailGapSilhouette.IsTouching(1f, 0, 0, null) && !TailGapSilhouette.IsTouching(0.9f, 0, 0, null)
                && TailGapSilhouette.IsTouching(0, 0, 0, 25f) && !TailGapSilhouette.IsTouching(0, 0, 0, 24.9f)
                && TailGapSilhouette.IsTouching(0, 20f, 60f, null) && !TailGapSilhouette.IsTouching(0, 32f, 48f, null), "기준값 이상이면 닿음, 뿌리는 길이와 비율 둘 다 넘어야 닿음");

            var meter = new SilhouetteTailGapMeter();
            var front = DrawDog("gfront", 120, 300, (30, 20, 60, 260));
            // 옆모습 600x400 (왼쪽이 엉덩이, 위가 0): 몸통 x 150~450, 등 y 160 / 머리 / 다리. 몸 높이 359 → 틈 기준 3.6px
            (int x, int y, int w, int h)[] body = { (150, 160, 300, 120), (400, 20, 110, 150), (160, 280, 50, 100), (390, 280, 50, 100) };
            // 엉덩이 끝에서 올라와 등 위로 넘어온 꼬리 (등과 55px 떨어짐)
            var tail = body.Concat(new[] { (150, 80, 20, 80), (150, 80, 120, 25) }).ToArray();
            foreach (var flip in new[] { false, true })
            {
                var way = flip ? "머리 왼쪽" : "머리 오른쪽";
                TailGapResult M(string name, IEnumerable<(int x, int y, int w, int h)> rects, params (int x, int y, int w, int h)[] white) =>
                    meter.Measure(new[] { front, DrawDog("g" + name + flip, 600, 400, flip, rects.ToArray(), white), front });

                var clear = M("clear", tail);
                s.E(clear.Touching == false && clear.Value?.MinGapPx == 55, $"{way}: 등에서 떨어진 꼬리 → 안 닿음 ({clear})");
                var near = M("near", tail.Append((250, 100, 20, 58)));
                s.E(near.Touching == true && near.Value?.MinGapPx == 2, $"{way}: 꼬리 끝이 등에서 2px → 닿음 ({near})");
                var stuck = M("stuck", tail.Append((250, 100, 20, 60)));
                s.E(stuck.Touching == true && stuck.Value?.MinGapPx == 0, $"{way}: 꼬리 끝이 등에 붙음 → 닿음 ({stuck})");
                var apart = M("apart", tail.Append((250, 100, 20, 55)));
                s.E(apart.Touching == false && apart.Value?.MinGapPx == 5, $"{way}: 꼬리 끝이 등에서 5px → 안 닿음 ({apart})");
                var hang = M("hang", body.Append((110, 170, 40, 176)));
                s.E(hang.Touching == true && hang.Value?.Hang > 30 && hang.Value?.Hang < 37, $"{way}: 처져서 엉덩이 옆면에 붙은 꼬리 → 닿음 ({hang})");
                var loose = M("loose", body.Concat(new[] { (130, 170, 20, 30), (100, 170, 30, 170) }));
                s.E(loose.Touching == false && loose.Value?.Hang > 5 && loose.Value?.Hang < 12, $"{way}: 처졌지만 뿌리만 붙은 꼬리 → 안 닿음 ({loose})");
                var left = M("white", tail.Append((250, 100, 20, 45)), (170, 105, 80, 55), (250, 145, 20, 15));
                s.E(left.Touching == false && left.Value?.MinGapPx == 15, $"{way}: 막힌 틈에 남은 흰 배경은 배경으로 봄 → 안 닿음 ({left})");
            }

            var same = meter.Measure(new[] { front, front, front });
            s.E(same.Touching == null && same.Error.Contains("옆모습"), $"폭이 모두 같음 → 옆모습 못 찾음 ({same})");
            var blank = meter.Measure(new[] { front, DrawDog("gblank", 600, 400), front });
            s.E(blank.Touching == null && !string.IsNullOrEmpty(blank.Error), $"빈 옆모습 → 못 잼 ({blank})");
            var missing = meter.Measure(new[] { front, Path.Combine(Root, "no_such.png"), front });
            s.E(missing.Touching == null && !string.IsNullOrEmpty(missing.Error), $"파일 없음 → 예외 없이 못 잼 ({missing})");
            return Task.CompletedTask;
        }

        static string DrawDog(string name, int w, int h, params (int x, int y, int w, int h)[] rects) => DrawDog(name, w, h, false, rects);

        static string DrawDog(string name, int w, int h, bool flip, params (int x, int y, int w, int h)[] rects) =>
            DrawDog(name, w, h, flip, rects, Array.Empty<(int, int, int, int)>());

        /// <summary>투명 배경에 사각형으로 그린 개 PNG (y는 위에서부터). flip이면 좌우를 뒤집음. white는 막힌 틈에 남은 흰 배경</summary>
        static string DrawDog(string name, int w, int h, bool flip, (int x, int y, int w, int h)[] rects, (int x, int y, int w, int h)[] white)
        {
            var path = Path.Combine(Root, $"dog_{name}.png");
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                var px = new Color32[w * h];
                void Fill((int x, int y, int w, int h)[] boxes, Color32 color)
                {
                    foreach (var r in boxes)
                        for (int y = r.y; y < r.y + r.h; y++)
                        for (int x = r.x; x < r.x + r.w; x++)
                            px[(h - 1 - y) * w + (flip ? w - 1 - x : x)] = color;
                }
                Fill(rects, new Color32(200, 160, 120, 255));
                Fill(white, new Color32(240, 240, 240, 255));
                tex.SetPixels32(px);
                tex.Apply(false);
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
            return path;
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
            // 12/22 저녁: 두 단계(확인 판단기 있음)는 꼬리 처리 최대 2번 → 46 + 12 = 58
            s.E(MeshyDefaults.R2MaxCost == 58 && MeshyDefaults.TailFixRounds == 2, $"R2MaxCost 58 ({MeshyDefaults.R2MaxCost}, 꼬리 처리 {MeshyDefaults.TailFixRounds}번)");
            var c31 = Checker3(Yes, Yes, No); // 재생성본 tc-v5: 1번째 실패, 2번째 통과
            var p = NewPipe(f, plan => { asked.Add(plan); return Task.FromResult(true); }, c31, Checker3(Yes, Yes, No), c31.StraightChecker);
            var job = await p.StartAsync(Photos, 0.5f);
            s.E(asked.Count == 1 && asked[0].Credits == 58, $"시작 확인 58 ({asked.FirstOrDefault()?.Credits})");
            s.E(asked.Count == 1 && asked[0].Stages.Contains(MeshyDefaults.AutoTailFixSpendLabel) && asked[0].Reason.Contains("최대 2번"),
                $"단계 이름: {MeshyDefaults.AutoTailFixSpendLabel}, 문구 '{asked.FirstOrDefault()?.Reason}' ({string.Join(" → ", asked.FirstOrDefault()?.Stages ?? new List<string>())})");
            s.E(f.Stats.TailFixPosts == 2 && asked.Count == 1, $"꼬리 처리 2번 모두 시작 때 받은 확인으로 진행 (추가 확인 없음) ({asked.Count}, {f.Stats})");

            // 확인 판단기 없음(예전 방식): 꼬리 처리 최대 1번 → 52
            var asked1 = new List<SpendPlan>();
            await NewPipe(NewFake(), plan => { asked1.Add(plan); return Task.FromResult(true); }, Checker(Yes, No)).StartAsync(Photos, 0.5f);
            s.E(asked1.Count == 1 && asked1[0].Credits == 52, $"확인 판단기 없으면 시작 확인 52 ({asked1.FirstOrDefault()?.Credits})");

            f = NewFake(balance: 57);
            var ex = await Catch(() => NewPipe(f, checker: Checker(No, No), confirm: Checker(No, No)).StartAsync(Photos, 0.5f));
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Credits } && f.Stats.TotalPosts == 0, $"잔액 57 → Credits, POST 0 ({ex?.Message})");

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
        /// <param name="meter">12/23 꼬리 뿌리 위치 측정기. null이면 재지 않음 (1~41은 12/22 밤 방식 그대로)</param>
        /// <param name="gap">12/23 꼬리-몸 틈 측정기. null이면 재지 않음 (1~46)</param>
        /// <param name="straight">12/22 밤 곧은 꼬리 검사기 (실제 모드 TailCheckers.StraightPromptVersion = tc-v5 자리). null이면 재생성본도 tc-v1·확인 (12/22 저녁 방식)</param>
        static DogCreationPipeline NewPipe(IMeshyClient client, Func<SpendPlan, Task<bool>> confirmSpend = null, ITailContactChecker checker = null,
            ITailContactChecker confirm = null, ITailContactChecker straight = null, ITailBaseMeter meter = null, ITailGapMeter gap = null) =>
            new(client, new PipelineOptions
            {
                BaseDir = BaseDir, DownloadBackoffSec = 0.05f, ConfirmSpend = confirmSpend, TailChecker = checker, TailConfirmChecker = confirm,
                TailStraightChecker = straight, TailBaseMeter = meter, TailGapMeter = gap,
            });

        /// <summary>앱 재시작 흉내: 가짜 서버는 상태 파일에서, job은 job.json에서 다시 읽음</summary>
        static (FakeMeshyClient, DogCreationPipeline, DogCreationJob) Restart(DogCreationJob job, ITailContactChecker checker = null,
            ITailContactChecker confirm = null, ITailContactChecker straight = null, ITailBaseMeter meter = null, ITailGapMeter gap = null)
        {
            var f = new FakeMeshyClient(StatePath);
            return (f, NewPipe(f, checker: checker, confirm: confirm, straight: straight, meter: meter, gap: gap), DogCreationJob.Load(job.Dir));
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
