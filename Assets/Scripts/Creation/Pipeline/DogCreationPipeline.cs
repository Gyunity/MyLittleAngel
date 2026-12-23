// 4일차: 사진 → image-to-image(멀티뷰) → 유저 확인 → multi-image-to-3d → remesh → rigging → walking.glb (R2 고정).
// resume·재시도 규칙은 Tools/meshy-test/run.js(makePlan, runStage, createAndPoll, download)를 옮김:
//   단계마다 GET으로 확인 → SUCCEEDED이고 만료 전이면 재사용 / 진행 중이면 이어서 폴링 / 그 외는 새로 요청.
//   한 단계를 새로 요청하면 뒤 단계도 모두 새로 요청 (입력이 달라지므로).
//   FAILED가 server_error/timeout/service_unavailable이면 같은 요청으로 1회 다시 생성.
// 새로 넣은 것: POST 응답을 못 받으면 다시 보내기 전에 작업 목록에서 같은 종류의 최근 작업을 확인 (이중 과금 방지).
// 6일차: 리깅용 이미지 → 꼬리 판단 → 닿았으면 꼬리 자동 수정 (12/22부터 tail-detach, 그 전 tail-fur-fix) (이미지 세트당 최대 1회) → 재판단 → 확인 대기.
//   12/22 두 단계: tc-v1 닿음 → 같은 이미지로 확인 판단(TailCheckers.ConfirmPromptVersion, tc-v4) → 닿음이면 v3h로 이미지 재생성, 안 닿음이면 tail-detach.
//   재생성·수정 뒤 재판단은 tc-v1 1회 (기록용, 결과와 상관없이 그 이미지로 진행). MeshyDefaults.AutoTailFixMode로 예전 방식으로 되돌림.
//   12/22 저녁: 재판단 둘 다 닿음 → 2번째 재생성 → 그래도 닿으면 '괜찮아요' 막기.
//   12/22 밤: 재생성 프롬프트 v3h·v3h2 → v3i5 (곧은 꼬리). 재생성본 재판단은 곧은 꼬리 검사 tc-v5 한 번 (통과가 아니면 2번째 재생성, 그래도 아니면 막기).
//   12/23: 재생성본은 꼬리 뿌리 위치도 코드로 잼 (TailBaseMeter, 무료). tc-v5 실패 또는 뿌리 위치 실패면 실패. 못 재면 한 번 다시, 그래도 못 재면 막기.
//     같은 날: 꼬리-몸 틈도 코드로 잼 (TailGapMeter, 무료). 재생성본은 셋(tc-v5·뿌리 위치·틈) 중 하나라도 실패면 실패, 못 잰 규칙은 뿌리 위치와 같음.
//     tail-detach본은 tc-v1·확인이 둘 다 닿음이거나 틈이 닿음이면 실패 → v3i5 재생성 (AI가 안 닿음이라 해도 붙은 꼬리를 넘기지 않게).
//     처음 이미지는 틈을 job.json에 기록만 하고 판정(tc-v1 + 확인)은 그대로.
//   12/23: 리깅 확인(rig-check) 단계를 없앰. 리메시 뒤 바로 리깅. 확인은 미리보기 이미지만 보고 포메 2번 모두 False였지만 리깅은 성공했고,
//     리깅 실패는 0크레딧이라 확인(1크레딧)이 필요 없음. 리깅이 실패하면 오류 코드·이유(rigFailure)와 remesh.glb를 남기고 NotRiggable. 1마리 46, 최대 58.
//   상한은 Post()에서 보낼 때마다 job.tailFixAttempts를 먼저 올려 저장하는 것으로 보장 (자동 재시도·다시 보내기도 막힘).
//   수정이 실패하거나 상한에 걸리면 원래 이미지로 진행. 판단이 실패하면 수정 없이 진행. (Docs/day6-plan.md 1장)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using UnityEngine;

namespace MyLittleAngel.Creation.Pipeline
{
    public enum PipelinePhase
    {
        Preview, // 확인 전: 사진 전처리 → 리깅용 이미지 (별도 화면)
        Build,   // 확인 후: 생성 → 리메시 → 리깅 → 다운로드
    }

    public struct PipelineProgress
    {
        public PipelinePhase Phase;
        public float Percent;      // phase 안에서 0~100
        public string Stage;       // StageNames 또는 null
        public string Message;
        public int QueuePosition;  // PENDING일 때 preceding_tasks

        public override string ToString() =>
            $"{Phase} {Percent:0}% {Message}{(QueuePosition > 0 ? $" (대기열 {QueuePosition}번째)" : "")}";
    }

    /// <summary>유료 요청 전에 보여줄 내용 (run.js confirmPlan)</summary>
    public class SpendPlan
    {
        public string Reason;
        public int Credits;
        public int? Balance;
        public List<string> Stages = new();

        public override string ToString() =>
            $"{Reason}\n단계: {string.Join(" → ", Stages)}\n예상 {Credits}크레딧 (잔액 {Balance?.ToString() ?? "?"})\n실패한 작업은 환불됨. server_error/timeout/service_unavailable은 같은 요청으로 1회 자동 재시도.";
    }

    public class PipelineOptions
    {
        /// <summary>job 위치: {BaseDir}/dogs/{id}/. 기본 persistentDataPath</summary>
        public string BaseDir;
        /// <summary>시작·다시 만들기 전 필요한 잔액 (1마리 46)</summary>
        public int MinBalance = MeshyDefaults.R2TotalCost;
        public int MaxPhotos = 3;
        public string ImageModel = MeshyDefaults.ImageModel;
        /// <summary>새 job의 리깅용 이미지 프롬프트 버전. 다시 만들기·이어하기는 job에 저장된 버전을 씀.</summary>
        public string PromptVersion = MeshyDefaults.DefaultPromptVersion;
        public int DownloadAttempts = 3;
        public float DownloadBackoffSec = 2f;
        /// <summary>POST 응답이 없을 때: 보낸 시각 −DedupLeadSec ~ +DedupWindowSec 안에 만들어진 같은 종류 작업을 찾음</summary>
        public int DedupWindowSec = 120;
        public int DedupLeadSec = 10;
        public int ListPageSize = 20;
        /// <summary>유료 요청 전 확인. null이면 묻지 않음 (가짜 클라이언트, 앱 UI가 이미 확인한 경우)</summary>
        public Func<SpendPlan, Task<bool>> ConfirmSpend;
        /// <summary>꼬리 판단. null이면 판단·자동 수정을 하지 않음 (5일차까지와 같은 흐름)</summary>
        public ITailContactChecker TailChecker;
        /// <summary>12/22: 확인 판단 (실제 모드 TailCheckers.ConfirmPromptVersion = tc-v4). TailChecker가 닿음일 때만 같은 이미지로 한 번 더 봄.
        /// 둘 다 닿음 → v3h 재생성, 확인이 안 닿음·실패 → tail-detach.
        /// null이거나 MeshyDefaults.AutoTailFixMode가 detach-only면 확인 없이 tail-detach (예전 방식)</summary>
        public ITailContactChecker TailConfirmChecker;
        /// <summary>12/22 밤: 재생성본(v3i5)의 곧은 꼬리 검사 (실제 모드 TailCheckers.StraightPromptVersion = tc-v5).
        /// 재생성 뒤 재판단을 tc-v1 + 확인 대신 이것 한 번으로. null이면 재생성본도 tc-v1 + 확인 (12/22 저녁 방식)</summary>
        public ITailContactChecker TailStraightChecker;
        /// <summary>12/23: 재생성본(v3i5) 옆모습에서 꼬리 뿌리 위치를 코드로 재기 (실제 모드 SilhouetteTailBaseMeter, 무료).
        /// 두 단계 방식에서만 씀. null이면 재지 않음 (12/22 밤 방식)</summary>
        public ITailBaseMeter TailBaseMeter;
        /// <summary>12/23: 옆모습에서 꼬리-몸 틈을 코드로 재기 (실제 모드 SilhouetteTailGapMeter, 무료).
        /// 재생성본(v3i5)과 tail-detach본은 닿음이면 실패, 처음 이미지는 job.json에 기록만. 두 단계 방식에서만 씀. null이면 재지 않음</summary>
        public ITailGapMeter TailGapMeter;

        public PipelineOptions() => BaseDir = Application.persistentDataPath;
    }

    /// <summary>꼬리 자동 수정 상한에 걸려 수정 요청을 보내지 않음 (파이프라인 안에서 잡아 원래 이미지로 진행)</summary>
    public class TailFixLimitException : Exception
    {
        public TailFixLimitException(string message) : base(message) { }
    }

    public class DogCreationPipeline
    {
        public const string ModeReuse = "reuse";
        public const string ModePoll = "poll";
        public const string ModeNew = "new";
        /// <summary>자동 수정본 미리보기 파일 이름 앞말 (preview/fix_view_1.png)</summary>
        public const string FixPreviewPrefix = "fix_";
        /// <summary>2번째 꼬리 재생성본 미리보기 (preview/fix2_view_1.png)</summary>
        public const string Fix2PreviewPrefix = "fix2_";
        /// <summary>꼬리 문제(몸에 붙음, 뿌리 위치 실패)가 남아 확인('괜찮아요')을 막을 때 보여 줄 말. 12/23: 두 경우에 다 맞는 말로 바꿈 (사용자 결정)</summary>
        public const string TailBlockedMessage = "꼬리 모양이 잘 안 나왔어요. 다시 만들기를 눌러 주세요";
        /// <summary>12/22 밤: 재생성본 곧은 꼬리 검사(tc-v5)가 다시 판단해도 오류 → 확인 못 한 이미지도 3D로 넘기지 않음</summary>
        public const string TailUncheckedMessage = "꼬리 확인을 못 했어요. 다시 만들기를 눌러 주세요";
        /// <summary>곧은 꼬리 검사를 한 이미지당 최대 몇 번 (오류면 한 번 다시)</summary>
        public const int StraightTriesPerImage = 2;
        /// <summary>12/23: 꼬리 뿌리 위치를 한 이미지당 최대 몇 번 (못 재면 파일을 다시 읽어 한 번 더)</summary>
        public const int BaseTriesPerImage = 2;
        /// <summary>12/23: 재생성본·tail-detach본의 꼬리-몸 틈을 한 이미지당 최대 몇 번 (못 재면 한 번 더). 기록만 하는 처음 이미지는 1번</summary>
        public const int GapTriesPerImage = 2;

        /// <summary>막힌 job의 안내 문구 (꼬리 확인 못 함 / 꼬리 붙음)</summary>
        public static string BlockedMessageOf(DogCreationJob job) =>
            job?.TailBlockedUnchecked == true ? TailUncheckedMessage : TailBlockedMessage;

        // 진행률 비중 (automation-plan.md 3장). 리깅용 이미지·꼬리 확인은 별도 화면(Preview)
        // Preview: 이미지 10~60, 받기 60~65, 꼬리 판단 65, 수정 70~88, 수정본 받기 88~92, 재판단 95, 확인 대기 100
        static readonly Dictionary<string, (PipelinePhase phase, float lo, float hi, string msg)> Weights = new()
        {
            [StageNames.ImageToImage] = (PipelinePhase.Preview, 10, 60, "리깅용 이미지 만드는 중"),
            [StageNames.TailFix] = (PipelinePhase.Preview, 70, 88, "꼬리 고치는 중"),
            [StageNames.TailFix2] = (PipelinePhase.Preview, 94, 97, "꼬리 한 번 더 다시 만드는 중"),
            [StageNames.MultiImageTo3D] = (PipelinePhase.Build, 0, 55, "모양 만드는 중"),
            [StageNames.Remesh] = (PipelinePhase.Build, 55, 80, "다듬는 중"),
            [StageNames.Rig] = (PipelinePhase.Build, 80, 95, "뼈대 넣는 중"),
        };

        readonly IMeshyClient client;
        readonly PipelineOptions opt;

        public event Action<PipelineProgress> Progress;
        /// <summary>job.json을 저장할 때마다 (UI 갱신용)</summary>
        public event Action<DogCreationJob> JobChanged;
        public DogCreationJob CurrentJob { get; private set; }
        public PipelineProgress LastProgress { get; private set; }

        class RunContext
        {
            public bool Broken;         // 앞 단계를 새로 요청했으면 뒤 단계도 새로 요청
            public bool SpendApproved;  // 이번 실행의 모든 유료 요청을 확인받았음 (시작, 다시 만들기)
            /// <summary>확인받은 단계 (진행: 3D 단계만, 이어하기: 확인 창에 보인 단계). 여기 없는 단계를 새로 요청하면 다시 물음</summary>
            public readonly HashSet<string> ApprovedStages = new();
        }

        public DogCreationPipeline(IMeshyClient client, PipelineOptions options = null)
        {
            this.client = client ?? throw new ArgumentNullException(nameof(client));
            opt = options ?? new PipelineOptions();
        }

        public static int StageCost(DogCreationJob job, string stage) => stage switch
        {
            StageNames.ImageToImage or StageNames.TailFix or StageNames.TailFix2 => MeshyDefaults.ImageToImageCost(job?.ImageModel ?? MeshyDefaults.ImageModel),
            StageNames.MultiImageTo3D => MeshyDefaults.MultiImageTo3DCost,
            StageNames.Remesh => MeshyDefaults.RemeshCost,
            StageNames.Rig => MeshyDefaults.RigCost,
            _ => 0,
        };

        static readonly string[] BuildStages = StageNames.All.Skip(1).ToArray();

        /// <summary>이미지 세트당 꼬리 처리(Meshy) 최대 횟수: 판단기 없음 0, 확인 판단기 없음(예전 방식) 1, 두 단계 2</summary>
        int MaxTailFixPosts =>
            opt.TailChecker == null ? 0 : opt.TailConfirmChecker != null ? MeshyDefaults.TailFixRounds : 1;

        /// <summary>두 단계 방식으로 돌고 있음 (확인 판단·2번째 재생성 있음)</summary>
        bool TwoStep => opt.TailConfirmChecker != null && MeshyDefaults.AutoTailFixMode == MeshyDefaults.TailFixModeTwoStep;

        /// <summary>12/22 밤: 재생성본은 곧은 꼬리 검사(tc-v5) 한 번으로 판단</summary>
        bool UseStraight => TwoStep && opt.TailStraightChecker != null;

        // =====================================================================
        // 공개 API
        // =====================================================================

        /// <summary>새 job: 잔액 확인(46, 꼬리 판단이 있으면 52, 두 단계면 58) → 사진 전처리 → image-to-image → (꼬리 판단·수정) → 확인 대기에서 반환</summary>
        /// <param name="shoulderHeightCm">보호자가 입력한 어깨 높이. 저장만 함 (height_meters 변환 계수 k는 아직 없음)</param>
        public async Task<DogCreationJob> StartAsync(IReadOnlyList<string> photoPaths, float heightMeters, CancellationToken ct = default,
            float? shoulderHeightCm = null)
        {
            if (photoPaths == null || photoPaths.Count < 1 || photoPaths.Count > opt.MaxPhotos)
                throw new ArgumentException($"사진은 1~{opt.MaxPhotos}장 (현재 {photoPaths?.Count ?? 0}장)");
            foreach (var p in photoPaths)
            {
                if (!File.Exists(p)) throw new FileNotFoundException($"사진 없음: {p}");
                if (!PhotoPreprocessor.IsSupported(p)) throw new ArgumentException($"지원하지 않는 형식: {Path.GetFileName(p)} (jpg, jpeg, png만 받음)");
            }
            if (heightMeters <= 0) throw new ArgumentException($"height_meters는 0보다 커야 함 ({heightMeters})");
            MeshyDefaults.PromptText(opt.PromptVersion); // 모르는 버전이면 유료 요청 전에 멈춤

            if (shoulderHeightCm is { } cm && cm <= 0) throw new ArgumentException($"어깨 높이는 0보다 커야 함 ({cm})");

            var i2iCost = MeshyDefaults.ImageToImageCost(opt.ImageModel);
            var fixCost = MaxTailFixPosts * i2iCost;
            var total = i2iCost + BuildStages.Sum(s => StageCost(null, s)) + fixCost;
            var balance = await CheckBalance("시작", ct, Math.Max(opt.MinBalance, total));
            var stages = opt.TailChecker != null
                ? StageNames.All.Take(1).Append(MeshyDefaults.AutoTailFixSpendLabel).Concat(BuildStages)
                : StageNames.All;
            var reason = opt.TailChecker != null
                ? $"새 강아지 만들기 (최대 예상: 꼬리가 닿으면 자동으로 고치거나 다시 만들기 최대 {MaxTailFixPosts}번 {fixCost}크레딧 포함, " +
                  $"꼬리가 안 닿으면 {total - fixCost}. 이미지 확인 후 3D부터 진행)"
                : "새 강아지 만들기 (전체 예상, 이미지 확인 후 3D부터 진행)";
            if (!await AskSpend(reason, total, balance, stages))
                throw new MeshyException(MeshyErrorKind.Canceled, "유료 요청을 보내지 않음 (확인 창에서 취소)");

            var job = DogCreationJob.Create(opt.BaseDir);
            job.Mode = JobModes.Of(client);
            job.HeightMeters = heightMeters;
            job.ShoulderHeightCm = shoulderHeightCm;
            job.PhotoCount = photoPaths.Count;
            job.ImageModel = opt.ImageModel;
            job.PromptVersion = opt.PromptVersion;
            CurrentJob = job;
            Save(job);
            Debug.Log($"[Pipeline] 새 job {job.DogId} ({job.Dir}), 사진 {photoPaths.Count}장, height_meters {heightMeters}, 어깨 {shoulderHeightCm?.ToString() ?? "-"}cm, " +
                      $"프롬프트 {job.PromptVersion}, 꼬리 판단 {opt.TailChecker?.Name ?? "없음"}");

            await Guard(job, async () =>
            {
                Directory.CreateDirectory(job.InputDir);
                for (int i = 0; i < photoPaths.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    Report(PipelinePhase.Preview, 10f * i / photoPaths.Count, null, $"사진 준비 중 ({i + 1}/{photoPaths.Count})");
                    var r = PhotoPreprocessor.FromFile(photoPaths[i]);
                    Debug.Log($"[Pipeline] 전처리 {r}");
                    File.WriteAllBytes(Path.Combine(job.InputDir, $"photo_{i + 1}.jpg"), DataUriBytes(r.DataUri));
                }
                await RunCore(job, new RunContext { SpendApproved = true }, ct);
            }, ct);
            return job;
        }

        /// <summary>이어하기. 어떤 상태든 다음 정지점(확인 대기, 완료, 실패, 중지)까지 진행. 확인 대기 중이면 POST 없이 그대로 멈춤.</summary>
        public async Task RunAsync(DogCreationJob job, CancellationToken ct = default)
        {
            CheckMode(job);
            CurrentJob = job;
            if (job.State == JobState.Done && File.Exists(job.ModelFile))
            {
                Report(PipelinePhase.Build, 100, null, "완료");
                return;
            }
            await Guard(job, () => RunCore(job, new RunContext(), ct), ct);
        }

        /// <summary>"진행": 확인한 이미지로 3D 생성부터 끝까지</summary>
        public async Task ConfirmAsync(DogCreationJob job, CancellationToken ct = default)
        {
            if (job.State != JobState.AwaitingConfirm)
                throw new InvalidOperationException($"확인 대기 상태가 아님 ({job.State})");
            // 12/22: 꼬리가 몸에 붙은 채로는 3D로 넘어가지 않음 (다시 만들기·사진 바꾸기만)
            if (job.TailBlocked)
                throw new InvalidOperationException(BlockedMessageOf(job));
            CheckMode(job);
            CurrentJob = job;
            if (opt.ConfirmSpend != null)
            {
                int? balance = null;
                try { balance = (await client.GetBalance(ct)).Balance; }
                catch (MeshyException e) { Debug.LogWarning($"[Pipeline] 잔액 확인 실패: {e.Message}"); }
                if (!await AskSpend("진행: 3D 생성 → 리메시 → 리깅", BuildStages.Sum(s => StageCost(job, s)), balance, BuildStages))
                    return; // 확인 대기 그대로
            }
            job.Confirmed = true;
            Save(job);
            // 확인받은 것은 3D 단계뿐. 리깅용 이미지가 만료돼 새로 만들어야 하면 POST 전에 따로 물음 (EnsureSpend)
            var ctx = new RunContext();
            ctx.ApprovedStages.UnionWith(BuildStages);
            await Guard(job, () => RunCore(job, ctx, ct), ct);
        }

        /// <summary>"다시 만들기": 리깅용 이미지를 새로 만들고 다시 확인 대기 (+6크레딧)</summary>
        public async Task RegenerateAsync(DogCreationJob job, CancellationToken ct = default)
        {
            if (job.State == JobState.Done)
                throw new InvalidOperationException("이미 완료된 job. 새로 시작하세요");
            CheckMode(job);
            // 정리한 프롬프트(v3a~v3e 등)면 확인 창·단계 지우기 전에 멈춤 (job은 그대로 둠)
            if (!MeshyDefaults.CanGenerate(job.PromptVersion))
                throw new InvalidOperationException(MeshyDefaults.CannotGenerateMessage(job.PromptVersion));
            CurrentJob = job;
            var balance = await CheckBalance("다시 만들기", ct);
            var cost = StageCost(job, StageNames.ImageToImage);
            var reason = "다시 만들기: 리깅용 이미지";
            var stages = new List<string> { StageNames.ImageToImage };
            if (opt.TailChecker != null)
            {
                var fixCost = MaxTailFixPosts * StageCost(job, StageNames.TailFix);
                reason += $" (꼬리가 닿으면 자동으로 고치거나 다시 만들기 최대 {MaxTailFixPosts}번 +{fixCost}, 최대 예상)";
                cost += fixCost;
                stages.Add(MeshyDefaults.AutoTailFixSpendLabel);
            }
            if (!await AskSpend(reason, cost, balance, stages))
                return;
            ClearStages(job, StageNames.All);
            Save(job);
            Debug.Log($"[Pipeline] {job.DogId} 리깅용 이미지 다시 만들기");
            await Guard(job, () => RunCore(job, new RunContext { SpendApproved = true }, ct), ct);
        }

        // =====================================================================
        // 단계 진행
        // =====================================================================

        async Task RunCore(DogCreationJob job, RunContext ctx, CancellationToken ct)
        {
            if (job.InputPhotos().Length == 0)
                throw new InvalidOperationException("전처리한 사진(input/)이 없음. 새로 시작하세요");
            job.State = JobState.Running;
            job.LastError = null;
            Save(job);

            // ---- 확인 전: 리깅용 이미지 → 꼬리 판단·자동 수정 ----
            var i2i = await EnsureStage(job, ctx, StageNames.ImageToImage, ct);
            await DownloadPreviews(job, i2i, "", 60, 65, ct);
            var confirmedImage = job.Confirmed ? job.BuildImageStage : null;
            await RunTailFlow(job, ctx, i2i, ct);
            if (job.Confirmed && job.BuildImageStage != confirmedImage)
            {
                // 12/23: 확인받은 뒤에 이미지가 바뀜 (새 검사가 생기기 전에 만든 확인 대기 job에서 '괜찮아요' → 재생성, 예: b907) → 새 이미지로 다시 확인받음
                Debug.Log($"[Pipeline] {job.DogId} 확인받은 이미지({confirmedImage})가 {job.BuildImageStage}로 바뀜 → 다시 확인 대기");
                job.Confirmed = false;
                ClearStages(job, BuildStages);
            }
            if (!job.Confirmed || job.TailBlocked)
            {
                // 꼬리가 막힌 job은 확인을 받았더라도 3D로 넘어가지 않음 (Block이 확인을 되돌림)
                job.Confirmed = false;
                job.State = JobState.AwaitingConfirm;
                Save(job);
                Report(PipelinePhase.Preview, 100, StageNames.ImageToImage,
                    job.TailBlocked ? "확인 대기: " + BlockedMessageOf(job) : "리깅용 이미지 확인 대기");
                Debug.Log($"[Pipeline] {job.DogId} 확인 대기: {string.Join(", ", job.PreviewImages)}");
                return;
            }

            // ---- 확인 후 ----
            await EnsureStage(job, ctx, StageNames.MultiImageTo3D, ct);
            var remesh = await EnsureStage(job, ctx, StageNames.Remesh, ct);
            // 12/23: 리깅 확인 없이 바로 리깅. 예전 job에 남은 rig-check 기록은 보지 않음
            MeshyTask rig;
            try
            {
                rig = await EnsureStage(job, ctx, StageNames.Rig, ct);
            }
            catch (MeshyException e) when (e.Kind is MeshyErrorKind.TaskFailed or MeshyErrorKind.PoseFailed)
            {
                await KeepRigFailure(job, remesh, e, ct);
                // Meshy 쪽 일시 오류(자동 재시도 1회 뒤에도 server_error 등)는 강아지 모습 탓이 아님 → Failed로 두어 이어하기로 리깅만 다시
                if (e.Task?.IsRetryableFailure == true) throw;
                job.State = JobState.NotRiggable;
                job.LastError = new JobError
                {
                    Kind = nameof(MeshyErrorKind.NotRiggable),
                    Message = $"리깅 실패: {job.RigFailure}",
                    Hint = "리깅은 0크레딧 (실패는 환불). 네 다리로 서 있는 사진으로 다시 만들기 (remesh.glb는 보관됨)",
                };
                Save(job);
                Debug.LogWarning($"[Pipeline] {job.DogId} {job.State}: {job.LastError}");
                Report(PipelinePhase.Build, Weights[StageNames.Rig].hi, StageNames.Rig, "리깅 실패");
                return;
            }

            Report(PipelinePhase.Build, 95, null, "받는 중");
            await DownloadResult(job, DogCreationJob.ModelFileName, rig.Id, rig.Output?.BasicAnimations?.WalkingGlbUrl,
                t => t.Output?.BasicAnimations?.WalkingGlbUrl, ct);
            job.ModelPath = DogCreationJob.ModelFileName;
            job.State = JobState.Done;
            job.LastError = null;
            Save(job);
            Report(PipelinePhase.Build, 100, null, "완료");
            Debug.Log($"[Pipeline] {job.DogId} 완료: {job.ModelFile}");
        }

        /// <summary>리깅 실패(작업 FAILED 또는 POST 422, 둘 다 과금 없음)의 오류 코드·이유를 job.json에 남기고 리메시 GLB를 보관 (Blender 예비 경로)</summary>
        async Task KeepRigFailure(DogCreationJob job, MeshyTask remesh, MeshyException e, CancellationToken ct)
        {
            job.RigFailure = new RigFailureRecord
            {
                TaskId = e.Task?.Id,
                Type = e.ErrorType,
                Code = e.ErrorCode,
                Message = e.ServerMessage ?? e.Message,
                Utc = DateTime.UtcNow.ToString("o"),
            };
            Save(job);
            try { await DownloadRemesh(job, remesh, ct); }
            catch (DownloadException de) { Debug.LogWarning($"[Pipeline] remesh.glb 보관 실패: {de.Message}"); }
        }

        // =====================================================================
        // 꼬리 판단·자동 수정 (6일차)
        // =====================================================================

        /// <summary>꼬리 판단 → 닿았으면 1번째 처리(tail-detach 또는 v3h 재생성) → 재판단(tc-v1 + 확인) → 둘 다 닿음이면 v3h2로 2번째 재생성 → 재판단
        /// → 그래도 둘 다 닿음이면 확인 막기(tailBlocked). 이미지 세트당 꼬리 처리 최대 MeshyDefaults.TailFixRounds번.
        /// 이미 한 판단은 기록(job.tailChecks)에서 읽고 다시 하지 않음 (이어하기, 확인 대기 중 재시작).
        /// 수정 작업은 EnsureStage로 재사용·이어서 폴링. 수정이 실패하거나 상한에 걸리면 원래 이미지로 진행.</summary>
        async Task RunTailFlow(DogCreationJob job, RunContext ctx, MeshyTask i2i, CancellationToken ct)
        {
            if (opt.TailChecker == null) return;
            var wasUsed = job.TailFixUsed || job.TailFix2Used;
            var set = job.ImageSet;

            var first = job.TailCheck(set, 1) ?? await CheckTail(job, set, 1, i2i.Id, ct);
            MeasureTailGap(job, set, 1, i2i.Id, recordOnly: true); // 12/23: 처음 이미지는 기록만 (판정은 tc-v1 + 확인)
            if (first.Touching != true)
            {
                if (first.Touching == null) Debug.LogWarning($"[Pipeline] {job.DogId} 꼬리 판단 실패 → 수정 없이 진행 ({first.Error})");
                SetRoute(job, TailFixRoutes.None);
                return;
            }

            var route = await DecideFixRoute(job, set, i2i.Id, ct);
            // 재생성 경로 = 원래 이미지에서 tc-v1·확인 판단이 둘 다 닿음. 재생성을 못 하면 원래 이미지로 돌아가되 3D로는 넘어가지 않음 (12/22 저녁 결정)
            var bothTouchingOriginal = TailFixRoutes.IsRegen(route);
            // 재생성은 job 사진이 입력. 아직 보내지 않았는데 사진이 없으면 보내지 않음
            if (bothTouchingOriginal && job.Stage(StageNames.TailFix).IsEmpty && job.InputPhotos().Length == 0)
            {
                FallBackToOriginal(job, wasUsed, "사진 파일(input/photo_*.jpg)이 없어 다시 만들 수 없음");
                Block(job, "원래 이미지에서 꼬리가 붙어 있는데 사진 파일이 없어 다시 만들 수 없음");
                return;
            }

            MeshyTask fix;
            try
            {
                fix = await EnsureStage(job, ctx, StageNames.TailFix, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && (e is TailFixLimitException
                                       || e is MeshyException { Kind: MeshyErrorKind.TaskFailed or MeshyErrorKind.BadRequest or MeshyErrorKind.Canceled }))
            {
                FallBackToOriginal(job, wasUsed, e.Message);
                if (bothTouchingOriginal) Block(job, $"원래 이미지에서 꼬리가 붙어 있는데 다시 만들지 못함: {e.Message}");
                return;
            }

            await DownloadPreviews(job, fix, FixPreviewPrefix, 88, 92, ct);
            job.TailFixUsed = true;
            Save(job);

            // 재판단. 재생성본: 곧은 꼬리 검사 tc-v5 한 번 (12/22 밤) + 꼬리 뿌리 위치·틈 측정 (12/23). tail-detach본: tc-v1 + 확인 판단 + 틈 측정 (확인 판단기가 없으면 tc-v1만, 기록용)
            var (fail2, unchecked2, says2) = bothTouchingOriginal
                ? await JudgeRegen(job, set, 2, fix.Id, ct)
                : await JudgeDetach(job, set, 2, fix.Id, ct);
            if (unchecked2)
            {
                Block(job, $"{route} 결과 꼬리 확인을 못 함: {says2}", @unchecked: true);
                return;
            }
            if (!fail2 || !TwoStep || MeshyDefaults.TailFixRounds < 2)
            {
                Debug.Log($"[Pipeline] {job.DogId} {route} 결과: {says2} → 그 이미지로 진행");
                return;
            }

            // ---- 12/22 저녁: 실패(tail-detach본은 tc-v1·확인 둘 다 닿음 또는 틈 닿음, 재생성본은 tc-v5·뿌리 위치·틈 중 하나라도 실패) → 2번째 재생성 (사진 + TailRegen2PromptVersion) ----
            Debug.Log($"[Pipeline] {job.DogId} {route} 결과: {says2} → {MeshyDefaults.TailRegen2Version}로 한 번 더");
            if (job.Stage(StageNames.TailFix2).IsEmpty && job.TailFix2Attempts == 0 && job.InputPhotos().Length == 0)
            {
                Block(job, "꼬리가 붙어 있는데 사진 파일(input/photo_*.jpg)이 없어 한 번 더 다시 만들 수 없음");
                return;
            }
            MeshyTask fix2;
            try
            {
                fix2 = await EnsureStage(job, ctx, StageNames.TailFix2, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && (e is TailFixLimitException
                                       || e is MeshyException { Kind: MeshyErrorKind.TaskFailed or MeshyErrorKind.BadRequest or MeshyErrorKind.Canceled }))
            {
                // 붙은 이미지(1번째 처리본)로 3D에 가지 않음
                Block(job, $"꼬리가 붙어 있는데 한 번 더 다시 만들지 못함: {e.Message}");
                return;
            }

            await DownloadPreviews(job, fix2, Fix2PreviewPrefix, 97, 98, ct);
            job.TailFix2Used = true;
            Save(job);

            // 2번째는 언제나 재생성본 → 곧은 꼬리 검사 (tc-v5) + 뿌리 위치·틈 측정
            var (fail3, unchecked3, says3) = await JudgeRegen(job, set, 3, fix2.Id, ct);
            if (unchecked3)
                Block(job, $"{MeshyDefaults.TailRegen2Version} 결과 꼬리 확인을 못 함: {says3}", @unchecked: true);
            else if (fail3)
                Block(job, $"{MeshyDefaults.TailRegen2Version} 뒤에도 꼬리 문제: {says3}");
            else
                Debug.Log($"[Pipeline] {job.DogId} {MeshyDefaults.TailRegen2Version} 결과: {says3} → 그 이미지로 진행");
        }

        /// <summary>tail-detach본 판정 = tc-v1 + 확인 판단 + 꼬리-몸 틈 측정(코드, 12/23). AI가 둘 다 닿음이거나 틈이 닿음이면 실패.
        /// tail-detach는 붙은 꼬리를 못 떼는 때가 있고 확인 판단이 또 안 닿음이라 하면 그대로 확인 화면까지 갔음 → 틈이 닿음이면 AI 답과 상관없이 재생성 (사용자 결정).
        /// 틈을 못 재는 경우는 재생성본과 같음: 한 번 다시, 그래도 못 재면 unchecked → 막기</summary>
        async Task<(bool fail, bool unchecked_, string says)> JudgeDetach(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct)
        {
            var (fail, notChecked, says) = await JudgeDetachByAi(job, set, round, imageTaskId, ct);
            AddTailGap(job, set, round, imageTaskId, ref fail, ref notChecked, ref says);
            return (fail || notChecked, notChecked && !fail, says);
        }

        /// <summary>tc-v1 + 확인 판단. 둘 다 닿음이면 실패 (판단 오류는 지금 규칙대로 막지 않음)</summary>
        async Task<(bool fail, bool unchecked_, string says)> JudgeDetachByAi(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct)
        {
            var (main, conf) = await Recheck(job, set, round, imageTaskId, ct);
            return (BothTouching(main, conf), false, $"tc-v1 {Says(main)}, 확인 {Says(conf)}");
        }

        /// <summary>12/23: 재생성본 판정 = 곧은 꼬리 검사(tc-v5) + 꼬리 뿌리 위치 측정(코드) + 꼬리-몸 틈 측정(코드). 하나라도 실패면 실패.
        /// 실패가 없고 하나라도 확인을 못 했으면 unchecked → 호출한 쪽이 '괜찮아요'를 막음. 측정은 무료라 tc-v5가 실패해도 기록용으로 함</summary>
        async Task<(bool fail, bool unchecked_, string says)> JudgeRegen(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct)
        {
            var (aiFail, aiUnchecked, says) = await JudgeRegenByAi(job, set, round, imageTaskId, ct);
            var fail = aiFail && !aiUnchecked;
            var notChecked = aiUnchecked;

            var tailBase = MeasureTailBase(job, set, round, imageTaskId);
            if (tailBase != null)
            {
                says += ", 뿌리 위치 " + (tailBase.Percent is { } p
                    ? $"{(tailBase.Pass == true ? "통과" : "실패")} ({p:0.0}%, 기준 {tailBase.FailPercent:0}%)"
                    : $"{job.TailBaseCount(set, round)}번 모두 못 잼({tailBase.Error})");
                fail |= tailBase.Pass == false;
                notChecked |= tailBase.Pass == null;
            }

            AddTailGap(job, set, round, imageTaskId, ref fail, ref notChecked, ref says);
            return (fail || notChecked, notChecked && !fail, says);
        }

        /// <summary>꼬리 처리본(재생성본, tail-detach본)의 틈을 재서 판정에 더함: 닿음이면 fail, 못 재면 notChecked. 측정기가 없으면 그대로</summary>
        void AddTailGap(DogCreationJob job, int set, int round, string imageTaskId, ref bool fail, ref bool notChecked, ref string says)
        {
            var gap = MeasureTailGap(job, set, round, imageTaskId, recordOnly: false);
            if (gap == null) return;
            says += ", 틈 " + (gap.Touching is { } touching
                ? $"{(touching ? "실패(닿음)" : "통과")} ({gap.Values})"
                : $"{job.TailGapCount(set, round)}번 모두 못 잼({gap.Error})");
            fail |= gap.Touching == true;
            notChecked |= gap.Touching == null;
        }

        /// <summary>재생성본 옆모습에서 꼬리 뿌리 위치를 잼. 못 재면 한 번 다시 (이미지당 최대 BaseTriesPerImage번).
        /// 기록이 있으면 다시 재지 않음 (이어하기. 나중에 기준값을 바꿔도 이미 판정한 이미지는 그때 기준 그대로).
        /// null: 측정기 없음, 또는 측정이 생기기 전에 확인받고 3D로 넘어간 job (진행 중인 job을 새 규칙으로 막지 않게)</summary>
        TailBaseRecord MeasureTailBase(DogCreationJob job, int set, int round, string imageTaskId)
        {
            if (!TwoStep || opt.TailBaseMeter == null) return null;
            var rec = job.TailBase(set, round);
            if (rec == null && job.Confirmed && !job.Stage(StageNames.MultiImageTo3D).IsEmpty) return null;
            for (int tries = job.TailBaseCount(set, round); rec?.Pass == null && tries < BaseTriesPerImage; tries++)
            {
                var r = opt.TailBaseMeter.Measure(job.PreviewFiles());
                rec = new TailBaseRecord
                {
                    ImageSet = set,
                    Round = round,
                    ImageTaskId = imageTaskId,
                    Meter = opt.TailBaseMeter.Name,
                    SideImage = r.SideImage,
                    Percent = r.Percent,
                    FailPercent = TailBaseSilhouette.FailPercent,
                    Pass = r.Pass,
                    Error = r.Error,
                    Utc = DateTime.UtcNow.ToString("o"),
                };
                job.TailBaseChecks.Add(rec);
                Save(job);
                Debug.Log($"[Pipeline] {job.DogId} {rec}");
            }
            return rec;
        }

        /// <summary>옆모습에서 꼬리-몸 틈을 재서 job.json에 남김. 다시 재기·이어하기 규칙은 MeasureTailBase와 같음.
        /// null: 측정기 없음, 또는 이 판정이 생기기 전에 확인받고 3D로 넘어간 job (기록이 없거나, 기록만 하던 때의 기록)</summary>
        /// <param name="recordOnly">true: 처음 이미지. 한 번만 재고 못 재도 그대로 둠 (호출한 쪽이 결과를 쓰지 않음)</param>
        TailGapRecord MeasureTailGap(DogCreationJob job, int set, int round, string imageTaskId, bool recordOnly)
        {
            if (!TwoStep || opt.TailGapMeter == null) return null;
            var rec = job.TailGap(set, round);
            if (rec?.RecordOnly != recordOnly && job.Confirmed && !job.Stage(StageNames.MultiImageTo3D).IsEmpty) return null;
            for (int tries = job.TailGapCount(set, round); rec?.Touching == null && tries < (recordOnly ? 1 : GapTriesPerImage); tries++)
            {
                rec = new TailGapRecord
                {
                    ImageSet = set,
                    Round = round,
                    RecordOnly = recordOnly,
                    ImageTaskId = imageTaskId,
                    Meter = opt.TailGapMeter.Name,
                    Utc = DateTime.UtcNow.ToString("o"),
                };
                rec.Set(opt.TailGapMeter.Measure(job.PreviewFiles()));
                job.TailGapChecks.Add(rec);
                Save(job);
                Debug.Log($"[Pipeline] {job.DogId} {rec}");
            }
            return rec;
        }

        /// <summary>12/22 밤: 재생성본 재판단 = 곧은 꼬리 검사(tc-v5). 통과가 아니면 실패.
        /// 검사가 오류면 한 번 다시 (이미지당 최대 StraightTriesPerImage번). 그래도 오류면 unchecked → 호출한 쪽이 '괜찮아요'를 막음
        /// ("꼬리가 붙은 채로는 3D로 안 넘어감": 확인 못 한 이미지도 넘기지 않음, 사용자 결정).
        /// 검사기가 없으면(가짜 점검의 예전 구성) tc-v1 + 확인 판단.
        /// 기록이 있으면 다시 하지 않음 (이어하기. 오류 기록만 있으면 남은 횟수만큼 다시). 이미 확인받고 3D로 넘어간 예전 job(12/22 밤 전, 재생성본을 tc-v1으로 본 job)은
        /// 새로 검사하지 않고 예전 기록으로 판단 (진행 중인 job을 다시 판단·과금하지 않게)</summary>
        async Task<(bool fail, bool unchecked_, string says)> JudgeRegenByAi(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct)
        {
            if (UseStraight)
            {
                var st = job.TailStraight(set, round);
                var oldRuleInBuild = st == null && job.TailCheck(set, round) != null && job.Confirmed && !job.Stage(StageNames.MultiImageTo3D).IsEmpty;
                if (!oldRuleInBuild)
                {
                    int tries = job.TailStraightCount(set, round);
                    while ((st == null || st.Pass == null) && tries < StraightTriesPerImage)
                    {
                        if (st != null) Debug.LogWarning($"[Pipeline] {job.DogId} 세트 {set} {round}차 곧은 꼬리 검사 오류 → 한 번 다시 ({st.Error})");
                        st = await CheckTail(job, set, round, imageTaskId, ct, TailCheckRecord.PurposeStraight);
                        tries++;
                    }
                    if (st.Pass == null) return (true, true, $"{st.Checker} {tries}번 모두 판단 실패({st.Error})");
                    return (st.Pass == false, false, $"{st.Checker} {SaysStraight(st)}");
                }
                Debug.Log($"[Pipeline] {job.DogId} 세트 {set} {round}차: 예전 규칙으로 확인받고 3D 진행 중 → 곧은 꼬리 검사 안 하고 예전 기록으로");
            }
            return await JudgeDetachByAi(job, set, round, imageTaskId, ct);
        }

        static string SaysStraight(TailCheckRecord r) =>
            r.Pass == null ? $"판단 실패({r.Error})"
                : $"{(r.Pass.Value ? "통과" : "실패")} (앞 꼬리 {(r.FrontTailVisible == true ? "보임" : "안 보임")}, 옆 {(r.TailTouchingBody == true ? "닿음" : "안 닿음")}, 뿌리 {(r.TailBaseMisplaced == null ? "?" : r.TailBaseMisplaced.Value ? "등 중간" : "엉덩이 끝")})";

        /// <summary>꼬리 처리본 재판단: 주 판단(tc-v1) + 확인 판단. 이미 한 판단은 기록에서 읽음.
        /// 확인 판단 기록이 없으면 확인 전(확인 대기·이어하기)에는 새로 함 (12/22 저녁 전에 만든 425d 같은 job도 '괜찮아요' 전에 다시 봄).
        /// 이미 확인받고 3D로 넘어간 job에 주 판단만 있으면 새로 하지 않음 (지난 규칙으로 진행 중인 job을 다시 판단·과금하지 않게)</summary>
        async Task<(TailCheckRecord main, TailCheckRecord confirm)> Recheck(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct)
        {
            var existing = job.TailCheck(set, round);
            var main = existing ?? await CheckTail(job, set, round, imageTaskId, ct);
            var conf = job.TailConfirm(set, round);
            if (conf == null && TwoStep && (existing == null || !job.Confirmed || job.Stage(StageNames.MultiImageTo3D).IsEmpty))
                conf = await CheckTail(job, set, round, imageTaskId, ct, TailCheckRecord.PurposeConfirm);
            return (main, conf);
        }

        static bool BothTouching(TailCheckRecord main, TailCheckRecord confirm) => main?.Touching == true && confirm?.Touching == true;

        static string Says(TailCheckRecord r) => r == null ? "없음" : r.Touching == null ? "판단 실패" : r.Touching.Value ? "닿음" : "안 닿음";

        /// <summary>꼬리가 몸에 붙은 채: 확인 화면에서 '괜찮아요'를 막음 (다시 만들기·사진 바꾸기만). 이미 확인받았다면 되돌리고 3D 단계를 비움</summary>
        /// <param name="unchecked">12/22 밤: 꼬리 확인(tc-v5)을 못 해서 막음 → 안내 문구가 TailUncheckedMessage</param>
        void Block(DogCreationJob job, string why, bool @unchecked = false)
        {
            job.TailBlocked = true;
            job.TailBlockedUnchecked = @unchecked;
            job.TailBlockedReason = why;
            if (job.Confirmed)
            {
                job.Confirmed = false;
                ClearStages(job, BuildStages);
            }
            Save(job);
            Debug.LogWarning($"[Pipeline] {job.DogId} 꼬리 문제가 남음 → 3D로 넘어가지 않음 ('괜찮아요' 막음): {why}");
        }

        void SetRoute(DogCreationJob job, string route)
        {
            if (job.TailFixRoute == route) return;
            job.TailFixRoute = route;
            Save(job);
        }

        /// <summary>1차(tc-v1)가 닿음일 때 꼬리 처리 경로를 정함. 정한 경로는 job.json에 남겨 이어하기에서 다시 판단하지 않음.
        /// 이미 수정 작업을 보낸 세트(예전 job 포함)는 판단 없이 그 작업의 경로를 따름 (작업은 EnsureStage가 재사용·이어서 폴링)</summary>
        async Task<string> DecideFixRoute(DogCreationJob job, int set, string imageTaskId, CancellationToken ct)
        {
            if (job.TailFixRoute is { } saved && saved != TailFixRoutes.None)
                return saved;

            string route;
            var fixRec = job.Stage(StageNames.TailFix);
            if (job.TailFixAttempts > 0 || !fixRec.IsEmpty)
            {
                // 12/22 전에 만든 job: 경로 기록이 없고 tailFixPrompt(없으면 tail-fur-fix)만 있음
                route = job.TailFixPrompt ?? MeshyDefaults.TailFurFixVersion;
                Debug.Log($"[Pipeline] {job.DogId} 이미 보낸 꼬리 수정 작업이 있음 → 확인 판단 없이 그 경로({route})로");
            }
            else if (MeshyDefaults.AutoTailFixMode != MeshyDefaults.TailFixModeTwoStep || opt.TailConfirmChecker == null)
            {
                route = TailFixRoutes.TailDetach;
            }
            else
            {
                var conf = job.TailConfirm(set) ?? await CheckTail(job, set, 1, imageTaskId, ct, TailCheckRecord.PurposeConfirm);
                // 확인 판단이 실패하면 재생성 부작용을 피해 tail-detach
                route = conf.Touching == true ? TailFixRoutes.Regen : TailFixRoutes.TailDetach;
                Debug.Log($"[Pipeline] {job.DogId} 1차 닿음 + 확인 {(conf.Touching == null ? "실패" : conf.Touching.Value ? "닿음" : "안 닿음")} → {route}");
            }
            SetRoute(job, route);
            return route;
        }

        /// <param name="purpose">null: 주 판단기(tc-v1). TailCheckRecord.PurposeConfirm: 확인 판단기로 같은 이미지를 봄.
        /// TailCheckRecord.PurposeStraight: 곧은 꼬리 검사기(tc-v5, 12/22 밤)로 재생성본을 봄 (통과/실패, 두 질문 답·관찰 칸도 기록)</param>
        async Task<TailCheckRecord> CheckTail(DogCreationJob job, int set, int round, string imageTaskId, CancellationToken ct, string purpose = null)
        {
            var confirm = purpose == TailCheckRecord.PurposeConfirm;
            var straight = purpose == TailCheckRecord.PurposeStraight;
            var checker = straight ? opt.TailStraightChecker : confirm ? opt.TailConfirmChecker : opt.TailChecker;
            Report(PipelinePhase.Preview, round switch { 1 => confirm ? 67 : 65, 2 => confirm || straight ? 93 : 92, _ => 99 }, StageNames.TailCheck,
                confirm ? "꼬리 한 번 더 확인 중" : round == 1 ? "꼬리 확인 중" : "꼬리 다시 확인 중");
            var rec = new TailCheckRecord
            {
                ImageSet = set,
                Round = round,
                Purpose = purpose,
                ImageTaskId = imageTaskId,
                Checker = checker.Name,
                Utc = DateTime.UtcNow.ToString("o"),
            };
            try
            {
                var r = await checker.CheckAsync(job.PreviewFiles(), ct)
                        ?? throw new InvalidOperationException("판단 결과가 비어 있음");
                if (straight && r.Pass == null) throw new InvalidOperationException($"곧은 꼬리 검사기({checker.Name})가 통과/실패를 주지 않음");
                rec.Touching = r.Touching;
                rec.Reason = r.Reason;
                if (straight)
                {
                    rec.Pass = r.Pass;
                    rec.FrontTailVisible = r.FrontTailVisible;
                    rec.TailTouchingBody = r.TailTouchingBody;
                    rec.TailBaseMisplaced = r.TailBaseMisplaced;
                    rec.FrontNote = r.FrontNote;
                    rec.BaseNote = r.BaseNote;
                    rec.SideNote = r.SideNote;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                rec.Error = $"{e.GetType().Name}: {e.Message}";
            }
            job.TailChecks.Add(rec);
            Save(job);
            Debug.Log($"[Pipeline] {job.DogId} 꼬리 판단 {rec}");
            return rec;
        }

        /// <summary>자동 수정을 못 했을 때: 원래 이미지로 진행. 수정본으로 이미 확인받았다면 원래 이미지로 다시 확인받음.</summary>
        void FallBackToOriginal(DogCreationJob job, bool wasUsed, string why)
        {
            job.TailFixUsed = false;
            job.TailFix2Used = false;
            job.Stage(StageNames.TailFix).Error = $"원래 이미지로 진행: {why}";
            if (job.Confirmed && wasUsed)
            {
                // 보호자는 수정본을 확인했고 3D 입력도 수정본이었음 → 원래 이미지로 다시 확인, 3D부터 새로
                job.Confirmed = false;
                ClearStages(job, BuildStages);
            }
            Save(job);
            Debug.LogWarning($"[Pipeline] {job.DogId} 꼬리 자동 수정 못 함 → 원래 이미지로 진행: {why}");
        }

        /// <summary>run.js makePlan + runStage: 재사용 / 이어서 폴링 / 새로 요청, 그리고 1회 자동 재시도</summary>
        async Task<MeshyTask> EnsureStage(DogCreationJob job, RunContext ctx, string name, CancellationToken ct)
        {
            var (phase, lo, hi, msg) = Weights[name];
            Report(phase, lo, name, msg);
            var rec = job.Stage(name);
            MeshyTask task = null;
            string mode = ModeNew, note = null;

            if (!ctx.Broken)
            {
                if (rec.TaskId != null)
                {
                    try { task = (await client.GetTask(rec.TaskId, ct)).Task; }
                    catch (MeshyException e) when (e.Kind == MeshyErrorKind.Expired) { note = $"이전 {rec.TaskId}: 404"; }
                    if (task != null)
                    {
                        var expired = task.IsExpired(DateTimeOffset.UtcNow);
                        if (task.Status == MeshyTaskStatus.Succeeded && !expired) mode = ModeReuse;
                        else if (!task.IsTerminal) mode = ModePoll;
                        else note = $"이전 {rec.TaskId}: {task.StatusRaw}{(expired ? " (만료)" : "")}";
                    }
                }
                else if (rec.Status is StageStatus.Creating or StageStatus.NoResponse && rec.PostSentUtcMs is { } sent)
                {
                    // 앱이 POST 도중 꺼졌거나 응답을 못 받음: 작업이 이미 만들어졌는지 목록에서 먼저 확인
                    Debug.LogWarning($"[Pipeline] {name}: 이전 요청({rec.Status})의 응답이 없었음 → 작업 목록 확인");
                    var found = await FindPossiblyCreated(job, name, sent, ct);
                    if (found != null)
                    {
                        Adopt(job, rec, found);
                        mode = ModePoll;
                    }
                    else note = "목록에 없음";
                }
            }

            if (mode == ModeNew)
            {
                ClearStages(job, StageNames.All.SkipWhile(s => s != name));
                rec = job.Stage(name);
            }
            rec.Mode = mode;
            Save(job);
            Debug.Log($"[Pipeline] {name}: {ModeText(mode)}{(rec.TaskId != null ? " " + rec.TaskId : "")}{(note != null ? $" ({note})" : "")}");

            if (mode == ModeNew) task = await CreateAndPoll(job, ctx, name, null, ct);
            else if (mode == ModePoll) task = await Poll(job, name, rec.TaskId, 0, ct);
            else
            {
                UpdateRecord(rec, task);
                Save(job);
            }

            // FAILED가 server_error/timeout/service_unavailable이면 같은 요청으로 1회 다시 생성
            // (꼬리 자동 수정은 다시 생성하지 않음: 이미지 세트당 최대 1회. 실패하면 원래 이미지로 진행)
            if (task.IsRetryableFailure && rec.RetryCount == 0 && !StageNames.IsTailFix(name))
            {
                Debug.LogWarning($"[Pipeline] {name} {task.TaskError} → 같은 요청으로 1회 자동 재시도");
                task = await CreateAndPoll(job, ctx, name, task.Id, ct);
            }

            if (task.Status != MeshyTaskStatus.Succeeded)
                throw MeshyErrorClassifier.FromTask(task)
                      ?? new MeshyException(MeshyErrorKind.TaskFailed, $"{name} {task.StatusRaw}", task: task);

            Report(phase, hi, name, msg);
            return task;
        }

        async Task<MeshyTask> CreateAndPoll(DogCreationJob job, RunContext ctx, string name, string retryOf, CancellationToken ct)
        {
            // 이어하기에서 리깅용 이미지를 새로 만들어야 하는데 프롬프트가 정리됐으면, 확인 창·뒤 단계 지우기 전에 멈춤
            if (name == StageNames.ImageToImage && !MeshyDefaults.CanGenerate(job.PromptVersion))
                throw new InvalidOperationException(MeshyDefaults.CannotGenerateMessage(job.PromptVersion));
            // 꼬리 자동 수정 상한: 확인 창을 띄우기 전에도 한 번 봄 (실제 보장은 Post에서 보낼 때마다)
            if (StageNames.IsTailFix(name)) ThrowIfTailFixLimit(job, name);
            await EnsureSpend(job, ctx, name, ct);
            var body = BuildRequest(job, name);
            // 이 단계를 새로 만들면 뒤 단계 결과는 입력이 달라져 쓸 수 없음
            ctx.Broken = true;
            ClearStages(job, StageNames.IsTailFix(name) ? BuildStages : StageNames.All.SkipWhile(s => s != name).Skip(1));
            if (name == StageNames.ImageToImage)
            {
                // 새 이미지 세트: 자동 수정 횟수 0으로 (판단 기록은 세트 번호로 구분해 남김)
                job.ImageSet++;
                job.TailFixAttempts = 0;
                job.TailFixUsed = false;
                job.TailFixPrompt = null;
                job.TailFixRoute = null;
                job.Stages[StageNames.TailFix] = new StageRecord();
                job.TailFix2Attempts = 0;
                job.TailFix2Used = false;
                job.TailFix2Prompt = null;
                job.Stages[StageNames.TailFix2] = new StageRecord();
                job.TailBlocked = false;
                job.TailBlockedUnchecked = false;
                job.TailBlockedReason = null;
            }
            var rec = job.Stage(name);
            if (retryOf != null)
            {
                rec.RetryCount++;
                rec.RetryOf = retryOf;
                rec.Mode = ModeNew;
            }
            var (id, firstWait) = await Post(job, rec, name, body, ct);
            return await Poll(job, name, id, firstWait, ct);
        }

        /// <summary>POST. 응답을 못 받으면(PossiblyCreated) 목록에서 먼저 찾고, 없을 때만 1회 다시 보냄.</summary>
        async Task<(string id, int firstWait)> Post(DogCreationJob job, StageRecord rec, string name, object body, CancellationToken ct)
        {
            var (phase, lo, _, _) = Weights[name];
            for (int send = 1; ; send++)
            {
                if (StageNames.IsTailFix(name))
                {
                    // 꼬리 처리 상한 보장 (단계마다 1회): 보낼 때마다 횟수를 먼저 올려 저장. 상한이면 보내지 않음.
                    // 앱이 응답 전에 꺼지거나, 응답 없음 뒤 다시 보내려 해도 이 검사를 거침.
                    ThrowIfTailFixLimit(job, name);
                    if (name == StageNames.TailFix2) job.TailFix2Attempts++;
                    else job.TailFixAttempts++;
                }
                // 보내기 전에 저장: 응답 전에 앱이 꺼져도 재개 때 목록 확인을 거침
                rec.TaskId = null;
                rec.Status = StageStatus.Creating;
                rec.PostSentUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                rec.Progress = 0;
                rec.Error = null;
                Save(job);
                Report(phase, lo, name, "요청 보내는 중");
                try
                {
                    var r = await CreateCall(name, body, ct);
                    rec.TaskId = r.TaskId;
                    rec.Status = StageStatus.Created;
                    job.History.Add(r.TaskId);
                    Save(job);
                    Debug.Log($"[Pipeline] {name} task id: {r.TaskId}{(rec.RetryOf != null ? $" (재시도, 이전 {rec.RetryOf})" : "")}");
                    return (r.TaskId, r.RetryAfterSec ?? MeshyDefaults.DefaultPollSec);
                }
                catch (MeshyException e) when (e.PossiblyCreated)
                {
                    rec.Status = StageStatus.NoResponse;
                    rec.Error = e.Message;
                    Save(job);
                    Debug.LogWarning($"[Pipeline] {name} POST 응답 없음 → 작업 목록에서 같은 종류의 최근 작업 확인");
                    // 목록 조회가 실패하면 예외로 멈춤(Paused). 재개 때 다시 확인하므로 확인 없이 다시 보내지 않음.
                    var found = await FindPossiblyCreated(job, name, rec.PostSentUtcMs.Value, ct);
                    if (found != null)
                    {
                        Adopt(job, rec, found);
                        return (found.Id, 0);
                    }
                    if (send >= 2) throw;
                    if (StageNames.IsTailFix(name))
                        throw new TailFixLimitException($"꼬리 처리({name}) POST 응답 없음, 목록에도 없음. 다시 보내지 않음 (단계마다 {MeshyDefaults.MaxAutoTailFix}회)");
                    Debug.LogWarning($"[Pipeline] {name} 목록에 없음 → 다시 보냄");
                }
                catch (MeshyException e)
                {
                    // 402, 422, 400 등: 작업이 만들어지지 않음
                    rec.Status = "CREATE_ERROR";
                    rec.Error = e.Message;
                    Save(job);
                    throw;
                }
            }
        }

        /// <summary>POST를 보낸 시각 기준 [−DedupLeadSec, +DedupWindowSec] 안에 만들어진 같은 종류의 작업 중 이 job이 모르는 것</summary>
        async Task<MeshyTask> FindPossiblyCreated(DogCreationJob job, string name, long sentUtcMs, CancellationToken ct)
        {
            // type 필터 값이 단계마다 확실하지 않아 전체 목록을 받아 task.type으로 맞춤
            var list = await client.ListTasks(null, opt.ListPageSize, ct);
            var lo = sentUtcMs - opt.DedupLeadSec * 1000L;
            var hi = sentUtcMs + opt.DedupWindowSec * 1000L;
            var candidates = list.Tasks
                .Where(t => !string.IsNullOrEmpty(t.Id) && TypeMatches(name, t.Type) && !job.History.Contains(t.Id))
                .Select(t => (task: t, ms: MeshyTask.ToTime(t.CreatedAt)?.ToUnixTimeMilliseconds()))
                .Where(x => x.ms is { } ms && ms >= lo && ms <= hi)
                .OrderBy(x => x.ms)
                .Select(x => x.task)
                .ToList();
            if (candidates.Count > 1)
                Debug.LogWarning($"[Pipeline] {name} 후보 {candidates.Count}개: {string.Join(", ", candidates.Select(c => c.Id))}. 가장 이른 것을 씀");
            Debug.Log(candidates.Count > 0
                ? $"[Pipeline] {name} 목록에서 찾음: {candidates[0].Id} ({candidates[0].StatusRaw}). 다시 보내지 않음"
                : $"[Pipeline] {name} 목록에 해당 작업 없음 (목록 {list.Tasks.Count}개 확인)");
            return candidates.FirstOrDefault();
        }

        static bool TypeMatches(string stage, string type) => stage switch
        {
            StageNames.TailFix or StageNames.TailFix2 => type == StageNames.ImageToImage,
            StageNames.Rig => type is "rig" or "rigging",
            _ => type == stage,
        };

        void Adopt(DogCreationJob job, StageRecord rec, MeshyTask found)
        {
            rec.TaskId = found.Id;
            rec.Status = found.StatusRaw;
            if (!job.History.Contains(found.Id)) job.History.Add(found.Id);
            Save(job);
        }

        async Task<MeshyTask> Poll(DogCreationJob job, string name, string taskId, int firstWait, CancellationToken ct)
        {
            var (phase, lo, hi, msg) = Weights[name];
            var rec = job.Stage(name);
            string lastStatus = null;
            int lastProgress = -1;
            var progress = new SyncProgress<MeshyTask>(t =>
            {
                UpdateRecord(rec, t);
                var p = t.Progress ?? 0;
                // 상태가 바뀌거나 진행률이 10 이상 움직일 때만 저장 (재개에 필요한 건 작업 id와 상태)
                if (t.StatusRaw != lastStatus || Math.Abs(p - lastProgress) >= 10)
                {
                    Save(job);
                    lastStatus = t.StatusRaw;
                    lastProgress = p;
                }
                Report(phase, lo + (hi - lo) * Mathf.Clamp(p, 0, 100) / 100f, name, msg,
                    t.Status == MeshyTaskStatus.Pending ? t.PrecedingTasks ?? 0 : 0);
            });
            var task = await MeshyTaskPoller.PollUntilTerminal(client, taskId, firstWait, progress, ct);
            UpdateRecord(rec, task);
            Save(job);
            Debug.Log($"[Pipeline] {name} {taskId} → {task.StatusRaw}, credits {task.ConsumedCredits?.ToString() ?? "-"}");
            return task;
        }

        static void UpdateRecord(StageRecord rec, MeshyTask t)
        {
            rec.Status = t.StatusRaw;
            if (t.Progress.HasValue) rec.Progress = t.Progress.Value;
            rec.ConsumedCredits = t.ConsumedCredits;
            rec.ExpiresAt = t.ExpiresAt;
            rec.Error = t.Status == MeshyTaskStatus.Failed ? t.TaskError?.ToString() : null;
        }

        /// <summary>이어하기 등에서 확인 없이 새 유료 요청이 생길 때 한 번 묻기</summary>
        async Task EnsureSpend(DogCreationJob job, RunContext ctx, string name, CancellationToken ct)
        {
            if (ctx.SpendApproved || opt.ConfirmSpend == null)
            {
                ctx.SpendApproved = true;
                return;
            }
            if (ctx.ApprovedStages.Contains(name)) return;
            var stages = job.Confirmed && !StageNames.IsTailFix(name)
                ? StageNames.All.SkipWhile(s => s != name).ToList()
                : new List<string> { name };
            var cost = stages.Sum(s => StageCost(job, s));
            var shown = stages.Select(s => StageNames.IsTailFix(s) ? MeshyDefaults.AutoTailFixSpendLabel : s).ToList();
            var reason = $"이어하기: {name}부터 새로 요청";
            if (name == StageNames.ImageToImage && opt.TailChecker != null)
            {
                // 새 이미지 세트는 꼬리 처리가 최대 MaxTailFixPosts번 더 생길 수 있음 (시작·다시 만들기 확인과 같게 최대치)
                stages.Add(StageNames.TailFix);
                if (MaxTailFixPosts >= 2) stages.Add(StageNames.TailFix2);
                cost += MaxTailFixPosts * StageCost(job, StageNames.TailFix);
                shown.Insert(1, MeshyDefaults.AutoTailFixSpendLabel);
                reason += $" (꼬리 자동으로 고치거나 다시 만들기 최대 {MaxTailFixPosts}번 포함 최대 예상)";
            }
            int? balance = null;
            try { balance = (await client.GetBalance(ct)).Balance; }
            catch (MeshyException e) { Debug.LogWarning($"[Pipeline] 잔액 확인 실패: {e.Message}"); }
            if (!await AskSpend(reason, cost, balance, shown))
                throw new MeshyException(MeshyErrorKind.Canceled, "유료 요청을 보내지 않음 (확인 창에서 취소)");
            ctx.ApprovedStages.UnionWith(stages);
        }

        /// <summary>가짜 job을 실제 클라이언트로(진짜 POST), 실제 job을 가짜 클라이언트로(가짜 task id가 섞임) 이어 가지 않음.
        /// mode가 없는 예전 job은 막지 않음 (디버그 창 가짜 탭의 예전 job도 그대로 이어 갈 수 있게)</summary>
        void CheckMode(DogCreationJob job)
        {
            if (string.IsNullOrEmpty(job.Mode)) return;
            var mine = JobModes.Of(client);
            if (job.Mode != mine)
                throw new InvalidOperationException($"{job.DogId}는 {job.Mode} 모드 job이라 {mine} 모드로 이어 가지 않음");
        }

        object BuildRequest(DogCreationJob job, string name)
        {
            switch (name)
            {
                case StageNames.ImageToImage:
                    var req = new ImageToImageRequest { AiModel = job.ImageModel, Prompt = MeshyDefaults.PromptText(job.PromptVersion) };
                    foreach (var p in job.InputPhotos())
                        req.ReferenceImageUrls.Add("data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(p)));
                    if (req.ReferenceImageUrls.Count == 0) throw new InvalidOperationException("전처리한 사진이 없음");
                    return req;
                case StageNames.TailFix:
                    // 어떤 경로·문구로 보냈는지 job에 남김 (Post가 보내기 전에 저장)
                    if (TailFixRoutes.IsRegen(job.TailFixRoute))
                    {
                        // 재생성: job 사진 + R2 프롬프트 TailRegenPromptVersion(12/22 v3h, 12/22 밤부터 v3i5)으로 새로 만듦 (input_task_id 없음)
                        var regen = new ImageToImageRequest
                        {
                            AiModel = job.ImageModel,
                            Prompt = MeshyDefaults.PromptText(MeshyDefaults.TailRegenPromptVersion),
                            InputTaskId = null,
                            GenerateMultiView = true,
                            IsTailFix = true,
                        };
                        foreach (var p in job.InputPhotos())
                            regen.ReferenceImageUrls.Add("data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(p)));
                        // RunTailFlow가 먼저 막지만, 혹시 사이에 사진이 없어지면 보내지 않음 (catch에서 FallBackToOriginal + 막기)
                        if (regen.ReferenceImageUrls.Count == 0) throw new TailFixLimitException($"사진 파일이 없어 {MeshyDefaults.TailRegenPromptVersion}로 다시 만들 수 없음");
                        job.TailFixPrompt = MeshyDefaults.TailRegenVersion;
                        return regen;
                    }
                    // 이전 이미지 고치기: 사진 대신 리깅용 이미지 작업 id (null은 직렬화에서 빠짐). 12/22부터 tail-detach
                    job.TailFixPrompt = MeshyDefaults.AutoTailFixVersion;
                    return new ImageToImageRequest
                    {
                        AiModel = job.ImageModel,
                        Prompt = MeshyDefaults.AutoTailFixPrompt,
                        ReferenceImageUrls = null,
                        InputTaskId = RequireTaskId(job, StageNames.ImageToImage),
                        GenerateMultiView = true,
                        IsTailFix = true,
                    };
                case StageNames.TailFix2:
                {
                    // 12/22 저녁: 2번째 재생성. job 사진 + TailRegen2PromptVersion (input_task_id 없음)
                    var regen2 = new ImageToImageRequest
                    {
                        AiModel = job.ImageModel,
                        Prompt = MeshyDefaults.PromptText(MeshyDefaults.TailRegen2PromptVersion),
                        InputTaskId = null,
                        GenerateMultiView = true,
                        IsTailFix = true,
                    };
                    foreach (var p in job.InputPhotos())
                        regen2.ReferenceImageUrls.Add("data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(p)));
                    if (regen2.ReferenceImageUrls.Count == 0)
                        throw new TailFixLimitException($"사진 파일이 없어 {MeshyDefaults.TailRegen2PromptVersion}로 다시 만들 수 없음");
                    job.TailFix2Prompt = MeshyDefaults.TailRegen2Version;
                    return regen2;
                }
                case StageNames.MultiImageTo3D:
                    // 꼬리 자동 수정본으로 진행하면 수정 작업, 아니면 원래 이미지 작업
                    return new MultiImageTo3DRequest { InputTaskId = RequireTaskId(job, job.BuildImageStage) };
                case StageNames.Remesh:
                    return new RemeshRequest { InputTaskId = RequireTaskId(job, StageNames.MultiImageTo3D) };
                case StageNames.Rig:
                    return new RigRequest { InputTaskId = RequireTaskId(job, StageNames.Remesh), HeightMeters = job.HeightMeters };
                default:
                    throw new ArgumentException(name);
            }
        }

        static string RequireTaskId(DogCreationJob job, string stage) =>
            job.Stage(stage).TaskId ?? throw new InvalidOperationException($"{stage} 작업 id 없음");

        Task<MeshyCreateResult> CreateCall(string name, object body, CancellationToken ct) => name switch
        {
            StageNames.ImageToImage or StageNames.TailFix or StageNames.TailFix2 => client.CreateImageToImage((ImageToImageRequest)body, ct),
            StageNames.MultiImageTo3D => client.CreateMultiImageTo3D((MultiImageTo3DRequest)body, ct),
            StageNames.Remesh => client.CreateRemesh((RemeshRequest)body, ct),
            StageNames.Rig => client.CreateRig((RigRequest)body, ct),
            _ => throw new ArgumentException(name),
        };

        /// <summary>단계 기록을 비움. history에는 남김. image-to-image를 비우면 확인도 다시 받아야 함.</summary>
        static void ClearStages(DogCreationJob job, IEnumerable<string> stages)
        {
            foreach (var s in stages.ToList())
            {
                job.Stages[s] = new StageRecord();
                if (s == StageNames.ImageToImage)
                {
                    job.PreviewImages.Clear();
                    job.Confirmed = false;
                    // 수정본은 원래 이미지에서 나온 것이라 함께 비움. 횟수는 새 이미지를 요청할 때 0으로 (CreateAndPoll)
                    job.Stages[StageNames.TailFix] = new StageRecord();
                    job.TailFixUsed = false;
                    job.Stages[StageNames.TailFix2] = new StageRecord();
                    job.TailFix2Used = false;
                    // tailBlocked는 새 이미지를 요청할 때 풂 (CreateAndPoll). 그 전까지는 '괜찮아요'를 계속 막음
                }
                if (s == StageNames.Remesh)
                {
                    // 예전 job(12/23 전)의 리깅 확인 기록: 입력이던 리메시를 비우므로 함께 지움
                    job.Stages.Remove(StageNames.RigCheck);
                    job.Riggable = null;
                    job.RigReasons = null;
                }
                if (s == StageNames.Rig) job.RigFailure = null;
            }
        }

        // =====================================================================
        // 다운로드
        // =====================================================================

        /// <param name="prefix">"" = 원래 이미지 (preview/view_n), FixPreviewPrefix = 꼬리 자동 수정본 (preview/fix_view_n). 둘 다 남기고 보여 줄 쪽을 PreviewImages에</param>
        async Task DownloadPreviews(DogCreationJob job, MeshyTask i2i, string prefix, float lo, float hi, CancellationToken ct)
        {
            var urls = i2i.Output?.ImageUrls;
            if (urls == null || urls.Count == 0)
                throw new DownloadException($"image-to-image {i2i.Id} 결과에 image_urls 없음");
            var stage = prefix == Fix2PreviewPrefix ? StageNames.TailFix2 : prefix == FixPreviewPrefix ? StageNames.TailFix : StageNames.ImageToImage;
            var rels = new List<string>();
            for (int i = 0; i < urls.Count; i++)
            {
                int idx = i;
                var rel = $"preview/{prefix}view_{i + 1}{UrlExt(urls[i], ".png")}";
                await DownloadResult(job, rel, i2i.Id, urls[i], t => t.Output?.ImageUrls?.ElementAtOrDefault(idx), ct);
                rels.Add(rel);
                Report(PipelinePhase.Preview, lo + (hi - lo) * (i + 1) / urls.Count, stage, "이미지 받는 중");
            }
            job.PreviewImages = rels;
            Save(job);
        }

        Task DownloadRemesh(DogCreationJob job, MeshyTask remesh, CancellationToken ct)
        {
            job.RemeshPath = DogCreationJob.RemeshFileName;
            return DownloadResult(job, DogCreationJob.RemeshFileName, remesh.Id, remesh.Output?.ModelUrls?.Glb,
                t => t.Output?.ModelUrls?.Glb, ct);
        }

        /// <summary>.part로 받은 뒤 이름 변경, 3회. 재시도 때는 GET /tasks/{id}로 새 URL. 같은 작업에서 이미 받은 파일이면 건너뜀.</summary>
        async Task DownloadResult(DogCreationJob job, string rel, string taskId, string firstUrl, Func<MeshyTask, string> pick, CancellationToken ct)
        {
            var full = Path.Combine(job.Dir, rel);
            if (job.Downloads.TryGetValue(rel, out var from) && from == taskId && File.Exists(full))
            {
                Debug.Log($"[Pipeline] 있음: {rel}");
                return;
            }
            await GlbDownloader.DownloadAsync(firstUrl, async c => pick((await client.GetTask(taskId, c)).Task), full,
                opt.DownloadAttempts, opt.DownloadBackoffSec, ct);
            job.Downloads[rel] = taskId;
            Save(job);
        }

        static string UrlExt(string url, string fallback)
        {
            try
            {
                var e = Path.GetExtension(new Uri(url).AbsolutePath);
                return string.IsNullOrEmpty(e) ? fallback : e.ToLowerInvariant();
            }
            catch { return fallback; }
        }

        // =====================================================================
        // 공통
        // =====================================================================

        /// <summary>예외를 job 상태로 남기고 다시 던짐. 중지·네트워크·402는 Paused(이어하기), 작업 실패·422·다운로드 실패는 Failed.</summary>
        async Task Guard(DogCreationJob job, Func<Task> body, CancellationToken ct)
        {
            try
            {
                await body();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetError(job, JobState.Paused, nameof(MeshyErrorKind.Canceled), "중지됨", "이어하기로 계속 (Meshy 서버 작업은 계속 진행되고 재사용됨)");
                throw;
            }
            catch (MeshyException e)
            {
                var state = e.Kind is MeshyErrorKind.TaskFailed or MeshyErrorKind.PoseFailed or MeshyErrorKind.BadRequest
                    ? JobState.Failed : JobState.Paused;
                SetError(job, state, e.Kind.ToString(), e.Message, e.Hint);
                throw;
            }
            catch (DownloadException e)
            {
                SetError(job, JobState.Failed, "Download", e.Message, "이어하기로 다시 받기 (완료된 작업은 재사용, URL은 GET으로 새로 받음)");
                throw;
            }
            catch (Exception e)
            {
                SetError(job, JobState.Failed, e.GetType().Name, e.Message, null);
                throw;
            }
        }

        void SetError(DogCreationJob job, JobState state, string kind, string message, string hint)
        {
            job.State = state;
            job.LastError = new JobError { Kind = kind, Message = message, Hint = hint };
            Save(job);
            Debug.LogWarning($"[Pipeline] {job.DogId} {state}: {job.LastError}");
        }

        async Task<int> CheckBalance(string what, CancellationToken ct, int? min = null)
        {
            var need = min ?? opt.MinBalance;
            var b = (await client.GetBalance(ct)).Balance;
            if (b < need)
                throw new MeshyException(MeshyErrorKind.Credits, $"{what}: 잔액 {b} < 필요 {need}크레딧");
            return b;
        }

        static void ThrowIfTailFixLimit(DogCreationJob job, string stage)
        {
            var sent = stage == StageNames.TailFix2 ? job.TailFix2Attempts : job.TailFixAttempts;
            if (sent >= MeshyDefaults.MaxAutoTailFix)
                throw new TailFixLimitException(
                    $"꼬리 처리({stage})는 이미지 세트당 {MeshyDefaults.MaxAutoTailFix}회 (세트 {job.ImageSet}에서 이미 {sent}회 보냄)");
            if (job.TailFixTotalAttempts >= MeshyDefaults.MaxTailFixRounds)
                throw new TailFixLimitException(
                    $"꼬리 처리는 이미지 세트당 최대 {MeshyDefaults.MaxTailFixRounds}번 (세트 {job.ImageSet}에서 이미 {job.TailFixTotalAttempts}번 보냄)");
        }

        async Task<bool> AskSpend(string reason, int credits, int? balance, IEnumerable<string> stages)
        {
            if (opt.ConfirmSpend == null) return true;
            var ok = await opt.ConfirmSpend(new SpendPlan { Reason = reason, Credits = credits, Balance = balance, Stages = stages.ToList() });
            if (!ok) Debug.Log("[Pipeline] 확인 창에서 취소. 유료 요청을 보내지 않았음");
            return ok;
        }

        void Save(DogCreationJob job)
        {
            job.Save();
            JobChanged?.Invoke(job);
        }

        void Report(PipelinePhase phase, float percent, string stage, string message, int queue = 0)
        {
            LastProgress = new PipelineProgress { Phase = phase, Percent = percent, Stage = stage, Message = message, QueuePosition = queue };
            Progress?.Invoke(LastProgress);
        }

        static string ModeText(string mode) => mode switch
        {
            ModeReuse => "재사용",
            ModePoll => "이어서 폴링",
            _ => "새로 요청",
        };

        static byte[] DataUriBytes(string dataUri) => Convert.FromBase64String(dataUri.Substring(dataUri.IndexOf(',') + 1));

        /// <summary>Progress&lt;T&gt;는 콜백을 나중에 실행해 폴링이 끝난 뒤 옛 진행률이 올 수 있어 바로 실행하는 구현을 씀</summary>
        sealed class SyncProgress<T> : IProgress<T>
        {
            readonly Action<T> action;
            public SyncProgress(Action<T> action) => this.action = action;
            public void Report(T value) => action(value);
        }
    }
}
