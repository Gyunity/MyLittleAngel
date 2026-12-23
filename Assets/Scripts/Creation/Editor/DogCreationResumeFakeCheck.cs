// 7주차: 앱 재시작 이어하기 가짜 점검 (생성 화면 DogCreationFlow + 가짜 Meshy 서버, 크레딧·Anthropic 호출 없음).
// "중간 단계에서 앱 종료 → 재시작 → 이어서 만들기"를 흉내냄:
//   종료 = 그 순간의 job.json을 복사해 두고 → 중지 → 끝난 뒤 복사본으로 되돌림 (job.json은 원자적으로 저장되므로 프로세스가 죽은 것과 같은 상태).
//   재시작 = DogCreationFlow를 새로 만듦 (가짜 서버는 상태 파일에서 다시 읽음, 꺼져 있는 동안에도 작업은 시간대로 진행).
// 실제 모드는 '제안이 뜨는지'만 봄 (실제 클라이언트·판단기를 만들지 않음).
// 에디터: 메뉴 Tools/Dog Creation/재시작 이어하기 가짜 점검
// 배치:  Unity -batchmode -projectPath . -executeMethod MyLittleAngel.Creation.EditorTools.DogCreationResumeFakeCheck.RunBatch -logFile <log>
// 작업 폴더: Temp/DogCreationResumeCheck (시나리오마다 비움)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using MyLittleAngel.Creation.UI;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.EditorTools
{
    public static class DogCreationResumeFakeCheck
    {
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DogCreationResumeCheck"));
        static string FakeDir => Path.Combine(Root, "fake");
        static string RealDir => Path.Combine(Root, "real");
        static string PhotoPath => Path.Combine(Root, "photo.png");

        const string I2I = StageNames.ImageToImage, Gen = StageNames.MultiImageTo3D, Remesh = StageNames.Remesh, Fix = StageNames.TailFix, Fix2 = StageNames.TailFix2;
        const float StageSec = 1.5f;

        [MenuItem("Tools/Dog Creation/재시작 이어하기 가짜 점검")]
        static async void RunMenu()
        {
            var (ok, report) = await Run();
            Debug.Log(report);
            EditorUtility.DisplayDialog("재시작 이어하기 가짜 점검", ok ? "모두 통과 (콘솔 참고)" : "실패 항목 있음 (콘솔 참고)", "확인");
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
                Debug.Log(task.IsFaulted ? $"[DogCreationResumeFakeCheck] 예외: {task.Exception}" : task.Result.report);
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        class Scenario
        {
            public readonly List<(bool ok, string text)> Lines = new();
            public bool Ok => Lines.All(l => l.ok);
            public void E(bool ok, string text) => Lines.Add((ok, text));
        }

        public static async Task<(bool ok, string report)> Run()
        {
            var scenarios = new (string name, Func<Scenario, Task> body)[]
            {
                ("R1. 이미지 생성 폴링 중 종료 → 재시작 → 제안 → 이어서: 같은 작업 이어서 폴링, POST 그대로", KillDuringImage),
                ("R2. POST를 보낸 직후 종료 (응답 저장 전) → 이어서: 목록에서 찾아 씀, 새 POST 0", KillAfterPostBeforeResponse),
                ("R3. 꼬리 v3i5 재생성 폴링 중 종료 → 이어서: 재생성 POST 1 그대로, 1차·확인 판단 다시 안 함, 재생성본은 tc-v5 1회", KillDuringTailFix),
                ("R4. 확인 대기에서 종료 (85e1과 같은 상태) → 이어서: 호출 없이 바로 확인 화면", KillAtAwaitingConfirm),
                ("R5. 확인 뒤 리메시 폴링 중 종료 → 이어서: 3D 재사용, 리메시 이어서 폴링, 완료", KillDuringRemesh),
                ("R6. Preparing / Done / NotRiggable / dismissed → 제안 안 뜸 (Paused는 뜸)", NotOffered),
                ("R7. 새로 만들기 → dismissed만 저장, 폴더 남음, 다음 시작에 제안 안 뜸", DismissKeepsFolder),
                ("R8. 가짜 job + 실제 모드 시작 → 제안 안 뜸", FakeJobRealMode),
                ("R9. 실제 job(모드 없는 예전 job 포함) + 가짜 모드 시작 → 제안 안 뜸, 파이프라인도 막음", RealJobFakeMode),
                ("R10. 모드 없는 확인 대기 job (85e1 복제) + 실제 모드 → 제안 뜸, 만료면 다시 만들기만", Legacy85e1),
                ("R11. 폴링 중 종료 → 작업 만료 → 이어서: 비용 확인이 먼저, 취소하면 POST 0", ExpiredResumeAsksSpend),
                ("R12. 확인(40)만 받은 진행 중 이미지 만료 → 새 이미지 POST 전에 따로 물음, 취소하면 POST 0", ConfirmThenImageExpired),
                // 12/22 저녁: 꼬리가 붙은 채로는 3D로 넘어가지 않음
                ("R13. 꼬리 2번째 재생성(v3i5) 폴링 중 종료 → 이어서: 같은 작업, 꼬리 처리 POST 2 그대로, 앞 판단·tc-v5 기록 다시 안 함", KillDuringTailFix2),
                ("R14. 재생성 2번 모두 tc-v5 실패 → '괜찮아요' 막힘, 재시작해도 막힘, 사진 바꾸기", TailBlockedConfirm),
            };

            var sb = new StringBuilder("[DogCreationResumeFakeCheck]\n");
            bool allOk = true;
            foreach (var (name, body) in scenarios)
            {
                Clean();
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
                foreach (var (ok, text) in sc.Lines)
                    sb.AppendLine($"        {(ok ? "ok  " : "FAIL")} {text}");
            }
            sb.AppendLine(allOk ? $"  결과: {scenarios.Length}개 모두 통과" : "  결과: 실패 있음");
            return (allOk, sb.ToString());
        }

        // =====================================================================
        // 시나리오
        // =====================================================================

        static async Task KillDuringImage(Scenario s)
        {
            var f1 = NewFlow();
            var job = await StartAndKill(f1, j => j.Stage(I2I).TaskId != null && j.Stage(I2I).Status is "PENDING" or "IN_PROGRESS");
            s.E(job != null && job.State == JobState.Running, $"종료 순간 job.json: Running, 이미지 작업 id 있음 ({job?.State}, {job?.Stage(I2I).TaskId})");
            var id = job?.Stage(I2I).TaskId;
            Hold(s, f1, id, "이미지");

            var f2 = NewFlow();
            s.E(f2.Screen == CreationScreen.ResumeOffer && f2.ResumeCandidate?.DogId == job?.DogId, $"재시작: 제안 화면 ({f2.Screen}, {f2.ResumeCandidate?.DogId})");
            await f2.ContinueSavedAsync();
            var st = Stats(f2);
            s.E(f2.Screen == CreationScreen.Confirm && f2.Job.State == JobState.AwaitingConfirm, $"확인 화면 ({f2.Screen}, {f2.Job?.State})");
            s.E(f2.Job.Stage(I2I).Mode == DogCreationPipeline.ModePoll && f2.Job.Stage(I2I).TaskId == id, $"같은 작업 이어서 폴링 ({f2.Job.Stage(I2I).Mode})");
            s.E(st.PostsOf(I2I) == 1 && st.TotalPosts == 1, $"POST 1 그대로 ({st})");
            s.E(f2.Job.ShoulderHeightCm == 40f && f2.Job.EffectiveMode == JobModes.Fake, $"어깨 40cm, 모드 fake ({f2.Job.ShoulderHeightCm}, {f2.Job.Mode})");
        }

        static async Task KillAfterPostBeforeResponse(Scenario s)
        {
            // CREATING으로 저장된 순간의 job.json을 남기고, 서버에 작업이 만들어진 뒤(id를 받은 뒤) 멈춤 → 응답을 저장하기 전에 죽은 것과 같음
            var f1 = NewFlow();
            if (!PrepareInputs(s, f1)) return;
            string snapshot = null, file = null;
            bool stopped = false;
            f1.Changed += () =>
            {
                var j = f1.Job;
                if (j == null) return;
                var r = j.Stage(I2I);
                if (snapshot == null && r.Status == StageStatus.Creating)
                {
                    file = j.JobFile;
                    snapshot = File.ReadAllText(file);
                }
                if (snapshot != null && !stopped && r.TaskId != null)
                {
                    stopped = true;
                    f1.Stop();
                }
            };
            await f1.StartAsync();
            s.E(snapshot != null && stopped, $"CREATING 순간 저장, id를 받은 뒤 중지 (화면 {f1.Screen}, 오류 {f1.ErrorMessage ?? "-"})");
            if (snapshot == null || file == null) return;
            File.WriteAllText(file, snapshot);
            var saved = DogCreationJob.Load(file);
            s.E(saved.Stage(I2I).Status == StageStatus.Creating && saved.Stage(I2I).TaskId == null, $"되돌린 job.json: CREATING, id 없음 ({saved.Stage(I2I).Status})");

            var f2 = NewFlow();
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            if (f2.ResumeCandidate == null) return;
            await f2.ContinueSavedAsync();
            var st = Stats(f2);
            s.E(f2.Job?.State == JobState.AwaitingConfirm, $"확인 대기 ({f2.Job?.State})");
            if (f2.Job == null) return;
            s.E(st.PostsOf(I2I) == 1 && st.Lists >= 1, $"목록에서 찾아 씀, image-to-image POST 1 ({st})");
            s.E(f2.Job.History.Count == 1, $"history 1개 ({f2.Job.History.Count})");
            Calls(s, f2, f2.FakeChecker.Calls);
        }

        static async Task KillDuringTailFix(Scenario s)
        {
            var f1 = NewFlow(tailPreset: 1); // 닿음 → 확인 닿음 → v3i5 재생성 → tc-v5 통과 (12/22 밤)
            var job = await StartAndKill(f1, j => j.Stage(Fix).TaskId != null && j.Stage(Fix).Status is "PENDING" or "IN_PROGRESS");
            s.E(job?.State == JobState.Running && job.TailFixAttempts == 1 && job.TailChecks.Count == 2 && job.TailFixRoute == TailFixRoutes.Regen,
                $"종료 순간: 재생성 작업 진행 중, 횟수 1, 판단 2 (1차·확인), 경로 {TailFixRoutes.Regen} ({job?.State}, {job?.TailFixAttempts}, {job?.TailChecks.Count}, {job?.TailFixRoute})");
            var fixId = job?.Stage(Fix).TaskId;
            Hold(s, f1, fixId, "재생성");

            var f2 = NewFlow(tailPreset: 1);
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            await f2.ContinueSavedAsync();
            var st = Stats(f2);
            s.E(f2.Job.State == JobState.AwaitingConfirm && f2.Job.TailFixUsed, $"재생성본으로 확인 대기 ({f2.Job.State})");
            s.E(f2.Job.Stage(Fix).TaskId == fixId && f2.Job.Stage(Fix).Mode == DogCreationPipeline.ModePoll, $"같은 재생성 작업 이어서 폴링 ({f2.Job.Stage(Fix).Mode})");
            s.E(st.TailFixPosts == 1 && st.PostsOf(I2I) == 2, $"재생성 POST 1 그대로 ({st})");
            // 12/22 밤: 재생성본 재판단은 tc-v5 한 번 (통과했으므로 2번째 재생성 없음)
            s.E(f2.FakeChecker.Calls == 0 && f2.FakeChecker.ConfirmChecker.Calls == 0 && f2.FakeChecker.StraightChecker.Calls == 1
                && f2.Job.TailChecks.Count == 3 && f2.Job.TailStraight(1, 2)?.Pass == true,
                $"재시작 뒤 판단 1회 (재생성본 tc-v5만, 원래 이미지 1차·확인은 다시 안 함) " +
                $"({f2.FakeChecker.Calls}, 확인 {f2.FakeChecker.ConfirmChecker.Calls}, tc-v5 {f2.FakeChecker.StraightChecker.Calls})");
            s.E(!f2.TailBlocked && f2.Job.TailFix2Attempts == 0, $"2번째 재생성 없음, 막히지 않음 ({f2.Job.TailFix2Attempts})");
        }

        /// <summary>12/22 저녁: 재생성본이 붙어 있음 → 2번째 재생성 폴링 중 종료 → 이어서: 같은 작업, 앞 판단 다시 안 함.
        /// 12/22 밤: 재생성은 둘 다 v3i5, 재생성본 판단은 tc-v5</summary>
        static async Task KillDuringTailFix2(Scenario s)
        {
            const int preset = 3; // v3i5 재생성 tc-v5 실패 → 2번째 v3i5 재생성 → tc-v5 통과
            var f1 = NewFlow(tailPreset: preset);
            var job = await StartAndKill(f1, j => j.Stage(Fix2).TaskId != null && j.Stage(Fix2).Status is "PENDING" or "IN_PROGRESS");
            s.E(job?.State == JobState.Running && job.TailFixAttempts == 1 && job.TailFix2Attempts == 1 && job.TailChecks.Count == 3
                && job.TailStraight(1, 2)?.Pass == false,
                $"종료 순간: 2번째 재생성 진행 중, 횟수 1+1, 판단 3 (원래 1차·확인, 1번째 재생성본 tc-v5 실패) " +
                $"({job?.State}, {job?.TailFixAttempts}+{job?.TailFix2Attempts}, {job?.TailChecks.Count})");
            var fix2Id = job?.Stage(Fix2).TaskId;
            Hold(s, f1, fix2Id, "2번째 재생성");

            var f2 = NewFlow(tailPreset: preset);
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            await f2.ContinueSavedAsync();
            var st = Stats(f2);
            s.E(f2.Job.State == JobState.AwaitingConfirm && f2.Job.TailFix2Used && !f2.TailBlocked,
                $"2번째 재생성본으로 확인 대기, 막히지 않음 ({f2.Job.State}, {f2.Job.TailFix2Used}, {f2.Job.TailBlocked})");
            s.E(f2.Job.Stage(Fix2).TaskId == fix2Id && f2.Job.Stage(Fix2).Mode == DogCreationPipeline.ModePoll,
                $"같은 2번째 재생성 작업 이어서 폴링 ({f2.Job.Stage(Fix2).Mode})");
            s.E(st.TailFixPosts == 2 && st.PostsOf(I2I) == 3, $"꼬리 처리 POST 2 그대로 ({st})");
            s.E(f2.FakeChecker.Calls == 0 && f2.FakeChecker.ConfirmChecker.Calls == 0 && f2.FakeChecker.StraightChecker.Calls == 1
                && f2.Job.TailChecks.Count == 4 && f2.Job.TailStraight(1, 3)?.Pass == true,
                $"재시작 뒤 판단 1회 (2번째 재생성본 tc-v5만, 1번째 tc-v5 기록 재사용) " +
                $"({f2.FakeChecker.Calls}, 확인 {f2.FakeChecker.ConfirmChecker.Calls}, tc-v5 {f2.FakeChecker.StraightChecker.Calls}, 기록 {f2.Job.TailChecks.Count})");
            s.E(f2.Job.PreviewFiles().All(p => Path.GetFileName(p).StartsWith(DogCreationPipeline.Fix2PreviewPrefix)), "확인 화면 그림은 fix2_");
        }

        /// <summary>12/22 저녁: 2번 처리 뒤에도 둘 다 닿음 → 확인 화면 '괜찮아요' 막힘, 사진 바꾸기·다시 만들기만</summary>
        static async Task TailBlockedConfirm(Scenario s)
        {
            var f = NewFlow(tailPreset: 4); // v3i5 재생성 2번 모두 tc-v5 실패
            if (!PrepareInputs(s, f)) return;
            await f.StartAsync();
            s.E(f.Screen == CreationScreen.Confirm && f.Job?.State == JobState.AwaitingConfirm && f.TailBlocked,
                $"확인 화면, 막힘 ({f.Screen}, {f.Job?.State}, {f.Job?.TailBlocked})");
            if (f.Job == null) return;
            var saved = DogCreationJob.Load(f.Job.Dir);
            s.E(saved.TailBlocked && !string.IsNullOrEmpty(saved.TailBlockedReason) && saved.TailFixTotalAttempts == 2,
                $"job.json: tailBlocked, 이유, 꼬리 처리 2번 ({saved.TailBlocked}, {saved.TailBlockedReason}, {saved.TailFixTotalAttempts})");
            var before = Stats(f);
            await f.ConfirmAsync();
            var st = Stats(f);
            s.E(st.TotalPosts == before.TotalPosts && f.Job.State == JobState.AwaitingConfirm && !f.Job.Confirmed,
                $"'괜찮아요' 눌러도 3D 요청 없음 ({st})");
            s.E(f.Notice == CreationStrings.ConfirmTailBlocked, $"안내: {f.Notice}");

            // 다시 열어도 막힌 그대로
            var f2 = NewFlow(tailPreset: 4);
            await f2.ContinueSavedAsync();
            s.E(f2.TailBlocked && f2.Screen == CreationScreen.Confirm && Stats(f2).TotalPosts == before.TotalPosts,
                $"재시작 → 이어서: 호출 없이 막힌 확인 화면 ({f2.Screen}, {Stats(f2)})");

            f2.ChangePhotos();
            s.E(f2.Screen == CreationScreen.Photos && f2.Job == null && Directory.Exists(saved.Dir),
                $"사진 바꾸기 → 사진 화면, job 폴더는 남김 ({f2.Screen})");
        }

        static async Task KillAtAwaitingConfirm(Scenario s)
        {
            var f1 = NewFlow();
            if (!PrepareInputs(s, f1)) return;
            await f1.StartAsync();
            var before = Stats(f1);
            s.E(f1.Screen == CreationScreen.Confirm && f1.Job?.State == JobState.AwaitingConfirm,
                $"1차 실행: 정상으로 확인 화면 ({f1.Screen}, {f1.Job?.State}, {before}, 판단 {f1.FakeChecker.Calls})");
            if (f1.Job?.State != JobState.AwaitingConfirm) return; // 1차가 안 됐으면 아래 '호출 없음'은 의미가 없음

            var f2 = NewFlow();
            s.E(f2.Screen == CreationScreen.ResumeOffer && f2.ResumeCandidate?.State == JobState.AwaitingConfirm, $"제안 화면, 확인 대기 job ({f2.Screen})");
            if (f2.ResumeCandidate == null) return;
            var t = f2.ContinueSavedAsync();
            s.E(t.IsCompleted && !f2.Busy && f2.Screen == CreationScreen.Confirm, $"기다리는 작업 없이 바로 확인 화면 ({t.IsCompleted}, {f2.Screen})");
            var after = Stats(f2);
            s.E(after.TotalPosts == before.TotalPosts && after.Lists == before.Lists && after.Balances == before.Balances && f2.FakeChecker.Calls == 0,
                $"재시작 뒤 POST·목록·잔액·판단 호출 없음 (전 {before} / 후 {after}, 판단 {f2.FakeChecker.Calls})");
            s.E(f2.Job != null && f2.Job.PreviewFiles().Length == 3 && f2.Job.PreviewFiles().All(File.Exists), "미리보기 3장은 디스크에서");
            if (f2.Job == null) return;

            await f2.ConfirmAsync();
            var done = Stats(f2);
            s.E(f2.Screen == CreationScreen.Done && done.TotalPosts == 4, $"괜찮아요 → 완료, POST 4 ({f2.Screen}, {done})");
            Calls(s, f2, f2.FakeChecker.Calls);
        }

        static async Task KillDuringRemesh(Scenario s)
        {
            var f1 = NewFlow();
            if (!PrepareInputs(s, f1)) return;
            await f1.StartAsync();
            s.E(f1.Job?.State == JobState.AwaitingConfirm, $"1차 실행: 확인 대기 ({f1.Screen}, {f1.Job?.State})");
            if (f1.Job?.State != JobState.AwaitingConfirm) return;
            var job = await RunAndKill(f1, f1.ConfirmAsync, j => j.Stage(Remesh).TaskId != null && j.Stage(Remesh).Status is "PENDING" or "IN_PROGRESS");
            s.E(job?.State == JobState.Running && job.Confirmed, $"종료 순간: Running, 확인됨 ({job?.State})");
            if (job == null) return;
            var remeshId = job.Stage(Remesh).TaskId;
            Hold(s, f1, remeshId, "리메시");

            var f2 = NewFlow();
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            if (f2.ResumeCandidate == null) return;
            await f2.ContinueSavedAsync();
            var st = Stats(f2);
            s.E(f2.Screen == CreationScreen.Done && f2.Job?.State == JobState.Done, $"완료 ({f2.Screen})");
            if (f2.Job == null) return;
            s.E(f2.Job.Stage(Gen).Mode == DogCreationPipeline.ModeReuse && f2.Job.Stage(Remesh).Mode == DogCreationPipeline.ModePoll
                && f2.Job.Stage(Remesh).TaskId == remeshId, $"3D 재사용, 리메시 같은 작업 이어서 ({f2.Job.Stage(Gen).Mode}, {f2.Job.Stage(Remesh).Mode})");
            s.E(st.PostsOf(Gen) == 1 && st.PostsOf(Remesh) == 1 && st.TotalPosts == 4, $"POST 4 (중복 없음) ({st})");
            Calls(s, f2, f2.FakeChecker.Calls);
        }

        static async Task NotOffered(Scenario s)
        {
            foreach (var (state, dismissed) in new[]
                     {
                         (JobState.Preparing, false), (JobState.Done, false), (JobState.NotRiggable, false), (JobState.Paused, true),
                     })
            {
                Clean();
                var j = MakeJob(FakeDir, JobModes.Fake, state);
                j.Dismissed = dismissed;
                j.Save();
                var f = NewFlow();
                s.E(f.Screen == CreationScreen.Photos && f.ResumeCandidate == null, $"{state}{(dismissed ? " + dismissed" : "")} → 사진 화면 ({f.Screen})");
            }
            foreach (var state in new[] { JobState.Paused, JobState.Running, JobState.Failed, JobState.AwaitingConfirm })
            {
                Clean();
                MakeJob(FakeDir, JobModes.Fake, state);
                var f = NewFlow();
                s.E(f.Screen == CreationScreen.ResumeOffer, $"{state} → 제안 화면 ({f.Screen})");
            }
            Clean();
            var noInput = MakeJob(FakeDir, JobModes.Fake, JobState.Paused);
            Directory.Delete(noInput.InputDir, true);
            s.E(NewFlow().Screen == CreationScreen.Photos, "input 사진 없는 Paused → 사진 화면");
            await Task.CompletedTask;
        }

        static async Task DismissKeepsFolder(Scenario s)
        {
            var f1 = NewFlow();
            var job = await StartAndKill(f1, j => j.Stage(I2I).TaskId != null);
            var f2 = NewFlow();
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            var postsBefore = Stats(f2).TotalPosts;
            f2.DismissSaved();
            s.E(f2.Screen == CreationScreen.Photos && f2.Job == null, $"사진 화면 ({f2.Screen})");
            var re = DogCreationJob.Load(job.Dir);
            s.E(re.Dismissed && Directory.Exists(job.Dir) && re.InputPhotos().Length == 1, "job.json dismissed=true, 폴더·사진 남음");
            s.E(re.State == JobState.Running, $"상태는 그대로 ({re.State})");
            s.E(Stats(f2).TotalPosts == postsBefore, "POST 없음");
            var f3 = NewFlow();
            s.E(f3.Screen == CreationScreen.Photos && f3.ResumeCandidate == null, $"다음 시작: 제안 안 뜸 ({f3.Screen})");
        }

        static async Task FakeJobRealMode(Scenario s)
        {
            // 가짜 job을 실제 모드 job 위치에 둠 (같은 폴더라도 모드로 거름)
            MakeJob(RealDir, JobModes.Fake, JobState.Running);
            var real = new DogCreationFlow(FakeDir, RealDir, startReal: true);
            s.E(real.RealMode && real.Screen == CreationScreen.Photos && real.ResumeCandidate == null, $"실제 모드: 제안 안 뜸 ({real.RealMode}, {real.Screen})");

            MakeJob(FakeDir, JobModes.Fake, JobState.Running);
            var fake = NewFlow();
            s.E(!fake.RealMode && fake.Screen == CreationScreen.ResumeOffer, $"대조: 가짜 모드에서는 뜸 ({fake.Screen})");
            fake.SetRealMode(true);
            s.E(fake.Screen == CreationScreen.Photos && fake.ResumeCandidate == null, $"가짜 → 실제 모드로 바꾸면 제안 사라짐 ({fake.Screen})");
            await Task.CompletedTask;
        }

        static async Task RealJobFakeMode(Scenario s)
        {
            var realJob = MakeJob(FakeDir, JobModes.Real, JobState.Paused);
            MakeJob(FakeDir, null, JobState.AwaitingConfirm); // 모드 없는 예전 job = 실제
            var f = NewFlow();
            s.E(f.Screen == CreationScreen.Photos && f.ResumeCandidate == null, $"가짜 모드: 실제·예전 job 제안 안 뜸 ({f.Screen})");

            // 파이프라인도 막는지: 가짜 클라이언트로 실제 job을 이어 가면 예외, POST 0
            var client = new FakeMeshyClient(f.FakeStatePath);
            client.Reset();
            var pipe = new DogCreationPipeline(client, new PipelineOptions { BaseDir = FakeDir });
            Exception ex = null;
            try { await pipe.RunAsync(DogCreationJob.Load(realJob.Dir)); }
            catch (Exception e) { ex = e; }
            s.E(ex is InvalidOperationException && client.Stats.TotalPosts == 0, $"가짜 클라이언트 + 실제 job → 거부, POST 0 ({ex?.Message})");
        }

        static async Task Legacy85e1(Scenario s)
        {
            var j = MakeJob(RealDir, null, JobState.AwaitingConfirm);
            j.Stage(I2I).TaskId = "real-task-not-called";
            j.Stage(I2I).Status = "SUCCEEDED";
            j.Stage(I2I).ExpiresAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
            j.Save();
            var f = new DogCreationFlow(FakeDir, RealDir, startReal: true);
            s.E(f.Screen == CreationScreen.ResumeOffer && f.ResumeCandidate?.EffectiveMode == JobModes.Real,
                $"실제 모드: 모드 없는 확인 대기 job 제안 ({f.Screen}, {f.ResumeCandidate?.EffectiveMode})");
            s.E(!f.ResumeCandidate.PreviewExpired(DateTimeOffset.UtcNow), "만료 전 → 괜찮아요 가능");

            j.Stage(I2I).ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
            j.Save();
            var re = DogCreationJob.Load(j.Dir);
            s.E(re.PreviewExpired(DateTimeOffset.UtcNow), "expires_at이 지남 → 확인 화면은 다시 만들기만 (네트워크 없이 판단)");
            j.Stage(I2I).ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds() / 1000; // 초 단위도
            j.Save();
            s.E(DogCreationJob.Load(j.Dir).PreviewExpired(DateTimeOffset.UtcNow), "expires_at 초 단위도 만료로 판단");
            // 실제 모드의 이어서 만들기(파이프라인 생성)는 점검에서 하지 않음: 실제 클라이언트·판단기를 만들지 않기 위해
            await Task.CompletedTask;
        }

        static async Task ExpiredResumeAsksSpend(Scenario s)
        {
            var f1 = NewFlow();
            var job = await StartAndKill(f1, j => j.Stage(I2I).TaskId != null && j.Stage(I2I).Status is "PENDING" or "IN_PROGRESS");
            var id = job?.Stage(I2I).TaskId;
            // 앱이 꺼져 있는 동안 작업이 끝나고 보관 기간이 지남
            await Task.Delay((int)(StageSec * 1000) + 300);
            var server = new FakeMeshyClient(f1.FakeStatePath);
            server.ExpireTask(id);
            var before = server.Stats.TotalPosts;

            var f2 = NewFlow();
            f2.AskSpendInFakeMode = true;
            s.E(f2.Screen == CreationScreen.ResumeOffer, $"제안 화면 ({f2.Screen})");
            var run = f2.ContinueSavedAsync();
            var asked = await WaitUntil(() => f2.Screen == CreationScreen.Spend, 10);
            s.E(asked, $"비용 확인 화면이 먼저 뜸 ({f2.Screen})");
            s.E(f2.PendingSpend?.Credits == 18 && f2.PendingSpend.Stages.FirstOrDefault() == I2I,
                $"이미지 6 + 꼬리 처리 최대 2번 12 = 18 ({f2.PendingSpend?.Credits}, {string.Join(" → ", f2.PendingSpend?.Stages ?? new List<string>())})");
            s.E(Stats(f2).TotalPosts == before, $"확인 전 POST 없음 ({Stats(f2)})");
            f2.AnswerSpend(false);
            await run;
            var st = Stats(f2);
            s.E(st.TotalPosts == before && st.PostsOf(I2I) == 1, $"취소 → POST 0 ({st})");
            s.E(f2.Notice == CreationStrings.SpendDeclined && f2.Job.State == JobState.Paused, $"취소 안내, job은 Paused ({f2.Notice}, {f2.Job.State})");
        }

        static async Task ConfirmThenImageExpired(Scenario s)
        {
            var f1 = NewFlow();
            if (!PrepareInputs(s, f1)) return;
            await f1.StartAsync();
            s.E(f1.Job?.State == JobState.AwaitingConfirm, $"1차 실행: 확인 대기 ({f1.Screen}, {f1.Job?.State})");
            if (f1.Job?.State != JobState.AwaitingConfirm) return;
            var server = new FakeMeshyClient(f1.FakeStatePath);
            server.ExpireTask(f1.Job.Stage(I2I).TaskId); // 로컬 expires_at은 아직 남아 있음 (서버에서만 만료)
            var before = server.Stats.TotalPosts;
            s.E(!DogCreationJob.Load(f1.Job.Dir).PreviewExpired(DateTimeOffset.UtcNow), "로컬 job.json으로는 만료 전 (괜찮아요가 보이는 상태)");

            var asked = new List<SpendPlan>();
            var tail = new FakeTailContactChecker { DelayMs = 10 };
            var pipe = new DogCreationPipeline(new FakeMeshyClient(f1.FakeStatePath), new PipelineOptions
            {
                BaseDir = FakeDir,
                TailChecker = tail,
                ConfirmSpend = p => { asked.Add(p); return Task.FromResult(p.Credits == 40); }, // 3D는 진행, 그 밖은 취소
            });
            var job = DogCreationJob.Load(f1.Job.Dir);
            Exception ex = null;
            try { await pipe.ConfirmAsync(job); }
            catch (Exception e) { ex = e; }
            var st = new FakeMeshyClient(f1.FakeStatePath).Stats;
            s.E(asked.Select(a => a.Credits).SequenceEqual(new[] { 40, 12 }), $"확인 40 뒤 새 이미지 12를 따로 물음 ({string.Join(", ", asked.Select(a => a.Credits))})");
            s.E(ex is MeshyException { Kind: MeshyErrorKind.Canceled } && st.TotalPosts == before, $"취소 → POST 0 ({st})");
            s.E(job.State == JobState.Paused, $"job은 Paused ({job.State})");
            s.E(true, $"호출 수 (점검 전체, 1차 실행 포함): {st}, 판단 1차 {f1.FakeChecker.Calls} + 이어서 {tail.Calls}");
        }

        // =====================================================================
        // 도움
        // =====================================================================

        static void Clean()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            Directory.CreateDirectory(FakeDir);
            Directory.CreateDirectory(RealDir);
            MakePhoto();
        }

        /// <summary>새 생성 화면 (= 앱 시작). 가짜 모드, 가짜 서버는 FakeDir/server</summary>
        static DogCreationFlow NewFlow(int tailPreset = 0)
        {
            var f = new DogCreationFlow(FakeDir, RealDir, startReal: false) { FakeStageSeconds = StageSec };
            for (int i = 0; i < tailPreset; i++) f.NextTailPreset();
            f.FakeChecker.DelayMs = 10;
            return f;
        }

        static FakeStats Stats(DogCreationFlow f) => new FakeMeshyClient(f.FakeStatePath).Stats;

        /// <summary>종료 흉내 직후: 끊긴 작업이 지금부터 HoldMs 뒤에 끝나게 늘림.
        /// 가짜 서버는 실제 시간으로 진행해서, 이어하기가 그 단계에 닿기 전에 끝나면 '이어서 폴링'이 아니라 '재사용'이 됨 (12/22 R5·R13이 그래서 갈림)</summary>
        static void Hold(Scenario s, DogCreationFlow f, string taskId, string what)
        {
            if (taskId == null) return; // 종료 순간 확인 줄이 이미 실패로 남음
            var held = new FakeMeshyClient(f.FakeStatePath).HoldTask(taskId, HoldMs);
            s.E(held, $"끊긴 {what} 작업을 {HoldMs / 1000f:0}초 더 진행 중으로 둠 ({(held ? "됨" : "이미 끝나 있음")})");
        }

        /// <summary>이어하기가 끊긴 단계에 닿을 때까지 넉넉히 (R13은 앞 단계 재사용·그림 받기를 거쳐 약 2~3초)</summary>
        const long HoldMs = 6000;

        /// <summary>호출 수 한 줄 (점검 전체, 1차 실행 포함). GET은 가짜 서버가 끝난 작업 조회 때만 파일에 저장해 실제보다 적을 수 있음</summary>
        static void Calls(Scenario s, DogCreationFlow f, int resumedChecks) =>
            s.E(true, $"호출 수 (점검 전체, 1차 실행 포함): {Stats(f)}, 이어서 만들기 뒤 판단 {resumedChecks}");

        /// <summary>만들기 시작 전 입력: 샘플 사진 1장, 어깨 40cm. 안 들어가면 FAIL 한 줄 남기고 false</summary>
        static bool PrepareInputs(Scenario s, DogCreationFlow f)
        {
            if (f.Photos.Count == 0 && !f.TryAddPhoto(PhotoPath, out var e1))
            {
                s.E(false, $"사진 넣기 실패: {e1}");
                return false;
            }
            if (f.ShoulderCm == null && !f.TrySetShoulder("40", out var e2))
            {
                s.E(false, $"어깨 높이 넣기 실패: {e2}");
                return false;
            }
            return true;
        }

        static async Task<DogCreationJob> StartAndKill(DogCreationFlow f, Func<DogCreationJob, bool> when)
        {
            PrepareInputs(new Scenario(), f);
            return await RunAndKill(f, f.StartAsync, when);
        }

        /// <summary>앱 종료 흉내: when이 처음 참일 때의 job.json을 복사 → 중지 → 끝나면 복사본으로 되돌리고 그 job을 돌려줌</summary>
        static async Task<DogCreationJob> RunAndKill(DogCreationFlow f, Func<Task> run, Func<DogCreationJob, bool> when)
        {
            PrepareInputs(new Scenario(), f);
            string snapshot = null, file = null;
            void OnChanged()
            {
                var j = f.Job;
                if (snapshot != null || j == null || !File.Exists(j.JobFile) || !when(j)) return;
                file = j.JobFile;
                snapshot = File.ReadAllText(file);
                f.Stop();
            }
            f.Changed += OnChanged;
            await run();
            f.Changed -= OnChanged;
            if (snapshot == null) return null;
            File.WriteAllText(file, snapshot);
            return DogCreationJob.Load(file);
        }

        static DogCreationJob MakeJob(string baseDir, string mode, JobState state)
        {
            var j = DogCreationJob.Create(baseDir);
            j.Mode = mode;
            j.State = state;
            j.PhotoCount = 1;
            Directory.CreateDirectory(j.InputDir);
            File.Copy(PhotoPath, Path.Combine(j.InputDir, "photo_1.jpg"));
            j.Save();
            return j;
        }

        static async Task<bool> WaitUntil(Func<bool> cond, float seconds)
        {
            var sw = Stopwatch.StartNew();
            while (!cond())
            {
                if (sw.Elapsed.TotalSeconds > seconds) return false;
                await Task.Delay(20);
            }
            return true;
        }

        static void MakePhoto()
        {
            var tex = new Texture2D(64, 48, TextureFormat.RGBA32, false);
            try
            {
                tex.SetPixels32(Enumerable.Repeat(new Color32(200, 160, 120, 255), 64 * 48).ToArray());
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
