// Tools/meshy-test/run.js에서 확인된 값을 한곳에 모음. run.js와 값을 맞춰 둘 것.
using System.Collections.Generic;

namespace MyLittleAngel.Creation.Meshy
{
    public static class MeshyDefaults
    {
        public const string ApiBase = "https://api.meshy.ai/openapi/v2";

        // R2 프롬프트: 앞 4줄은 공통, 마지막 꼬리 문장만 버전마다 다름
        const string R2PromptBase =
            "Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.\n" +
            "Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.\n" +
            "Legs straight and clearly separated, tail visible, head facing forward, mouth closed.\n" +
            "Plain white background, even lighting, no collar or accessories.\n";

        // v2: 꼬리를 등에서 띄움
        public const string R2PromptV2 = R2PromptBase +
            "Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.";
        // v3a: 꼬리 안 닿게 (꼬리 굵기만큼 간격)
        public const string R2PromptV3a = R2PromptBase +
            "Keep the tail's natural shape, but the tail and its tip must not touch the back or any part of the body. Leave a clear gap at least as wide as the tail itself between the tail and the body.";
        // v3b: 꼬리 뻗기
        public const string R2PromptV3b = R2PromptBase +
            "Show the tail extended straight out behind the body, slightly raised, not curled, held clearly away from the back and the hind legs, so its full length is visible.";

        /// <summary>기본 프롬프트 (v2)</summary>
        public const string R2Prompt = R2PromptV2;
        public const string DefaultPromptVersion = "v2";

        /// <summary>창에서 고르는 순서 그대로. job.json에는 Version 문자열로 저장.</summary>
        public static readonly (string Version, string Label, string Text)[] R2Prompts =
        {
            ("v2", "v2 (지금 프롬프트)", R2PromptV2),
            ("v3a", "v3a (꼬리 안 닿게)", R2PromptV3a),
            ("v3b", "v3b (꼬리 뻗기)", R2PromptV3b),
        };

        /// <summary>이전 이미지 고치기(input_task_id) 전용. 파이프라인에서는 고르지 않음.</summary>
        public const string TailFixPrompt =
            "Keep this exact dog identical in every view: same face, eyes, coat, colors, body shape and pose. " +
            "Change only the tail: lift it slightly so the tail and its tip do not touch the back, leaving a clear gap about as wide as the tail itself. " +
            "No collar or accessories.";

        public static readonly (string Version, string Label, string Text)[] EditPrompts =
        {
            ("tail-fix", "꼬리만 고치기 (이전 이미지 고치기용)", TailFixPrompt),
        };

        public static int PromptIndex(string version)
        {
            for (int i = 0; i < R2Prompts.Length; i++)
                if (R2Prompts[i].Version == version) return i;
            return -1;
        }

        /// <summary>모르는 버전이면 예외 (조용히 v2로 바꿔 크레딧을 쓰지 않도록)</summary>
        public static string PromptText(string version)
        {
            var i = PromptIndex(version ?? DefaultPromptVersion);
            if (i < 0) throw new System.ArgumentException($"모르는 프롬프트 버전: {version}");
            return R2Prompts[i].Text;
        }

        public const string ImageModel = "nano-banana-2";
        public const int MaxReferenceImages = 5;
        public const float DefaultRigHeightMeters = 0.5f;

        // 같은 요청으로 1회 다시 생성하는 실패 종류
        public static readonly string[] RetryableErrors = { "server_error", "timeout", "service_unavailable" };

        // 예상 크레딧 (v2 가격표). 실패한 작업은 환불됨.
        public static readonly Dictionary<string, int> ImageModelCost = new()
        {
            { "nano-banana", 3 }, { "nano-banana-2", 6 }, { "nano-banana-2-lite", 3 }, { "nano-banana-2-1", 4 }, { "nano-banana-pro", 9 },
        };
        public static int ImageToImageCost(string model) => ImageModelCost.TryGetValue(model ?? "", out var c) ? c : 12; // GPT Image 계열 12
        public const int MultiImageTo3DCost = 30;
        public const int RemeshCost = 5;
        public const int RigCheckCost = 1;
        public const int RigCost = 5;
        public static int R2TotalCost => ImageToImageCost(ImageModel) + MultiImageTo3DCost + RemeshCost + RigCheckCost + RigCost; // 47

        // 폴링·타임아웃·재시도
        public const int DefaultPollSec = 5;
        public const int GetTimeoutSec = 30;
        public const int PostTimeoutSec = 120;   // data URI 업로드가 수 MB라 길게
        public const int MaxAttempts = 6;
        public const int MaxBackoffSec = 30;
        public const int ConcurrencyWaitSec = 30; // 429 NoMorePendingTasks
    }
}
