// Tools/meshy-test/run.js에서 확인된 값을 한곳에 모음. run.js와 값을 맞춰 둘 것.
using System;
using System.Collections.Generic;

namespace MyLittleAngel.Creation.Meshy
{
    public static class MeshyDefaults
    {
        public const string ApiBase = "https://api.meshy.ai/openapi/v2";

        // R2 프롬프트: 앞 4줄은 공통. v3a~v3e, v3g와 수정 모드 tail-fix, leg-short는 정리함 (원문과 결과: Docs/prompt-history.md)
        const string R2PromptBase =
            "Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.\n" +
            "Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.\n" +
            "Legs straight and clearly separated, tail visible, head facing forward, mouth closed.\n" +
            "Plain white background, even lighting, no collar or accessories.\n";

        // v2: 꼬리를 등에서 띄움 (비교용, promptVersion 필드가 없는 예전 job도 v2)
        public const string R2PromptV2 = R2PromptBase +
            "Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.";
        // v3f (기본값, 12/12): 꼬리는 사진 그대로·몸에서 띄우기(견종 무관) + 옷 사진은 얼굴·털·비율에만 + 사진 비율·다리 길이 유지.
        // A 비숑, B 닥스훈트 둘 다 잘 나옴
        public const string R2PromptV3f = R2PromptBase +
            "Keep the tail exactly as in the photos: the same length, thickness, fur length and natural shape. " +
            "Do not add fur, a plume or a curl that is not in the photos. " +
            "If the tail has long fur, all of that fur counts as part of the tail. " +
            "Hold the whole tail, fur included, slightly away from the body so that no part of it touches the back, hips or legs; " +
            "the background is visible between the tail and the body.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        /// <summary>사진의 몸 비율·다리 길이 유지</summary>
        const string ProportionLine =
            "Keep the exact body proportions and leg length from the photos. Do not make the legs longer or the body slimmer than in the photos.";

        /// <summary>옷 입은 사진은 얼굴·털·비율에만 쓰고 옷은 빼기</summary>
        const string ClothesIgnoreLine =
            "Some photos show the dog wearing clothes or accessories. Use those photos only for the face, fur color, fur texture and body proportions. " +
            "Draw the dog completely bare, with no bandana, scarf, collar, clothing or harness.";

        /// <summary>기본 프롬프트 (v3f)</summary>
        public const string R2Prompt = R2PromptV3f;
        public const string DefaultPromptVersion = "v3f";
        /// <summary>job.json에 promptVersion 필드가 없던 시절의 job은 v2로 만들어졌음</summary>
        public const string LegacyPromptVersion = "v2";

        /// <summary>창에서 고르는 순서 그대로 (기본값이 맨 앞). job.json에는 Version 문자열로 저장.</summary>
        public static readonly (string Version, string Label, string Text)[] R2Prompts =
        {
            ("v3f", "v3f (기본값: 꼬리 사진 그대로·몸에서 띄우기, 옷 빼기, 비율 유지)", R2PromptV3f),
            ("v2", "v2 (비교용)", R2PromptV2),
        };

        /// <summary>코드에서 정리한 리깅용 프롬프트 버전. 예전 job.json에 남아 있을 수 있음 (원문: Docs/prompt-history.md)</summary>
        public static readonly string[] RetiredPromptVersions = { "v3a", "v3b", "v3c", "v3d", "v3e", "v3g" };

        /// <summary>이전 이미지 고치기(input_task_id) 전용. 파이프라인에서는 고르지 않음.
        /// v3d 결과에서 말린 꼬리의 늘어진 털이 엉덩이에 닿던 문제를 고침 (12/12 성공, v3e·v3f 꼬리 문장의 바탕)</summary>
        public const string TailFurFixPrompt =
            "Change only the tail. The tail includes all of its long fur and plume, not just the curl. " +
            "Lift the whole tail, fur included, so the curl opens upward and the fur tips point up and back, not down. " +
            "No hair of the tail touches the hips or the back; the background is clearly visible under the entire tail. " +
            "Keep the face, fur, body proportions and everything else exactly the same.";

        public const string TailFurFixVersion = "tail-fur-fix";

        public static readonly (string Version, string Label, string Text)[] EditPrompts =
        {
            (TailFurFixVersion, "꼬리 털까지 들기 (이전 이미지 고치기용)", TailFurFixPrompt),
        };

        /// <summary>6일차: 꼬리 판단에서 닿았을 때 tail-fur-fix 자동 수정 횟수 상한. 이미지 1세트(image-to-image 생성 1회)당.
        /// 파이프라인이 POST 직전에 job.tailFixAttempts와 비교함 (Docs/day6-plan.md 1장)</summary>
        public const int MaxAutoTailFix = 1;

        public static int PromptIndex(string version)
        {
            for (int i = 0; i < R2Prompts.Length; i++)
                if (R2Prompts[i].Version == version) return i;
            return -1;
        }

        /// <summary>이 버전의 원문이 코드에 있어 리깅용 이미지를 (다시) 만들 수 있는지</summary>
        public static bool CanGenerate(string version) => PromptIndex(version ?? LegacyPromptVersion) >= 0;

        /// <summary>정리했거나 모르는 버전으로 이미지를 만들 수 없을 때 보여줄 설명 (job을 여는 것과 3D부터 진행은 됨)</summary>
        public static string CannotGenerateMessage(string version) =>
            Array.IndexOf(RetiredPromptVersions, version) >= 0
                ? $"프롬프트 {version}은 정리되어 코드에 원문이 없음 (Docs/prompt-history.md). 이 job으로 리깅용 이미지를 새로 만들 수 없음. 새 job으로 시작할 것 (기본 {DefaultPromptVersion})"
                : $"모르는 프롬프트 버전 {version}. 이 job으로 리깅용 이미지를 새로 만들 수 없음. 새 job으로 시작할 것 (기본 {DefaultPromptVersion})";

        /// <summary>모르거나 정리한 버전이면 예외 (조용히 다른 프롬프트로 바꿔 크레딧을 쓰지 않도록). null은 예전 job = v2</summary>
        public static string PromptText(string version)
        {
            var i = PromptIndex(version ?? LegacyPromptVersion);
            if (i < 0) throw new InvalidOperationException(CannotGenerateMessage(version));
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
        /// <summary>꼬리 자동 수정까지 일어날 때 (47 + 6 = 53)</summary>
        public static int R2MaxCost => R2TotalCost + MaxAutoTailFix * ImageToImageCost(ImageModel);

        // 폴링·타임아웃·재시도
        public const int DefaultPollSec = 5;
        public const int GetTimeoutSec = 30;
        public const int PostTimeoutSec = 120;   // data URI 업로드가 수 MB라 길게
        public const int MaxAttempts = 6;
        public const int MaxBackoffSec = 30;
        public const int ConcurrencyWaitSec = 30; // 429 NoMorePendingTasks
    }
}
