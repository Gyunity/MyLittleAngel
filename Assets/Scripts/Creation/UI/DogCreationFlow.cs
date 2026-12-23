// 6일차: 보호자 생성 화면의 상태와 흐름 (UI 코드와 분리). DogCreationUI가 그림.
// 사진 1~3장 → 어깨 높이(cm, 저장만) → 진행(이미지 → 꼬리 확인 → 3D → 리깅 → 완료) → 보호자 확인(괜찮아요 / 다시 만들기).
// 모드 (Docs/day6-plan.md 2장, 3장):
//   가짜 시험: FakeMeshyClient(에디터 전용) + FakeTailContactChecker, 크레딧 없음, 묻지 않음.
//   실제: MeshyDirectClient(UNITY_EDITOR || MESHY_DIRECT_CLIENT) + TailCheckers.ForRealMode() (Claude tc-v1, 없으면 꼬리 확인 없이).
//         유료 요청 전에는 항상 화면의 비용 확인(CreationScreen.Spend)을 거침 (시작 최대 58크레딧 + 꼬리 판단 Anthropic 별도).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using UnityEngine;

namespace MyLittleAngel.Creation.UI
{
    public enum CreationScreen
    {
        Photos,
        Height,
        Progress,
        Confirm,
        Done,
        Error,
        Spend,   // 실제 모드: 유료 요청 전 비용 확인 (파이프라인이 기다림)
        ResumeOffer, // 앱을 켰을 때 끝나지 않은 job이 있음: 이어서 만들기 / 새로 만들기
    }

    public enum CreationStep
    {
        Image,
        TailCheck,
        Build3D,
        Rig,
        Done,
    }

    public class DogCreationFlow : IDisposable
    {
        public const int MaxPhotos = 3;
        public const float MinShoulderCm = 10f, MaxShoulderCm = 120f;

        public static readonly (CreationStep Step, string Label)[] Steps =
        {
            (CreationStep.Image, CreationStrings.StepImage),
            (CreationStep.TailCheck, CreationStrings.StepTailCheck),
            (CreationStep.Build3D, CreationStrings.Step3D),
            (CreationStep.Rig, CreationStrings.StepRig),
            (CreationStep.Done, CreationStrings.StepDone),
        };

        /// <summary>실제 Meshy 모드: 에디터(.env 키)와 MESHY_DIRECT_CLIENT 개발 빌드(meshy.local.json)만</summary>
#if UNITY_EDITOR || MESHY_DIRECT_CLIENT
        public static bool RealModeAvailable => true;
#else
        public static bool RealModeAvailable => false;
#endif
#if UNITY_EDITOR
        public static bool FakeModeAvailable => true;
#else
        public static bool FakeModeAvailable => false;
#endif

        /// <summary>실제 모드 (Meshy 크레딧 사용). 에디터는 가짜 시험으로 시작, 기기 개발 빌드는 실제로 시작</summary>
        public bool RealMode { get; private set; } = !FakeModeAvailable && RealModeAvailable;

        // 실제 모드 꼬리 판단기 (처음 실제 파이프라인을 만들 때 고름)
        ITailContactChecker realChecker;
        bool realCheckerMade;
        public string RealTailNote { get; private set; }

        // 비용 확인 화면 (실제 모드)
        public SpendPlan PendingSpend { get; private set; }
        public string PendingSpendTail { get; private set; }
        TaskCompletionSource<bool> spendTcs;
        bool spendDeclined;

        /// <summary>화면 안 짧은 안내 (비용 확인에서 취소 등). 다음 작업을 시작하면 지움</summary>
        public string Notice { get; private set; }

        public CreationScreen Screen { get; private set; } = CreationScreen.Photos;
        public readonly List<string> Photos = new();
        public float? ShoulderCm { get; private set; }
        public DogCreationJob Job { get; private set; }
        public bool Busy { get; private set; }

        // 진행 표시
        public CreationStep Step { get; private set; }
        public float Percent { get; private set; }   // 지금 phase 안에서 0~100
        public string Detail { get; private set; } = "";
        public int QueuePosition { get; private set; }

        // 오류 화면
        public string ErrorMessage { get; private set; }
        public bool CanResume { get; private set; }

        // 가짜 시험 설정
        public int TailPreset { get; private set; }
        public float FakeStageSeconds = 2f;
        readonly FakeTailContactChecker checker = new();
        /// <summary>가짜 시험 꼬리 판단기 (점검에서 호출 횟수 확인)</summary>
        public FakeTailContactChecker FakeChecker => checker;
        /// <summary>가짜 시험에서도 비용 확인 화면을 띄움 (점검·에디터 확인용, 크레딧은 가짜). 다음 파이프라인부터 적용</summary>
        public bool AskSpendInFakeMode;
        ITailContactChecker activeChecker;
        ITailContactChecker activeConfirmChecker;

        // 앱 재시작 이어하기 (Docs/day6-plan.md 7주차 1번)
        /// <summary>앱을 켰을 때(또는 모드를 바꿨을 때) 찾은 끝나지 않은 job. 지금 모드와 같은 모드로 만든 것만</summary>
        public DogCreationJob ResumeCandidate { get; private set; }

        /// <summary>확인 화면 이미지의 Meshy 작업이 만료됨 (job.json의 expires_at). '괜찮아요' 대신 다시 만들기만 됨</summary>
        public bool PreviewExpired => Job is { State: JobState.AwaitingConfirm } j && j.PreviewExpired(DateTimeOffset.UtcNow);

        /// <summary>상태가 바뀜 (화면을 다시 그림). 메인 스레드에서 옴</summary>
        public event Action Changed;

        DogCreationPipeline pipeline;
        CancellationTokenSource cts;

        readonly string fakeBaseDir;
        readonly string realBaseDir;

        /// <summary>job 위치. 가짜: Temp/MeshyFakeUI. 실제: persistentDataPath (디버그 창 실제 탭과 같은 곳 → 이어하기 목록에 보임)</summary>
        public string BaseDir => RealMode ? realBaseDir ?? Application.persistentDataPath : fakeBaseDir;

        /// <summary>지금 모드의 job.json mode 값</summary>
        public string JobMode => RealMode ? JobModes.Real : JobModes.Fake;

        /// <param name="baseDir">가짜 시험 job 위치 (기본 Temp/MeshyFakeUI)</param>
        /// <param name="realBaseDir">실제 모드 job 위치 (기본 persistentDataPath). 점검에서만 바꿈</param>
        /// <param name="startReal">시작 모드 (기본: 에디터 가짜, 기기 실제). 점검에서만 씀</param>
        public DogCreationFlow(string baseDir = null, string realBaseDir = null, bool? startReal = null)
        {
            fakeBaseDir = baseDir ?? DefaultFakeBaseDir;
            this.realBaseDir = realBaseDir;
            if (startReal is { } r && (r ? RealModeAvailable : FakeModeAvailable)) RealMode = r;
            CheckSavedJob();
        }

        // =====================================================================
        // 0. 앱 재시작 이어하기
        // =====================================================================

        /// <summary>디스크에서 지금 모드의 끝나지 않은 job을 찾아 있으면 제안 화면으로. 네트워크 호출 없음</summary>
        public void CheckSavedJob()
        {
            if (Busy) return;
            DogCreationJob found = null;
            try { found = DogCreationJob.FindLatestResumable(BaseDir, JobMode); }
            catch (Exception e) { Debug.LogWarning($"[DogCreationFlow] 저장된 job 찾기 실패: {e.Message}"); }
            ResumeCandidate = found;
            if (found != null)
            {
                Debug.Log($"[DogCreationFlow] 끝나지 않은 job 있음: {found.DogId} {found.State} (모드 {found.EffectiveMode}, {BaseDir})");
                SetScreen(CreationScreen.ResumeOffer);
            }
            else if (Screen == CreationScreen.ResumeOffer) SetScreen(CreationScreen.Photos);
        }

        /// <summary>제안 화면 '이어서 만들기'. 확인 대기 job은 네트워크 호출 없이 확인 화면으로 (미리보기는 디스크에서).
        /// 그 밖에는 RunAsync: 끝난 단계는 GET으로 재사용, 진행 중인 작업은 task id로 이어서 폴링, 새로 요청해야 하면 비용 확인 먼저</summary>
        public Task ContinueSavedAsync()
        {
            var j = ResumeCandidate;
            if (j == null || Busy) return Task.CompletedTask;
            ResumeCandidate = null;
            Job = j;
            ShoulderCm = j.ShoulderHeightCm;
            ErrorMessage = null;
            Notice = null;
            pipeline = NewPipeline(resetFakeServer: false);
            Debug.Log($"[DogCreationFlow] 이어서 만들기: {j.DogId} {j.State}");
            if (j.State == JobState.AwaitingConfirm)
            {
                if (PreviewExpired) Debug.Log($"[DogCreationFlow] {j.DogId} 확인 화면 이미지 작업이 만료됨 → 다시 만들기만 가능");
                SetScreen(CreationScreen.Confirm);
                return Task.CompletedTask;
            }
            return RunGuarded(ct => Pipe().RunAsync(Job, ct));
        }

        /// <summary>제안 화면 '새로 만들기': job.json에 dismissed만 저장 (폴더는 지우지 않음) → 사진 화면</summary>
        public void DismissSaved()
        {
            var j = ResumeCandidate;
            if (j == null || Busy) return;
            ResumeCandidate = null;
            try
            {
                j.Dismissed = true;
                j.Save();
                Debug.Log($"[DogCreationFlow] {j.DogId} 이어하기 제안 안 함 (dismissed, 폴더는 남김)");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DogCreationFlow] {j.DogId} dismissed 저장 실패: {e.Message}");
            }
            Reset();
        }

        public bool CanSwitchMode => !Busy && FakeModeAvailable && RealModeAvailable;

        /// <summary>가짜 시험 ↔ 실제. 하던 job은 화면에서만 내려놓음 (폴더는 남김). 사진·어깨 높이는 그대로</summary>
        public void SetRealMode(bool real)
        {
            if (Busy || real == RealMode) return;
            if (real ? !RealModeAvailable : !FakeModeAvailable) return;
            RealMode = real;
            pipeline = null;
            Job = null;
            ErrorMessage = null;
            Notice = null;
            ResumeCandidate = null;
            Debug.Log($"[DogCreationFlow] 모드: {(real ? "실제 (Meshy 크레딧 사용)" : "가짜 시험")}");
            SetScreen(Screen == CreationScreen.Height ? CreationScreen.Height : CreationScreen.Photos);
            CheckSavedJob(); // 그 모드의 끝나지 않은 job이 있으면 제안
        }

        /// <summary>개발 칸용: 실제 모드의 Meshy 키 위치와 꼬리 판단기 (키 값은 보이지 않음)</summary>
        public string RealStatusLine
        {
            get
            {
#if UNITY_EDITOR || MESHY_DIRECT_CLIENT
                var meshy = new DevKeyProvider().TryGetKey(out _, out var src)
                    ? $"Meshy 키 있음 ({Path.GetFileName(src)})"
                    : $"Meshy 키 없음: {src}";
                EnsureRealChecker();
                return $"{meshy}\n꼬리 판단: {RealTailNote}";
#else
                return "이 빌드에는 실제 모드가 없음 (MESHY_DIRECT_CLIENT 없음)";
#endif
            }
        }

        ITailContactChecker EnsureRealChecker()
        {
            if (!realCheckerMade)
            {
                realChecker = TailCheckers.ForRealMode(out var note);
                RealTailNote = note;
                realCheckerMade = true;
            }
            return realChecker;
        }

        /// <summary>가짜 시험 job 위치. 에디터: 프로젝트 Temp/MeshyFakeUI (디버그 창 가짜 탭과 따로)</summary>
        public static string DefaultFakeBaseDir =>
            Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "MeshyFakeUI"))
                : Path.Combine(Application.persistentDataPath, "fake-ui");

        /// <summary>가짜 서버 상태 (가짜 job 위치 아래. 앱 재시작 뒤에도 같은 작업이 살아 있음)</summary>
        public string FakeStatePath => Path.Combine(fakeBaseDir, "server", "state.json");

        public string TailPresetLabel => FakeTailContactChecker.Presets[TailPreset].Label;

        public void NextTailPreset()
        {
            TailPreset = (TailPreset + 1) % FakeTailContactChecker.Presets.Length;
            checker.ApplyPreset(TailPreset);
            Notify();
        }

        // =====================================================================
        // 1. 사진
        // =====================================================================

        public bool TryAddPhoto(string path, out string error)
        {
            error = null;
            if (Photos.Count >= MaxPhotos) error = $"사진은 {MaxPhotos}장까지";
            else if (string.IsNullOrEmpty(path) || !File.Exists(path)) error = $"파일 없음: {path}";
            else if (!PhotoPreprocessor.IsSupported(path)) error = "jpg, png만 넣을 수 있어요";
            else if (Photos.Contains(path)) error = "이미 넣은 사진이에요";
            if (error != null) return false;
            Photos.Add(path);
            Notify();
            return true;
        }

        public void RemovePhoto(int index)
        {
            if (index < 0 || index >= Photos.Count) return;
            Photos.RemoveAt(index);
            Notify();
        }

        public bool PhotosReady => Photos.Count >= 1 && Photos.Count <= MaxPhotos;

        public void GoToHeight()
        {
            if (!PhotosReady || Busy) return;
            SetScreen(CreationScreen.Height);
        }

        public void BackToPhotos()
        {
            if (Busy) return;
            SetScreen(CreationScreen.Photos);
        }

        // =====================================================================
        // 2. 어깨 높이
        // =====================================================================

        /// <summary>입력값을 저장만 함 (height_meters 변환 계수 k는 12/17에 정함)</summary>
        public bool TrySetShoulder(string text, out string error)
        {
            error = null;
            if (!float.TryParse((text ?? "").Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var cm)
                || float.IsNaN(cm) || cm < MinShoulderCm || cm > MaxShoulderCm)
            {
                error = CreationStrings.HeightInvalid;
                return false;
            }
            ShoulderCm = cm;
            return true;
        }

        // =====================================================================
        // 3~4. 진행·확인
        // =====================================================================

        /// <summary>만들기 시작 → 리깅용 이미지·꼬리 확인 → 확인 화면</summary>
        public Task StartAsync() => RunGuarded(async ct =>
        {
            if (!PhotosReady) throw new InvalidOperationException("사진 1~3장이 필요함");
            if (ShoulderCm == null) throw new InvalidOperationException("어깨 높이가 없음");
            pipeline = NewPipeline(resetFakeServer: true);
            Job = null;
            Job = await pipeline.StartAsync(Photos.ToList(), MeshyDefaults.DefaultRigHeightMeters, ct, ShoulderCm);
        });

        /// <summary>"괜찮아요": 3D부터 끝까지. 확인 화면 이미지가 만료됐으면 3D를 만들 수 없어 다시 만들기 (비용 확인은 다시 만들기 것 하나만)</summary>
        public Task ConfirmAsync()
        {
            if (PreviewExpired) return RemakeAsync();
            if (TailBlocked)
            {
                // 꼬리가 몸에 붙은 채로는 3D로 넘어가지 않음 (버튼도 꺼져 있지만 한 번 더 막음. 파이프라인도 거절함)
                Debug.Log($"[DogCreationFlow] '괜찮아요' 막힘: {Job.TailBlockedReason}");
                Notice = TailBlockedText;
                Notify();
                return Task.CompletedTask;
            }
            return RunGuarded(ct => Pipe().ConfirmAsync(Job, ct));
        }

        /// <summary>12/22: 꼬리 문제(몸에 붙음, 12/23부터 뿌리 위치 실패도)로 '괜찮아요'가 막힌 job (job.json tailBlocked). 12/22 밤: 꼬리 확인을 못 해서 막힌 job도</summary>
        public bool TailBlocked => Job?.TailBlocked == true;

        /// <summary>막힌 이유에 맞는 안내 (꼬리 붙음 / 꼬리 확인 못 함)</summary>
        public string TailBlockedText => Job?.TailBlockedUnchecked == true ? CreationStrings.ConfirmTailUnchecked : CreationStrings.ConfirmTailBlocked;

        /// <summary>"사진 바꾸기": 확인 화면에서 사진 화면으로. 고른 사진·어깨 높이는 남겨 두고 바꾼 뒤 새로 시작 (지금 job 폴더는 지우지 않음)</summary>
        public void ChangePhotos()
        {
            if (Busy) return;
            Job = null;
            ErrorMessage = null;
            Notice = null;
            SetScreen(CreationScreen.Photos);
        }

        /// <summary>"다시 만들기": 리깅용 이미지를 새로 (꼬리 자동 수정 횟수도 0으로)</summary>
        public Task RemakeAsync() => RunGuarded(ct => Pipe().RegenerateAsync(Job, ct));

        /// <summary>오류·멈춤 뒤 이어하기</summary>
        public Task ResumeAsync() => RunGuarded(ct => Pipe().RunAsync(Job, ct));

        public void Stop()
        {
            if (spendTcs != null) AnswerSpend(false);
            cts?.Cancel();
        }

        // =====================================================================
        // 비용 확인 (실제 모드: 파이프라인의 모든 유료 요청 앞에서 불림)
        // =====================================================================

        Task<bool> AskSpendOnScreen(SpendPlan plan)
        {
            spendTcs?.TrySetResult(false);
            PendingSpend = plan;
            PendingSpendTail = TailCheckers.SpendLine(activeChecker, RealMode ? RealTailNote : "가짜");
            spendTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Debug.Log($"[DogCreationFlow] 비용 확인 화면: {plan.Reason}, 최대 {plan.Credits}크레딧 (잔액 {plan.Balance?.ToString() ?? "?"}) / {PendingSpendTail}");
            SetScreen(CreationScreen.Spend);
            return spendTcs.Task;
        }

        /// <summary>비용 확인 화면의 진행(true) / 취소(false)</summary>
        public void AnswerSpend(bool ok)
        {
            var t = spendTcs;
            if (t == null) return;
            spendTcs = null;
            PendingSpend = null;
            if (!ok) spendDeclined = true;
            Debug.Log($"[DogCreationFlow] 비용 확인: {(ok ? "진행" : "취소 (유료 요청 안 보냄)")}");
            SetScreen(CreationScreen.Progress);
            t.TrySetResult(ok);
        }

        /// <summary>처음 화면으로 (job 폴더는 남김)</summary>
        public void Reset()
        {
            if (Busy) return;
            Job = null;
            Photos.Clear();
            ShoulderCm = null;
            ErrorMessage = null;
            Notice = null;
            SetScreen(CreationScreen.Photos);
        }

        DogCreationPipeline Pipe() => pipeline ??= NewPipeline(resetFakeServer: false);

        DogCreationPipeline NewPipeline(bool resetFakeServer)
        {
            // 실제 모드는 ConfirmSpend가 항상 있음 → 시작·확인(3D)·다시 만들기·이어하기의 모든 유료 요청 앞에서 비용 확인 화면
            activeChecker = RealMode ? EnsureRealChecker() : checker;
            var p = new DogCreationPipeline(NewClient(resetFakeServer), new PipelineOptions
            {
                BaseDir = BaseDir,
                ConfirmSpend = RealMode || AskSpendInFakeMode ? AskSpendOnScreen : null, // 가짜 시험: 기본은 묻지 않음
                TailChecker = activeChecker,
                // 12/22: 1차가 닿음이면 같은 이미지로 한 번 더 확인 (실제 TailCheckers.ConfirmPromptVersion = tc-v4, 가짜는 같은 프리셋)
                TailConfirmChecker = activeConfirmChecker = TailCheckers.ConfirmFor(activeChecker),
                // 12/22 밤: 재생성본(v3i5)은 곧은 꼬리 검사 한 번 (실제 TailCheckers.StraightPromptVersion = tc-v5, 가짜는 같은 프리셋)
                TailStraightChecker = TailCheckers.StraightFor(activeChecker),
                // 12/23: 재생성본의 꼬리 뿌리 위치는 코드로 잼 (무료, 가짜는 항상 통과)
                TailBaseMeter = TailCheckers.BaseFor(activeChecker),
                // 12/23: 꼬리-몸 틈도 코드로 잼 (무료). 재생성본·tail-detach본은 닿음이면 실패, 처음 이미지는 기록만
                TailGapMeter = TailCheckers.GapFor(activeChecker),
            });
            p.Progress += OnProgress;
            p.JobChanged += j =>
            {
                Job = j;
                Notify();
            };
            return p;
        }

        /// <summary>실제: Meshy 직접 호출 (키: 에디터 .env, 기기 meshy.local.json).
        /// 가짜: 가짜 서버. 새로 시작할 때만 비움 (이어하기·확인은 같은 서버 상태에서 작업을 재사용)</summary>
        IMeshyClient NewClient(bool reset)
        {
            if (RealMode)
            {
#if UNITY_EDITOR || MESHY_DIRECT_CLIENT
                return new MeshyDirectClient(new DevKeyProvider());
#else
                throw new NotSupportedException("이 빌드에는 Meshy 직접 호출이 없음 (MESHY_DIRECT_CLIENT 없음)");
#endif
            }
#if UNITY_EDITOR
            var f = new FakeMeshyClient(FakeStatePath);
            if (reset)
                f.Reset(new FakeScenario { StageSeconds = Mathf.Max(0.2f, FakeStageSeconds), RetryAfterSec = 1, LatencyMs = 50 });
            return f;
#else
            throw new NotSupportedException("가짜 시험은 에디터에서만 됨");
#endif
        }

        async Task RunGuarded(Func<CancellationToken, Task> body)
        {
            if (Busy) return;
            Busy = true;
            ErrorMessage = null;
            Notice = null;
            CanResume = false;
            spendDeclined = false;
            cts = new CancellationTokenSource();
            SetScreen(CreationScreen.Progress);
            try
            {
                await body(cts.Token);
                // 확인(3D)·다시 만들기에서 취소하면 파이프라인은 조용히 돌아옴 → 확인 화면 그대로
                if (spendDeclined) Notice = CreationStrings.SpendDeclined;
                SetScreen(ScreenForJob());
            }
            catch (MeshyException e) when (e.Kind == MeshyErrorKind.Canceled && spendDeclined)
            {
                // 시작 전 비용 확인에서 취소: job을 만들지 않음 → 어깨 높이 화면으로. 이어하기 중 취소는 job이 멈춤 상태로 남음
                Notice = CreationStrings.SpendDeclined;
                if (Job == null) SetScreen(CreationScreen.Height);
                else SetScreen(ScreenForJob());
            }
            catch (OperationCanceledException)
            {
                ShowError(CreationStrings.ErrStopped, true);
            }
            catch (MeshyException e)
            {
                Debug.LogWarning($"[DogCreationFlow] {e.Kind}: {e.Message}");
                ShowError(MessageFor(e), Job != null && e.Kind != MeshyErrorKind.Auth);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowError(CreationStrings.ErrGeneric, Job != null);
            }
            finally
            {
                Busy = false;
                cts.Dispose();
                cts = null;
                Notify();
            }
        }

        CreationScreen ScreenForJob()
        {
            switch (Job?.State)
            {
                case JobState.AwaitingConfirm:
                    return CreationScreen.Confirm;
                case JobState.Done:
                    Step = CreationStep.Done;
                    Percent = 100;
                    return CreationScreen.Done;
                case JobState.NotRiggable:
                    ErrorMessage = CreationStrings.ErrNotRiggable;
                    CanResume = false;
                    return CreationScreen.Error;
                default:
                    ErrorMessage = Job?.LastError?.Message ?? CreationStrings.ErrGeneric;
                    CanResume = Job != null;
                    return CreationScreen.Error;
            }
        }

        static string MessageFor(MeshyException e) => e.Kind switch
        {
            MeshyErrorKind.Network or MeshyErrorKind.Server or MeshyErrorKind.RateLimit or MeshyErrorKind.Concurrency => CreationStrings.ErrNetwork,
            MeshyErrorKind.Credits or MeshyErrorKind.KeyLimit => CreationStrings.ErrCredits,
            MeshyErrorKind.Auth => CreationStrings.ErrSetting,
            MeshyErrorKind.BadRequest => CreationStrings.ErrPhoto,
            MeshyErrorKind.TaskFailed when e.ErrorType == "invalid_input" => CreationStrings.ErrPhoto,
            MeshyErrorKind.NotRiggable or MeshyErrorKind.PoseFailed => CreationStrings.ErrNotRiggable,
            MeshyErrorKind.Canceled => CreationStrings.ErrStopped,
            _ => CreationStrings.ErrGeneric,
        };

        void ShowError(string message, bool canResume)
        {
            ErrorMessage = message;
            CanResume = canResume;
            SetScreen(CreationScreen.Error);
        }

        void OnProgress(PipelineProgress pr)
        {
            Step = StepFor(pr);
            Percent = pr.Percent;
            Detail = pr.Message ?? "";
            QueuePosition = pr.QueuePosition;
            Notify();
        }

        /// <summary>파이프라인 단계 → 화면 단계 (이미지 → 꼬리 확인 → 3D → 리깅 → 완료)</summary>
        public static CreationStep StepFor(PipelineProgress pr)
        {
            switch (pr.Stage)
            {
                case StageNames.ImageToImage: return CreationStep.Image;
                case StageNames.TailCheck:
                case StageNames.TailFix:
                case StageNames.TailFix2: return CreationStep.TailCheck;
                case StageNames.MultiImageTo3D:
                case StageNames.Remesh: return CreationStep.Build3D;
                case StageNames.Rig: return CreationStep.Rig;
            }
            // 단계 없는 보고: 사진 준비(Preview), 받는 중·완료(Build)
            if (pr.Phase == PipelinePhase.Preview) return CreationStep.Image;
            return pr.Percent >= 100 ? CreationStep.Done : CreationStep.Rig;
        }

        void SetScreen(CreationScreen s)
        {
            Screen = s;
            Notify();
        }

        void Notify() => Changed?.Invoke();

        public void Dispose()
        {
            spendTcs?.TrySetResult(false);
            spendTcs = null;
            cts?.Cancel();
        }
    }
}
