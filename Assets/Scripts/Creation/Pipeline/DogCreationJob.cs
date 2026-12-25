// 4일차: 강아지 1마리 생성 작업의 상태. persistentDataPath/dogs/{dogId}/job.json에 저장.
// 단계마다 작업 id와 상태를 바로 저장하므로 앱이 꺼져도 DogCreationPipeline.RunAsync로 이어감 (run.js log.json 역할).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;
using UnityEngine.Scripting;

namespace MyLittleAngel.Creation.Pipeline
{
    public enum JobState
    {
        Preparing,       // 사진 전처리 중
        Running,         // 진행 중 (앱이 이 상태로 꺼졌으면 RunAsync로 이어감)
        AwaitingConfirm, // 리깅용 이미지 3장 확인 대기 ("진행" 또는 "다시 만들기")
        Paused,          // 중지, 네트워크·402 등. RunAsync로 이어감
        Done,            // model.glb 있음
        Failed,          // 작업 실패 (재시도 후에도), 422, 다운로드 실패. RunAsync로 다시 시도 가능
        NotRiggable,     // 리깅 실패 (작업 FAILED 또는 422, 0크레딧). 이유는 rigFailure, remesh.glb만 있음. 12/23 전 job은 rig check riggable=false
    }

    /// <summary>job을 만든 모드 (job.json "mode")</summary>
    public static class JobModes
    {
        public const string Fake = "fake";
        public const string Real = "real";

        public static string Of(Meshy.IMeshyClient client) => client.IsFake ? Fake : Real;
    }

    /// <summary>단계 이름 = 작업 type 값 (목록 확인에서 task.type과 비교)</summary>
    public static class StageNames
    {
        public const string ImageToImage = "image-to-image";
        public const string MultiImageTo3D = "multi-image-to-3d";
        public const string Remesh = "remesh";
        /// <summary>12/23에 없앤 단계. 예전 job.json에 기록이 남아 있을 수 있고, 파이프라인은 보지 않음 (디버그 창 단계별 탭의 시험 버튼은 따로)</summary>
        public const string RigCheck = "rig-check";
        public const string Rig = "rig";

        /// <summary>6일차: 꼬리 자동 처리 (image-to-image). 꼬리가 닿았을 때만, 이미지 세트당 최대 1회.
        /// 12/22부터 경로가 둘: tail-detach (input_task_id = 리깅용 이미지 작업), v3h-regen (job 사진 + 프롬프트 v3h, input_task_id 없음).
        /// 선택 단계라 All에는 넣지 않음.</summary>
        public const string TailFix = "tail-fix";
        /// <summary>12/22 저녁: 2번째 꼬리 처리 (job 사진 + MeshyDefaults.TailRegen2PromptVersion으로 재생성).
        /// 1번째 처리 뒤 tc-v1과 확인 판단이 둘 다 닿음일 때만, 이미지 세트당 최대 1회</summary>
        public const string TailFix2 = "tail-fix-2";
        /// <summary>진행 표시용 (Meshy 작업 아님): 비전 AI 꼬리 판단</summary>
        public const string TailCheck = "tail-check";

        public static readonly string[] All = { ImageToImage, MultiImageTo3D, Remesh, Rig };
        /// <summary>화면 표시 순서 (선택 단계 포함)</summary>
        public static readonly string[] Display = { ImageToImage, TailFix, TailFix2, MultiImageTo3D, Remesh, Rig };

        /// <summary>꼬리 처리 단계 (tail-fix, tail-fix-2)</summary>
        public static bool IsTailFix(string stage) => stage == TailFix || stage == TailFix2;
    }

    /// <summary>12/22: job.json tailFixRoute 값 (이미지 세트마다 고른 꼬리 처리 경로)</summary>
    public static class TailFixRoutes
    {
        /// <summary>tc-v1 안 닿음 또는 판단 실패 → 수정 없이 진행</summary>
        public const string None = "none";
        /// <summary>이전 이미지 고치기 (tc-v1 닿음 + 확인 판단 안 닿음, 또는 예전 방식)</summary>
        public const string TailDetach = Meshy.MeshyDefaults.TailDetachVersion;
        /// <summary>job 사진 + MeshyDefaults.TailRegenPromptVersion으로 이미지 재생성 (tc-v1 닿음 + 확인 판단 닿음).
        /// 12/22 밤까지 v3h-regen, 그 뒤 v3i5-regen. 비교는 IsRegen으로 (예전 job의 v3h-regen도 재생성 경로)</summary>
        public const string Regen = Meshy.MeshyDefaults.TailRegenVersion;

        /// <summary>재생성 경로인지 (v3h-regen, v3i5-regen 등 "-regen"으로 끝나는 모든 값)</summary>
        public static bool IsRegen(string route) => route != null && route.EndsWith("-regen", StringComparison.Ordinal);
    }

    /// <summary>꼬리 판단 1회 기록. 지우지 않고 이미지 세트 번호를 붙여 계속 쌓음.</summary>
    [Preserve]
    public class TailCheckRecord
    {
        [JsonProperty("imageSet")] public int ImageSet;
        /// <summary>1: 원래 이미지, 2: 1번째 꼬리 처리본(tail-detach 또는 재생성본), 3: 2번째 재생성본</summary>
        [JsonProperty("round")] public int Round;
        /// <summary>12/22: null = 주 판단(tc-v1), "confirm" = 1차가 닿음일 때 같은 이미지로 한 번 더 본 확인 판단 (처음 tc-v3, 12/22 d51e 뒤 tc-v4. 버전은 checker에 남음).
        /// "straight" = 12/22 밤부터 재생성본의 곧은 꼬리 검사 (tc-v5).
        /// TailCheck(set, round)는 주 판단만, 확인 판단은 TailConfirm(set), 곧은 꼬리 검사는 TailStraight(set, round)</summary>
        [JsonProperty("purpose", NullValueHandling = NullValueHandling.Ignore)] public string Purpose;
        /// <summary>판단한 이미지의 작업 id (image-to-image 또는 tail-fix)</summary>
        [JsonProperty("imageTaskId")] public string ImageTaskId;
        [JsonProperty("checker")] public string Checker;
        /// <summary>null이면 판단 실패 (Error 참고)</summary>
        [JsonProperty("touching")] public bool? Touching;
        [JsonProperty("reason")] public string Reason;
        [JsonProperty("error")] public string Error;
        [JsonProperty("utc")] public string Utc;

        // ---- 12/22 밤: 곧은 꼬리 검사(purpose=straight, tc-v5)만. touching = !pass ----
        /// <summary>통과 (앞모습에 꼬리 안 보임 + 옆모습에서 안 닿음). null이면 판단 실패이거나 곧은 꼬리 검사가 아님</summary>
        [JsonProperty("pass", NullValueHandling = NullValueHandling.Ignore)] public bool? Pass;
        /// <summary>질문 1 답: 앞모습에 꼬리가 보임</summary>
        [JsonProperty("frontTailVisible", NullValueHandling = NullValueHandling.Ignore)] public bool? FrontTailVisible;
        /// <summary>질문 2 답: 옆모습에서 뿌리 밖 꼬리가 몸에 닿음</summary>
        [JsonProperty("tailTouchingBody", NullValueHandling = NullValueHandling.Ignore)] public bool? TailTouchingBody;
        /// <summary>질문 3 답 (12/22 밤 추가): 옆모습에서 꼬리 뿌리가 엉덩이 끝이 아니라 등 중간·허리에서 나옴. 질문 3 전 기록은 없음</summary>
        [JsonProperty("tailBaseMisplaced", NullValueHandling = NullValueHandling.Ignore)] public bool? TailBaseMisplaced;
        [JsonProperty("frontNote", NullValueHandling = NullValueHandling.Ignore)] public string FrontNote;
        /// <summary>관찰: 꼬리 뿌리가 몸의 어디에서 나오는지 (질문 3)</summary>
        [JsonProperty("baseNote", NullValueHandling = NullValueHandling.Ignore)] public string BaseNote;
        [JsonProperty("sideNote", NullValueHandling = NullValueHandling.Ignore)] public string SideNote;

        public const string PurposeConfirm = "confirm";
        /// <summary>12/22 밤: 재생성본의 곧은 꼬리 검사 (tc-v5). TailStraight(set, round)로 읽음</summary>
        public const string PurposeStraight = "straight";

        [JsonIgnore] public bool IsStraight => Purpose == PurposeStraight;

        public override string ToString() =>
            $"세트 {ImageSet} {Round}차{(Purpose == PurposeConfirm ? " 확인" : IsStraight ? " 곧은꼬리" : "")} [{Checker}] " +
            (Touching == null ? $"판단 실패: {Error}"
                : IsStraight ? $"{(Pass == true ? "통과" : "실패")} (앞 꼬리 {Yn(FrontTailVisible, "보임", "안 보임")}, 옆 {Yn(TailTouchingBody, "닿음", "안 닿음")}, 뿌리 {Yn(TailBaseMisplaced, "등 중간", "엉덩이 끝")}): {Reason}"
                : $"{(Touching.Value ? "닿음" : "안 닿음")}: {Reason}");

        static string Yn(bool? v, string yes, string no) => v == null ? "?" : v.Value ? yes : no;
    }

    /// <summary>12/23: 재생성본 옆모습에서 꼬리 뿌리 위치를 코드로 잰 기록 1회 (TailBaseSilhouette, AI 호출 아님). tailChecks처럼 지우지 않고 쌓음</summary>
    [Preserve]
    public class TailBaseRecord
    {
        [JsonProperty("imageSet")] public int ImageSet;
        /// <summary>2: 1번째 재생성본, 3: 2번째 재생성본 (TailCheckRecord.Round와 같음)</summary>
        [JsonProperty("round")] public int Round;
        [JsonProperty("imageTaskId")] public string ImageTaskId;
        [JsonProperty("meter")] public string Meter;
        [JsonProperty("sideImage")] public string SideImage;
        /// <summary>측정값: 엉덩이 끝부터 꼬리 윗선이 솟아 있는 구간 ÷ 몸 길이 (%). null이면 못 잼 (Error 참고)</summary>
        [JsonProperty("percent")] public float? Percent;
        /// <summary>잴 때의 기준값 (%). 이 값 이상이면 실패 (TailBaseSilhouette.FailPercent)</summary>
        [JsonProperty("failPercent")] public float FailPercent;
        [JsonProperty("pass")] public bool? Pass;
        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)] public string Error;
        [JsonProperty("utc")] public string Utc;

        public override string ToString() =>
            $"세트 {ImageSet} {Round}차 뿌리 위치 [{Meter}] " +
            (Percent is { } p ? $"{(Pass == true ? "통과" : "실패")} {p:0.0}% (기준 {FailPercent:0}% 이상 실패, {SideImage})" : $"못 잼: {Error}");
    }

    /// <summary>12/23: 옆모습에서 꼬리-몸 틈을 코드로 잰 기록 1회 (TailGapSilhouette, AI 호출 아님). tailChecks처럼 지우지 않고 쌓음.
    /// 재생성본·tail-detach본은 판정에 쓰고(닿음이면 실패), 처음 이미지는 기록만 (recordOnly)</summary>
    [Preserve]
    public class TailGapRecord
    {
        [JsonProperty("imageSet")] public int ImageSet;
        /// <summary>1: 원래 이미지, 2: 1번째 꼬리 처리본, 3: 2번째 재생성본 (TailCheckRecord.Round와 같음)</summary>
        [JsonProperty("round")] public int Round;
        /// <summary>true면 기록만 하고 흐름에는 쓰지 않음</summary>
        [JsonProperty("recordOnly")] public bool RecordOnly;
        [JsonProperty("imageTaskId")] public string ImageTaskId;
        [JsonProperty("meter")] public string Meter;
        [JsonProperty("sideImage")] public string SideImage;
        /// <summary>코드 판정: 닿음. null이면 못 잼 (Error 참고)</summary>
        [JsonProperty("touching")] public bool? Touching;

        // 측정값 (뜻은 TailGapSilhouette.Result)
        [JsonProperty("narrowPercent")] public float? NarrowPercent;
        [JsonProperty("minGapPx")] public int? MinGapPx;
        [JsonProperty("gapLimitPx")] public float? GapLimitPx;
        [JsonProperty("rootPercent")] public float? RootPercent;
        [JsonProperty("rootSharePercent")] public float? RootSharePercent;
        /// <summary>null이면 처진 꼬리 없음 (또는 못 잼)</summary>
        [JsonProperty("hangPercent")] public float? HangPercent;

        // 잴 때의 기준값 (%)
        [JsonProperty("gapLimitPercent")] public float GapLimitPercent;
        [JsonProperty("narrowLimitPercent")] public float NarrowLimitPercent;
        [JsonProperty("hangLimitPercent")] public float HangLimitPercent;
        [JsonProperty("rootLimitPercent")] public float RootLimitPercent;
        [JsonProperty("rootShareLimitPercent")] public float RootShareLimitPercent;

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)] public string Error;
        [JsonProperty("utc")] public string Utc;

        /// <summary>측정값과 지금 기준값을 채움</summary>
        public void Set(TailGapResult r)
        {
            SideImage = r.SideImage;
            Touching = r.Touching;
            Error = r.Error;
            if (r.Value is { } v)
            {
                NarrowPercent = v.Narrow;
                MinGapPx = v.MinGapPx;
                GapLimitPx = v.GapLimitPx;
                RootPercent = v.Root;
                RootSharePercent = v.RootShare;
                HangPercent = v.Hang;
            }
            GapLimitPercent = TailGapSilhouette.GapLimit;
            NarrowLimitPercent = TailGapSilhouette.NarrowLimit;
            HangLimitPercent = TailGapSilhouette.HangLimit;
            RootLimitPercent = TailGapSilhouette.RootLimit;
            RootShareLimitPercent = TailGapSilhouette.RootShareLimit;
        }

        /// <summary>측정값 한 줄 (못 쟀으면 이유)</summary>
        [JsonIgnore] public string Values => Touching == null ? Error
            : TailGapSilhouette.Describe(NarrowPercent ?? 0, RootPercent ?? 0, RootSharePercent ?? 0, HangPercent, MinGapPx, GapLimitPx ?? 0);

        public override string ToString() =>
            $"세트 {ImageSet} {Round}차 틈{(RecordOnly ? " (기록만)" : "")} [{Meter}] " +
            (Touching is { } t ? $"{(t ? "닿음" : "안 닿음")}: {Values} ({SideImage})" : $"못 잼: {Error}");
    }

    /// <summary>12/23: 리깅 실패 이유 (작업 FAILED의 task_error 또는 POST 422 응답). 리깅을 다시 요청하면 비움</summary>
    [Preserve]
    public class RigFailureRecord
    {
        /// <summary>실패한 리깅 작업. 422면 작업이 만들어지지 않아 null</summary>
        [JsonProperty("taskId")] public string TaskId;
        [JsonProperty("type")] public string Type;
        [JsonProperty("code")] public string Code;
        [JsonProperty("message")] public string Message;
        [JsonProperty("utc")] public string Utc;

        public override string ToString() => $"{Type}{(Code != null && Code != Type ? "/" + Code : "")}: {Message}";
    }

    public static class StageStatus
    {
        public const string Creating = "CREATING";        // POST 보내기 직전에 저장
        public const string NoResponse = "NO_RESPONSE";   // POST 응답을 못 받음 → 목록 확인 필요
        public const string Created = "CREATED";          // id 받음
    }

    [Preserve]
    public class StageRecord
    {
        [JsonProperty("taskId")] public string TaskId;
        [JsonProperty("status")] public string Status;           // CREATING / NO_RESPONSE / CREATED / PENDING / IN_PROGRESS / SUCCEEDED / FAILED / CANCELED
        [JsonProperty("progress")] public int Progress;
        [JsonProperty("mode")] public string Mode;               // 마지막 실행에서의 판정: reuse / poll / new (표시용)
        [JsonProperty("postSentUtcMs")] public long? PostSentUtcMs;
        [JsonProperty("retryCount")] public int RetryCount;
        [JsonProperty("retryOf")] public string RetryOf;
        [JsonProperty("consumedCredits")] public int? ConsumedCredits;
        [JsonProperty("expiresAt")] public long? ExpiresAt;
        [JsonProperty("error")] public string Error;

        [JsonIgnore] public bool IsEmpty => TaskId == null && Status == null;
    }

    [Preserve]
    public class JobError
    {
        [JsonProperty("kind")] public string Kind;
        [JsonProperty("message")] public string Message;
        [JsonProperty("hint")] public string Hint;

        public override string ToString() => $"[{Kind}] {Message}{(string.IsNullOrEmpty(Hint) ? "" : "\n→ " + Hint)}";
    }

    [Preserve]
    public class DogCreationJob
    {
        public const int CurrentVersion = 1;
        public const string FileName = "job.json";
        public const string ModelFileName = "model.glb";     // = walking.glb
        public const string RemeshFileName = "remesh.glb";   // 리깅 실패·불가 시 보관 (Blender 예비 경로)

        [JsonProperty("version")] public int Version = CurrentVersion;
        [JsonProperty("dogId")] public string DogId;
        [JsonProperty("createdUtc")] public string CreatedUtc;
        [JsonProperty("updatedUtc")] public string UpdatedUtc;
        [JsonProperty("photoCount")] public int PhotoCount;
        [JsonProperty("heightMeters")] public float HeightMeters = Meshy.MeshyDefaults.DefaultRigHeightMeters;
        [JsonProperty("imageModel")] public string ImageModel = Meshy.MeshyDefaults.ImageModel;
        /// <summary>리깅용 이미지 프롬프트 버전 (MeshyDefaults.R2Prompts). 새 job은 시작할 때 고른 값을 넣음.
        /// 이 필드가 없는 예전 job은 v2로 만들어졌으므로 초기값은 기본값(v3f)이 아니라 v2.
        /// 정리한 버전(v3a~v3e)이 들어 있어도 읽기·진행은 되고, 이미지를 새로 만들 때만 멈춤 (MeshyDefaults.CanGenerate)</summary>
        [JsonProperty("promptVersion")] public string PromptVersion = Meshy.MeshyDefaults.LegacyPromptVersion;

        [JsonProperty("state"), JsonConverter(typeof(StringEnumConverter))] public JobState State = JobState.Preparing;
        /// <summary>유저가 리깅용 이미지를 보고 "진행"을 누름. 이미지를 새로 만들면 false로 돌아감.</summary>
        [JsonProperty("confirmed")] public bool Confirmed;

        [JsonProperty("stages")] public Dictionary<string, StageRecord> Stages = new();
        /// <summary>이 job에서 만든(채택한) 모든 작업 id. 목록 확인에서 이미 아는 작업을 제외하는 데 씀.</summary>
        [JsonProperty("history")] public List<string> History = new();

        [JsonProperty("previewImages")] public List<string> PreviewImages = new(); // job 폴더 기준 상대 경로
        /// <summary>받은 파일(상대 경로) → 그 파일을 받은 작업 id. 같은 작업이면 다시 받지 않음.</summary>
        [JsonProperty("downloads")] public Dictionary<string, string> Downloads = new();
        /// <summary>12/23: 리깅이 실패한 이유. 없으면 실패한 적 없거나 다시 요청함</summary>
        [JsonProperty("rigFailure", NullValueHandling = NullValueHandling.Ignore)] public RigFailureRecord RigFailure;
        /// <summary>예전 job(12/23 전)의 리깅 확인 결과. 지금은 쓰지 않음 (rigReasons도)</summary>
        [JsonProperty("riggable")] public bool? Riggable;
        [JsonProperty("rigReasons")] public List<string> RigReasons;
        [JsonProperty("modelPath")] public string ModelPath;     // job 폴더 기준 상대 경로
        [JsonProperty("remeshPath")] public string RemeshPath;
        [JsonProperty("lastError")] public JobError LastError;

        // ---------- 6일차: 꼬리 판단·자동 수정, 어깨 높이 ----------
        /// <summary>리깅용 이미지 세트 번호. image-to-image를 새로 요청할 때마다 1씩 (다시 만들기, 만료, 자동 재시도)</summary>
        [JsonProperty("imageSet")] public int ImageSet;
        /// <summary>지금 이미지 세트에서 보낸 자동 수정 POST 수. POST 직전에 올려 저장. MeshyDefaults.MaxAutoTailFix를 넘지 않음.
        /// 새 이미지 세트가 되면 0</summary>
        [JsonProperty("tailFixAttempts")] public int TailFixAttempts;
        /// <summary>자동 수정본으로 진행 (미리보기·3D 입력이 tail-fix 작업)</summary>
        [JsonProperty("tailFixUsed")] public bool TailFixUsed;
        /// <summary>지금 이미지 세트의 자동 수정에 쓴 수정 프롬프트 버전 (12/22 추가, tail-detach).
        /// 값이 없는데 수정 작업이 있는 예전 job은 tail-fur-fix로 만든 것. 이어하기는 이미 있는 작업 id를 그대로 씀</summary>
        [JsonProperty("tailFixPrompt", NullValueHandling = NullValueHandling.Ignore)] public string TailFixPrompt;
        /// <summary>12/22: 지금 이미지 세트에서 고른 꼬리 처리 경로 (TailFixRoutes: none / tail-detach / v3h-regen, 예전 job은 tail-fur-fix).
        /// 판단으로 정한 경로이고, 실제로 그 결과로 진행했는지는 tailFixUsed (실패·사진 없음이면 원래 이미지로). 새 이미지 세트가 되면 비움</summary>
        [JsonProperty("tailFixRoute", NullValueHandling = NullValueHandling.Ignore)] public string TailFixRoute;
        /// <summary>12/22 저녁: 지금 이미지 세트에서 보낸 2번째 꼬리 재생성(tail-fix-2) POST 수. 최대 MeshyDefaults.MaxAutoTailFix. 새 세트면 0</summary>
        [JsonProperty("tailFix2Attempts")] public int TailFix2Attempts;
        /// <summary>2번째 재생성본으로 진행 (미리보기·3D 입력이 tail-fix-2 작업)</summary>
        [JsonProperty("tailFix2Used")] public bool TailFix2Used;
        /// <summary>2번째 재생성에 쓴 이름 (예: v3h2-regen)</summary>
        [JsonProperty("tailFix2Prompt", NullValueHandling = NullValueHandling.Ignore)] public string TailFix2Prompt;
        /// <summary>꼬리가 몸에 붙은 채라 3D로 넘어가지 않음: 2번째 재생성 뒤에도(또는 2번째를 못 만들어서) tc-v1·확인 판단이 둘 다 닿음.
        /// 확인 화면에서 '괜찮아요'를 막고 다시 만들기·사진 바꾸기만. 새 이미지 세트가 되면 false</summary>
        [JsonProperty("tailBlocked")] public bool TailBlocked;
        /// <summary>막힌 이유 (화면·로그용)</summary>
        [JsonProperty("tailBlockedReason", NullValueHandling = NullValueHandling.Ignore)] public string TailBlockedReason;
        /// <summary>12/22 밤: 꼬리가 붙어서가 아니라 재생성본 꼬리 확인(tc-v5, 12/23부터 뿌리 위치·틈 측정도. tail-detach본은 틈 측정)을 다시 해도 못 해서 막음. 안내 문구가 다름
        /// (DogCreationPipeline.BlockedMessageOf). 새 이미지 세트가 되면 false</summary>
        [JsonProperty("tailBlockedUnchecked", DefaultValueHandling = DefaultValueHandling.Ignore)] public bool TailBlockedUnchecked;

        /// <summary>이 세트에서 보낸 꼬리 처리(Meshy) 횟수 합계</summary>
        [JsonIgnore] public int TailFixTotalAttempts => TailFixAttempts + TailFix2Attempts;
        [JsonProperty("tailChecks")] public List<TailCheckRecord> TailChecks = new();
        /// <summary>12/23: 재생성본의 꼬리 뿌리 위치 측정 기록 (측정값 %·기준값 %)</summary>
        [JsonProperty("tailBaseChecks")] public List<TailBaseRecord> TailBaseChecks = new();
        /// <summary>12/23: 꼬리-몸 틈 측정 기록 (재생성본·tail-detach본은 판정, 처음 이미지는 기록만)</summary>
        [JsonProperty("tailGapChecks")] public List<TailGapRecord> TailGapChecks = new();
        /// <summary>보호자가 입력한 어깨 높이(cm). height_meters로 바꾸는 계수 k는 아직 정하지 않아 저장만 함</summary>
        [JsonProperty("shoulderHeightCm")] public float? ShoulderHeightCm;

        /// <summary>27일차: 보호자가 맞춘 부위 조절값 (꼬리 들기·말림·길이). 없으면 조절 없음. DogBodyAdjustStore가 읽고 씀</summary>
        [JsonProperty("bodyAdjust", NullValueHandling = NullValueHandling.Ignore)] public DogBodyAdjust BodyAdjust;

        // ---------- 7주차: 앱 재시작 이어하기 ----------
        /// <summary>만든 모드 (JobModes.Fake / JobModes.Real). 없으면(12/21 이전 job) 실제 모드로 봄</summary>
        [JsonProperty("mode")] public string Mode;
        /// <summary>앱을 켰을 때 이어하기 제안에서 보호자가 '새로 만들기'를 고름. 폴더는 지우지 않고 다시 제안하지 않음</summary>
        [JsonProperty("dismissed")] public bool Dismissed;

        /// <summary>mode 값이 없으면 실제 모드</summary>
        [JsonIgnore] public string EffectiveMode => string.IsNullOrEmpty(Mode) ? JobModes.Real : Mode;

        /// <summary>앱을 켰을 때 이어하기를 제안할 수 있는 job.
        /// Done·NotRiggable(끝남), dismissed, Preparing(사진 준비 중에 꺼짐: 유료 요청 전이라 잃은 것이 없고 input 사진이 덜 써졌을 수 있음),
        /// input 사진이 없는 job은 제외</summary>
        [JsonIgnore] public bool IsResumable =>
            !Dismissed
            && State is JobState.Running or JobState.AwaitingConfirm or JobState.Paused or JobState.Failed
            && InputPhotos().Length > 0;

        /// <summary>확인 화면 이미지의 Meshy 작업(리깅용 이미지, 수정본으로 진행하면 수정 작업도) 중 저장된 expires_at이 지난 것이 있음.
        /// 네트워크 없이 job.json만 봄. 값이 없으면 만료 아님으로 봄 (파이프라인이 GET으로 다시 확인)</summary>
        public bool PreviewExpired(DateTimeOffset now)
        {
            var stages = new List<string> { StageNames.ImageToImage };
            if (TailFixUsed) stages.Add(StageNames.TailFix);
            if (TailFix2Used) stages.Add(StageNames.TailFix2);
            return stages.Any(s => Meshy.MeshyTask.ToTime(Stage(s).ExpiresAt) is { } t && t <= now);
        }

        /// <summary>주 판단(tc-v1) 기록. 확인 판단은 빼고 봄</summary>
        public TailCheckRecord TailCheck(int imageSet, int round) =>
            TailChecks.LastOrDefault(c => c.ImageSet == imageSet && c.Round == round && c.Purpose == null);

        /// <summary>같은 이미지로 본 확인 판단 기록 (round 1: 원래 이미지, 2: 1번째 처리본, 3: 2번째 재생성본)</summary>
        public TailCheckRecord TailConfirm(int imageSet, int round = 1) =>
            TailChecks.LastOrDefault(c => c.ImageSet == imageSet && c.Round == round && c.Purpose == TailCheckRecord.PurposeConfirm);

        /// <summary>12/22 밤: 재생성본의 곧은 꼬리 검사(tc-v5) 기록 (round 2: 1번째 재생성본, 3: 2번째 재생성본)</summary>
        public TailCheckRecord TailStraight(int imageSet, int round) =>
            TailChecks.LastOrDefault(c => c.ImageSet == imageSet && c.Round == round && c.Purpose == TailCheckRecord.PurposeStraight);

        /// <summary>그 이미지에 곧은 꼬리 검사를 한 횟수 (오류면 한 번 다시 하므로 최대 2)</summary>
        public int TailStraightCount(int imageSet, int round) =>
            TailChecks.Count(c => c.ImageSet == imageSet && c.Round == round && c.Purpose == TailCheckRecord.PurposeStraight);

        /// <summary>12/23: 재생성본의 꼬리 뿌리 위치 측정 기록 (round 2: 1번째 재생성본, 3: 2번째 재생성본)</summary>
        public TailBaseRecord TailBase(int imageSet, int round) =>
            TailBaseChecks.LastOrDefault(c => c.ImageSet == imageSet && c.Round == round);

        /// <summary>그 이미지를 잰 횟수 (못 재면 한 번 다시 하므로 최대 2)</summary>
        public int TailBaseCount(int imageSet, int round) =>
            TailBaseChecks.Count(c => c.ImageSet == imageSet && c.Round == round);

        /// <summary>12/23: 꼬리-몸 틈 측정 기록 (round 1: 원래 이미지, 2: 1번째 꼬리 처리본, 3: 2번째 재생성본)</summary>
        public TailGapRecord TailGap(int imageSet, int round) =>
            TailGapChecks.LastOrDefault(c => c.ImageSet == imageSet && c.Round == round);

        /// <summary>그 이미지의 틈을 잰 횟수 (재생성본·tail-detach본은 못 재면 한 번 다시 하므로 최대 2, 기록만이면 1)</summary>
        public int TailGapCount(int imageSet, int round) =>
            TailGapChecks.Count(c => c.ImageSet == imageSet && c.Round == round);

        /// <summary>이미지 세트 하나에 쌓일 수 있는 꼬리 기록 최대 줄 수: AI 판단 6 + 뿌리 위치 4 + 틈 5</summary>
        public const int MaxTailLogPerSet = 15;

        /// <summary>12/23: 화면(디버그 창, 생성 화면 개발용 칸)에 보일 꼬리 기록. AI 판단과 코드 검사(뿌리 위치, 틈)를 섞어 최근 것부터.
        /// note는 곧은 꼬리 검사(tc-v5)의 관찰 칸 (없으면 null)</summary>
        public IEnumerable<(string text, string note)> TailLog() =>
            TailChecks.Select(c => (utc: c.Utc, text: c.ToString(), note: c.IsStraight && (c.FrontNote != null || c.SideNote != null || c.BaseNote != null)
                    ? $"앞: {c.FrontNote ?? "-"} / 뿌리: {c.BaseNote ?? "-"} / 옆: {c.SideNote ?? "-"}" : null))
                .Concat(TailBaseChecks.Select(c => (utc: c.Utc, text: "(코드) " + c, note: (string)null)))
                .Concat(TailGapChecks.Select(c => (utc: c.Utc, text: "(코드) " + c, note: (string)null)))
                .OrderByDescending(x => x.utc, StringComparer.Ordinal)
                .Select(x => (x.text, x.note));

        /// <summary>3D 생성 입력이 되는 이미지 단계</summary>
        [JsonIgnore] public string BuildImageStage =>
            TailFix2Used ? StageNames.TailFix2 : TailFixUsed ? StageNames.TailFix : StageNames.ImageToImage;

        /// <summary>job 폴더 (저장하지 않음, 읽을 때 채움)</summary>
        [JsonIgnore] public string Dir { get; private set; }
        [JsonIgnore] public string JobFile => Path.Combine(Dir, FileName);
        [JsonIgnore] public string InputDir => Path.Combine(Dir, "input");
        [JsonIgnore] public string PreviewDir => Path.Combine(Dir, "preview");
        [JsonIgnore] public string ModelFile => Path.Combine(Dir, ModelFileName);
        [JsonIgnore] public string RemeshFile => Path.Combine(Dir, RemeshFileName);

        public static string DogsDir(string baseDir) => Path.Combine(baseDir, "dogs");

        public StageRecord Stage(string name)
        {
            if (!Stages.TryGetValue(name, out var r) || r == null) Stages[name] = r = new StageRecord();
            return r;
        }

        /// <summary>전처리한 사진 (input/photo_n.jpg), 이름순</summary>
        public string[] InputPhotos() =>
            Directory.Exists(InputDir)
                ? Directory.GetFiles(InputDir, "photo_*.jpg").OrderBy(p => p, StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();

        public string[] PreviewFiles() => PreviewImages.Select(p => Path.Combine(Dir, p)).ToArray();

        // ---------- 만들기·읽기·저장 ----------

        public static DogCreationJob Create(string baseDir)
        {
            var now = DateTime.UtcNow;
            var id = $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N").Substring(0, 4)}";
            var job = new DogCreationJob { DogId = id, CreatedUtc = now.ToString("o") };
            job.Dir = Path.Combine(DogsDir(baseDir), id);
            foreach (var s in StageNames.All) job.Stage(s);
            Directory.CreateDirectory(job.Dir);
            return job;
        }

        /// <param name="dirOrFile">job 폴더 또는 job.json 경로</param>
        public static DogCreationJob Load(string dirOrFile)
        {
            var file = Directory.Exists(dirOrFile) ? Path.Combine(dirOrFile, FileName) : dirOrFile;
            var json = File.ReadAllText(file).TrimStart('﻿');
            var job = JsonConvert.DeserializeObject<DogCreationJob>(json) ?? throw new InvalidDataException($"{file} 비어 있음");
            job.Dir = Path.GetDirectoryName(Path.GetFullPath(file));
            job.Stages ??= new();
            job.History ??= new();
            job.PreviewImages ??= new();
            job.Downloads ??= new();
            job.TailChecks ??= new();
            job.TailBaseChecks ??= new();
            job.TailGapChecks ??= new();
            foreach (var s in StageNames.All) job.Stage(s);
            return job;
        }

        /// <summary>이어하기 목록. 최근 것부터. 읽지 못한 job은 경고만 남기고 건너뜀.</summary>
        public static List<DogCreationJob> ListAll(string baseDir)
        {
            var list = new List<DogCreationJob>();
            var dogs = DogsDir(baseDir);
            if (!Directory.Exists(dogs)) return list;
            foreach (var dir in Directory.GetDirectories(dogs))
            {
                if (!File.Exists(Path.Combine(dir, FileName))) continue;
                try { list.Add(Load(dir)); }
                catch (Exception e) { Debug.LogWarning($"[Pipeline] {dir} job.json 읽기 실패: {e.Message}"); }
            }
            return list.OrderByDescending(j => j.DogId, StringComparer.Ordinal).ToList();
        }

        /// <summary>앱을 켰을 때 이어하기를 제안할 job: 이 모드(mode 없으면 실제)로 만든 것 중 IsResumable인 가장 최근 것. 없으면 null.
        /// 다른 모드 job은 제안하지 않음 (가짜 job을 실제 모드로 이어 가면 진짜 POST가 나가고, 반대면 가짜 task id가 섞임)</summary>
        public static DogCreationJob FindLatestResumable(string baseDir, string mode) =>
            ListAll(baseDir).FirstOrDefault(j => j.EffectiveMode == mode && j.IsResumable);

        /// <summary>임시 파일에 쓴 뒤 교체 (중간에 꺼져도 job.json이 깨지지 않음)</summary>
        public void Save()
        {
            UpdatedUtc = DateTime.UtcNow.ToString("o");
            AtomicFile.WriteAllText(JobFile, JsonConvert.SerializeObject(this, Formatting.Indented));
        }

        /// <summary>폐기: job 폴더를 지움. Meshy 서버 작업은 취소되지 않음 (이미 과금된 것은 환불 안 됨).</summary>
        public void Delete()
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        }

        public override string ToString() => $"{DogId} {State}";
    }
}
