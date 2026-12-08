// Tools/meshy-test/run.js에서 확인된 값을 한곳에 모음. run.js와 값을 맞춰 둘 것.
using System.Collections.Generic;

namespace MyLittleAngel.Creation.Meshy
{
    public static class MeshyDefaults
    {
        public const string ApiBase = "https://api.meshy.ai/openapi/v2";

        // R2 프롬프트 (v2: 꼬리를 등에서 띄움)
        public const string R2Prompt =
            "Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.\n" +
            "Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.\n" +
            "Legs straight and clearly separated, tail visible, head facing forward, mouth closed.\n" +
            "Plain white background, even lighting, no collar or accessories.\n" +
            "Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.";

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
