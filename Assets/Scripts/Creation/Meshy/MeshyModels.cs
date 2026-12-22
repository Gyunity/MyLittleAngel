// Meshy API v2 DTO. 필드 이름과 위치는 Tools/meshy-test/run.js와 log.json에서 실제로 확인한 것.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.Scripting;

namespace MyLittleAngel.Creation.Meshy
{
    public enum MeshyTaskStatus { Unknown, Pending, InProgress, Succeeded, Failed, Canceled }

    [Preserve]
    public class MeshyTask
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("type")] public string Type;               // image-to-image, multi-image-to-3d, remesh, rig-check, rig ...
        [JsonProperty("status")] public string StatusRaw;
        // 진행 중인 작업은 null일 수 있어 모두 nullable
        [JsonProperty("progress")] public int? Progress;
        [JsonProperty("created_at")] public long? CreatedAt;     // epoch ms
        [JsonProperty("started_at")] public long? StartedAt;
        [JsonProperty("finished_at")] public long? FinishedAt;
        [JsonProperty("expires_at")] public long? ExpiresAt;
        [JsonProperty("preceding_tasks")] public int? PrecedingTasks;
        [JsonProperty("consumed_credits")] public int? ConsumedCredits;
        [JsonProperty("task_error")] public MeshyTaskError TaskError;
        [JsonProperty("output")] public MeshyTaskOutput Output;

        /// <summary>받은 JSON 원문 (디버그용)</summary>
        [JsonIgnore] public string RawJson;

        [JsonIgnore]
        public MeshyTaskStatus Status => StatusRaw switch
        {
            "PENDING" => MeshyTaskStatus.Pending,
            "IN_PROGRESS" => MeshyTaskStatus.InProgress,
            "SUCCEEDED" => MeshyTaskStatus.Succeeded,
            "FAILED" => MeshyTaskStatus.Failed,
            "CANCELED" => MeshyTaskStatus.Canceled,
            _ => MeshyTaskStatus.Unknown,
        };

        [JsonIgnore]
        public bool IsTerminal => Status is MeshyTaskStatus.Succeeded or MeshyTaskStatus.Failed or MeshyTaskStatus.Canceled;

        /// <summary>FAILED이고 server_error/timeout/service_unavailable이면 같은 요청으로 1회 다시 생성 (run.js isRetryable)</summary>
        [JsonIgnore]
        public bool IsRetryableFailure =>
            Status == MeshyTaskStatus.Failed && TaskError != null &&
            (Array.IndexOf(MeshyDefaults.RetryableErrors, TaskError.Type) >= 0 ||
             Array.IndexOf(MeshyDefaults.RetryableErrors, TaskError.Code) >= 0);

        public static DateTimeOffset? ToTime(long? v)
        {
            if (v is not { } value || value <= 0) return null;
            // run.js isExpired와 같은 판정: 1e12보다 작으면 초 단위
            return value < 1_000_000_000_000L
                ? DateTimeOffset.FromUnixTimeSeconds(value)
                : DateTimeOffset.FromUnixTimeMilliseconds(value);
        }

        [JsonIgnore] public DateTimeOffset? ExpiresTime => ToTime(ExpiresAt);

        public bool IsExpired(DateTimeOffset now) => ExpiresTime is { } t && t <= now;
    }

    [Preserve]
    public class MeshyTaskError
    {
        [JsonProperty("type")] public string Type;
        [JsonProperty("code")] public string Code;
        [JsonProperty("message")] public string Message;
        [JsonProperty("doc_url")] public string DocUrl;

        public override string ToString() => $"{Type}{(Code != null ? "/" + Code : "")}: {Message}";
    }

    /// <summary>모든 작업 종류의 output을 한 클래스에 모음. 해당하지 않는 필드는 null.</summary>
    [Preserve]
    public class MeshyTaskOutput
    {
        // image-to-image
        [JsonProperty("image_urls")] public List<string> ImageUrls;
        // multi-image-to-3d, remesh
        [JsonProperty("model_urls")] public MeshyModelUrls ModelUrls;
        // rig-check
        [JsonProperty("riggable")] public bool? Riggable;
        [JsonProperty("animatable")] public bool? Animatable;
        [JsonProperty("animation_type")] public string AnimationType;
        [JsonProperty("reasons")] public List<MeshyRigReason> Reasons;
        // rigging
        [JsonProperty("rigged_character_glb_url")] public string RiggedCharacterGlbUrl;
        [JsonProperty("basic_animations")] public MeshyBasicAnimations BasicAnimations;
    }

    [Preserve]
    public class MeshyModelUrls
    {
        [JsonProperty("glb")] public string Glb;
    }

    [Preserve]
    public class MeshyRigReason
    {
        [JsonProperty("code")] public string Code;         // limbs_not_separated, not_standing, facing_away ...
        [JsonProperty("message")] public string Message;
    }

    [Preserve]
    public class MeshyBasicAnimations
    {
        [JsonProperty("walking_glb_url")] public string WalkingGlbUrl;
        [JsonProperty("running_glb_url")] public string RunningGlbUrl;
    }

    [Preserve]
    public class MeshyBalance
    {
        [JsonProperty("balance")] public int Balance;
    }

    /// <summary>GET /tasks 목록. 12/8 확인: {data:[...], has_more}. 혹시 몰라 배열도 받음.</summary>
    public class MeshyTaskList
    {
        public List<MeshyTask> Tasks = new();
        public string RawJson;

        public static MeshyTaskList Parse(string json)
        {
            var list = new MeshyTaskList { RawJson = json };
            var token = JToken.Parse(json);
            JArray arr = token as JArray ?? (token["data"] as JArray) ?? (token["result"] as JArray);
            if (arr != null)
                foreach (var t in arr)
                {
                    var task = t.ToObject<MeshyTask>();
                    task.RawJson = t.ToString(Formatting.None);
                    list.Tasks.Add(task);
                }
            return list;
        }
    }

    // ---------- 요청 ----------

    [Preserve]
    public class ImageToImageRequest
    {
        [JsonProperty("ai_model")] public string AiModel = MeshyDefaults.ImageModel;
        [JsonProperty("prompt")] public string Prompt = MeshyDefaults.R2Prompt;
        [JsonProperty("reference_image_urls")] public List<string> ReferenceImageUrls = new(); // data URI 1~5장
        /// <summary>사진 대신 이전 image-to-image(또는 text-to-image) 작업 결과를 입력으로 (이전 이미지 고치기).
        /// 쓸 때는 ReferenceImageUrls를 null로 (null은 보내지 않음). 둘 다 보내면 Meshy는 input_task_id를 씀.</summary>
        [JsonProperty("input_task_id")] public string InputTaskId;
        [JsonProperty("generate_multi_view")] public bool GenerateMultiView = true;
        /// <summary>파이프라인 꼬리 자동 처리(tail-fix 단계) 요청 표시. 보내지 않음 (가짜 클라이언트가 고치기·재생성을 알아보는 데 씀)</summary>
        [JsonIgnore] public bool IsTailFix;
    }

    [Preserve]
    public class MultiImageTo3DRequest
    {
        [JsonProperty("input_task_id")] public string InputTaskId;   // image-to-image 작업 (R2)
        [JsonProperty("image_urls")] public List<string> ImageUrls;   // input_task_id 대신 직접 보낼 때만
        [JsonProperty("ai_model")] public string AiModel = "latest";
        [JsonProperty("should_texture")] public bool ShouldTexture = true;
        [JsonProperty("texture_model")] public string TextureModel = "meshy-7";
        [JsonProperty("enable_pbr")] public bool EnablePbr = true;
        [JsonProperty("texture_resolution")] public string TextureResolution = "2k";
        [JsonProperty("target_formats")] public List<string> TargetFormats = new() { "glb" };
    }

    [Preserve]
    public class RemeshRequest
    {
        [JsonProperty("input_task_id")] public string InputTaskId;
        [JsonProperty("topology")] public string Topology = "quad";
        [JsonProperty("target_polycount")] public int TargetPolycount = 15000;
        [JsonProperty("target_formats")] public List<string> TargetFormats = new() { "glb" };
    }

    [Preserve]
    public class RigCheckRequest
    {
        [JsonProperty("input_task_id")] public string InputTaskId;   // remesh 작업
    }

    [Preserve]
    public class RigRequest
    {
        [JsonProperty("input_task_id")] public string InputTaskId;   // remesh 작업
        [JsonProperty("animation_type")] public string AnimationType = "quadruped";
        [JsonProperty("height_meters")] public float HeightMeters = MeshyDefaults.DefaultRigHeightMeters; // 머리 꼭대기까지 전체 높이
    }

    // ---------- 결과 ----------

    public class MeshyCreateResult
    {
        public string TaskId;
        public int? RetryAfterSec;
        public string RawJson;
    }

    public class MeshyGetResult
    {
        public MeshyTask Task;
        public int? RetryAfterSec;
    }
}
