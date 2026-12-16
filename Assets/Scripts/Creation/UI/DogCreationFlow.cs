// 6일차: 보호자 생성 화면의 상태와 흐름 (UI 코드와 분리). DogCreationUI가 그림.
// 사진 1~3장 → 어깨 높이(cm, 저장만) → 진행(이미지 → 꼬리 확인 → 3D → 리깅 → 완료) → 보호자 확인(괜찮아요 / 다시 만들기).
// 오늘은 가짜 시험 모드만: FakeMeshyClient(에디터 전용) + FakeTailContactChecker, 크레딧 없음 (Docs/day6-plan.md 2장).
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

        /// <summary>6일차: 실제 Meshy 모드는 아직 연결하지 않음 (가짜 시험만)</summary>
        public static bool RealModeAvailable => false;
#if UNITY_EDITOR
        public static bool FakeModeAvailable => true;
#else
        public static bool FakeModeAvailable => false;
#endif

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

        public string BaseDir { get; }

        public DogCreationFlow(string baseDir = null)
        {
            BaseDir = baseDir ?? DefaultFakeBaseDir;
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

        public void Stop() => cts?.Cancel();

        /// <summary>처음 화면으로 (job 폴더는 남김)</summary>
        public void Reset()
        {
            if (Busy) return;
            Job = null;
            Photos.Clear();
            ShoulderCm = null;
            ErrorMessage = null;
            SetScreen(CreationScreen.Photos);
        }

        DogCreationPipeline Pipe() => pipeline ??= NewPipeline(resetFakeServer: false);

        DogCreationPipeline NewPipeline(bool resetFakeServer)
        {
            var p = new DogCreationPipeline(NewClient(resetFakeServer), new PipelineOptions
            {
                BaseDir = BaseDir,
                ConfirmSpend = null,     // 가짜 시험: 묻지 않음 (실제 모드를 붙일 때 화면 확인으로 바꿈)
                TailChecker = checker,
            });
            p.Progress += OnProgress;
            p.JobChanged += j =>
            {
                Job = j;
                Notify();
            };
            return p;
        }

        /// <summary>가짜 서버. 새로 시작할 때만 비움 (이어하기·확인은 같은 서버 상태에서 작업을 재사용)</summary>
        IMeshyClient NewClient(bool reset)
        {
#if UNITY_EDITOR
            var f = new FakeMeshyClient(FakeStatePath);
            if (reset)
                f.Reset(new FakeScenario { StageSeconds = Mathf.Max(0.2f, FakeStageSeconds), RetryAfterSec = 1, LatencyMs = 50 });
            return f;
#else
            throw new NotSupportedException("6일차: 생성 화면은 에디터 가짜 시험만 됨 (실제 모드는 아직 연결 안 함)");
#endif
        }

        async Task RunGuarded(Func<CancellationToken, Task> body)
        {
            if (Busy) return;
            Busy = true;
            ErrorMessage = null;
            CanResume = false;
            cts = new CancellationTokenSource();
            SetScreen(CreationScreen.Progress);
            try
            {
                await body(cts.Token);
                SetScreen(ScreenForJob());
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
            cts?.Cancel();
        }
    }
}
