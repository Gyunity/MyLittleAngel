// 6일차: 보호자 생성 화면의 상태와 흐름 (UI 코드와 분리). DogCreationUI가 그림.
// 사진 1~3장 → 어깨 높이(cm, 저장만) → 진행(이미지 → 꼬리 확인 → 3D → 리깅 → 완료) → 보호자 확인(괜찮아요 / 다시 만들기).
// 모드 (Docs/day6-plan.md 2장, 3장):
//   가짜 시험: FakeMeshyClient(에디터 전용) + FakeTailContactChecker, 크레딧 없음, 묻지 않음.
//   실제: MeshyDirectClient(UNITY_EDITOR || MESHY_DIRECT_CLIENT) + TailCheckers.ForRealMode() (Claude tc-v1, 없으면 꼬리 확인 없이).
//         유료 요청 전에는 항상 화면의 비용 확인(CreationScreen.Spend)을 거침 (시작 최대 53크레딧 + 꼬리 판단 Anthropic 별도).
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

        /// <summary>상태가 바뀜 (화면을 다시 그림). 메인 스레드에서 옴</summary>
        public event Action Changed;

        DogCreationPipeline pipeline;
        CancellationTokenSource cts;

        readonly string fakeBaseDir;

        /// <summary>job 위치. 가짜: Temp/MeshyFakeUI. 실제: persistentDataPath (디버그 창 실제 탭과 같은 곳 → 이어하기 목록에 보임)</summary>
        public string BaseDir => RealMode ? Application.persistentDataPath : fakeBaseDir;

        public DogCreationFlow(string baseDir = null)
        {
            fakeBaseDir = baseDir ?? DefaultFakeBaseDir;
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
            Debug.Log($"[DogCreationFlow] 모드: {(real ? "실제 (Meshy 크레딧 사용)" : "가짜 시험")}");
            SetScreen(Screen == CreationScreen.Height ? CreationScreen.Height : CreationScreen.Photos);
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

        static string FakeStatePath => Path.Combine(DefaultFakeBaseDir, "server", "state.json");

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

        /// <summary>"괜찮아요": 3D부터 끝까지</summary>
        public Task ConfirmAsync() => RunGuarded(ct => Pipe().ConfirmAsync(Job, ct));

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
            PendingSpendTail = TailCheckers.SpendLine(realChecker, RealTailNote);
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
            var p = new DogCreationPipeline(NewClient(resetFakeServer), new PipelineOptions
            {
                BaseDir = BaseDir,
                ConfirmSpend = RealMode ? AskSpendOnScreen : null, // 가짜 시험: 묻지 않음
                TailChecker = RealMode ? EnsureRealChecker() : checker,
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
                case StageNames.TailFix: return CreationStep.TailCheck;
                case StageNames.MultiImageTo3D:
                case StageNames.Remesh: return CreationStep.Build3D;
                case StageNames.RigCheck:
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
