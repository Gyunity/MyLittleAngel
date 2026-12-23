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

        // v3h (12/22, 시험 전): 꼬리 모양·털 양은 사진 그대로, 말린 꼬리는 등 위가 아니라 엉덩이 뒤·위로 들고, 곧은 꼬리는 곧게.
        //   옆 이미지에서 꼬리 전체(끝·털 포함)와 등·엉덩이 사이에 배경 띠. 기본값 아님 (Docs/prompt-history.md)
        public const string R2PromptV3h = R2PromptBase +
            "Keep the tail's natural shape from the photos: the same curl, length, thickness, fur length and amount of fur. " +
            "Do not add fur, a plume, spikes or an extra curl, and do not make the tail bigger or fluffier. " +
            "Carry the tail high and behind the hips, as an alert dog does: the curl sits above and behind the base of the tail, not on top of the back. " +
            "The tail tip and all hanging fur stay behind the base of the tail and never rest on the back or hips. " +
            "If the tail in the photos is straight or hangs down, keep it straight and hold it slightly away from the hips instead of curling it. " +
            "In the side view, a clear band of white background is visible between the whole tail, including its tip and fur, and the outline of the back and hips.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        // v3h2 (12/22, 시험 전): v3h 기반. 425d·v3h 1회차처럼 닿은 경우는 꼬리 끝과 늘어진 털이 엉덩이 쪽으로 내려온 것이었음.
        //   꼬리 끝·털 뭉치는 위나 뒤를 향하고 엉덩이·뒷다리 쪽으로 내려오지 않음 + 옆모습에서 넓은 배경 띠. 말림·털 길이·털 양·질감은 사진 그대로 (v3h 문장 유지)
        public const string R2PromptV3h2 = R2PromptBase +
            "Keep the tail's natural shape from the photos: the same curl, length, thickness, fur length, amount of fur and fur texture. " +
            "Do not add fur, a plume, spikes or an extra curl, and do not make the tail bigger or fluffier. " +
            "Carry the tail high and behind the hips, as an alert dog does: the curl sits above and behind the base of the tail, not on top of the back. " +
            "The tail tip and every tuft of tail fur point up or backward; they never droop or hang down toward the hips, rump or hind legs, " +
            "and never rest on the back or hips. " +
            "If the tail in the photos is straight or hangs down, keep it straight and hold it slightly away from the hips instead of curling it. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back, hips and hind legs.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        // v3i (12/22 밤, 시험 전): 방향 전환 "이미지는 꼬리를 곧게 → 앱에서 뼈로 말기". v3h·v3h2는 포메 꼬리 끝이 등·엉덩이로 돌아와 닿음(v3h2 3/3).
        //   모든 뷰에서 꼬리를 뿌리부터 뒤로 곧게(등 높이 또는 살짝 위), 같은 방향, 말지 않음. 털 질감·길이·양·색과 꼬리 길이는 사진 그대로.
        public const string R2PromptV3i = R2PromptBase +
            "In every view, the tail extends straight backward from its base, level with the back or angled slightly upward, " +
            "and points in the same direction in all views. Do not curl, bend or loop the tail, even if it is curled in the photos. " +
            "Keep the tail's fur texture, fur length, amount of fur and color exactly as in the photos: straightening the tail must not make the fur look longer, thinner, smoother or fluffier. " +
            "Keep the tail the same length as in the photos; do not make it longer when straightening it. Do not add fur, a plume or spikes. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back and hips.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        // v3i2 (12/22 밤, 시험 전): v3i + 앞모습. v3i는 425d에서 옆·뒤 분리·포메 털 유지였지만 앞모습 2장 모두 꼬리가 몸 옆으로 삐져나옴
        //   (3D에서 꼬리가 휘거나 갈라질 위험). 앞모습은 카메라 정면, 꼬리는 몸 뒤에 가려 보이지 않음(끝만 등 위로 보일 수 있음).
        public const string R2PromptV3i2 = R2PromptBase +
            "In every view, the tail extends straight backward from its base, level with the back or angled slightly upward, " +
            "and points in the same direction in all views. Do not curl, bend or loop the tail, even if it is curled in the photos. " +
            "Keep the tail's fur texture, fur length, amount of fur and color exactly as in the photos: straightening the tail must not make the fur look longer, thinner, smoother or fluffier. " +
            "Keep the tail the same length as in the photos; do not make it longer when straightening it. Do not add fur, a plume or spikes. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back and hips. " +
            "In the front view, the dog faces the camera squarely, with the body straight toward the camera, not turned to either side. " +
            "Because the tail points straight back, it is hidden behind the body in the front view; at most its tip shows above the back. " +
            "Do not draw the tail beside the body or sticking out to the left or right in the front view.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        // v3i3 (12/22 밤, 시험 전): v3i2 + 꼬리 털 양은 사진 기준. v3i2는 425d에서 이미지→3D→리깅→걷기까지 꼬리 분리 성공이었지만
        //   포메 꼬리 털이 매끈해짐. 풍성하면 같은 정도로 풍성·부드럽게, 짧거나 가늘면 그대로. 펴도 털이 줄거나 매끈·막대처럼 되지 않게.
        public const string R2PromptV3i3 = R2PromptBase +
            "In every view, the tail extends straight backward from its base, level with the back or angled slightly upward, " +
            "and points in the same direction in all views. Do not curl, bend or loop the tail, even if it is curled in the photos. " +
            "Keep the tail's fur texture, fur length, amount of fur and color exactly as in the photos: straightening the tail must not make the fur look longer, thinner, smoother or fluffier. " +
            "Keep the tail the same length as in the photos; do not make it longer when straightening it. Do not add fur, a plume or spikes. " +
            "Match the amount of tail fur to the photos: if the tail is bushy in the photos, draw it just as bushy, with the same full, soft fur; " +
            "if the tail fur is short or thin in the photos, keep it just as short and thin. " +
            "Straightening the tail must not reduce its fur or make it look sleek, smooth or stick-like. " +
            "Do not add extra fur, spikes or puffiness beyond what the photos show. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back and hips. " +
            "In the front view, the dog faces the camera squarely, with the body straight toward the camera, not turned to either side. " +
            "Because the tail points straight back, it is hidden behind the body in the front view; at most its tip shows above the back. " +
            "Do not draw the tail beside the body or sticking out to the left or right in the front view.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine;

        // v3i4 (12/22 밤, 시험 전): v3i3는 425d 1회에서 꼬리 털은 풍성해졌지만 v3h처럼 위로 말려 등 쪽을 향했고 앞모습도 꼬리가 몸 옆으로 나옴.
        //   "사진처럼 풍성하게"가 포메의 말린 자세까지 불러온 것으로 봄. 그래서 털 기준을 사진 속 꼬리가 아니라 이 강아지의 몸 털로 바꾸고,
        //   곧은 꼬리 문장을 맨 앞과 맨 뒤에 둠. 옆모습 배경 띠·앞모습·옷·비율 문장은 v3i2 그대로.
        public const string R2PromptV3i4 = R2PromptBase +
            "In every view, the tail extends straight backward from its base, level with the back, and points in the same direction in all views. " +
            "The tail does not curl upward, does not rise above the back and does not lie on the back. " +
            "Do not curl, bend or loop the tail, even if it is curled in the photos. Do not make the tail longer when straightening it. " +
            "The tail's fur has the same length, density and texture as this dog's body fur: if the body fur is long and full, the tail fur is long and full; " +
            "if the body fur is short, the tail fur is short. The tail must not look sleek, smooth or stick-like. Do not add spikes or puffiness. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back and hips. " +
            "In the front view, the dog faces the camera squarely, with the body straight toward the camera, not turned to either side. " +
            "Because the tail points straight back, it is hidden behind the body in the front view; at most its tip shows above the back. " +
            "Do not draw the tail beside the body or sticking out to the left or right in the front view.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine + "\n" +
            "Even when the tail fur is long and full, the tail still extends straight backward at the level of the back and does not curl upward.";

        // v3i5 (12/22 밤, 시험 전): v3i4는 425d 3/3 꼬리 성공(곧게 뒤로, 풍성, 앞모습 가림, 분리)이었지만 털 색이 흔들림
        //   (2회차 크림색이 거의 흰색, 1·3회차 등·옆구리에 진한 베이지 얼룩). v3i4에서 "as in the photos"를 빼면서 색 문장이 빠진 것이 원인으로 봄.
        //   v3i4 전부 + 몸·꼬리 털 색과 무늬는 사진과 같게. 사진에 묶는 것은 색과 무늬뿐이고 꼬리 자세·모양은 묶지 않음 (말린 자세가 돌아오지 않게).
        //   시험 전 수정: 빛 문장 추가 (425d 원본은 노을 옆빛으로 빛 쪽이 베이지, 그늘이 흰빛). 꼬리 색은 "사진 속 꼬리" 대신 "사진 속 이 강아지의 털 색·무늬"로.
        //   12/22 밤 수정 (사용자 결정): 포메 실제 job b907 재생성본에서 꼬리가 엉덩이 끝이 아니라 등 중간에서 솟아남 → 꼬리 문장 맨 앞에 뿌리 위치 문장.
        public const string R2PromptV3i5 = R2PromptBase +
            "The tail grows from the very end of the back, at the top of the hips (the base of the spine), not from the middle of the back. " +
            "In every view, the tail extends straight backward from its base, level with the back, and points in the same direction in all views. " +
            "The tail does not curl upward, does not rise above the back and does not lie on the back. " +
            "Do not curl, bend or loop the tail, even if it is curled in the photos. Do not make the tail longer when straightening it. " +
            "The tail's fur has the same length, density and texture as this dog's body fur: if the body fur is long and full, the tail fur is long and full; " +
            "if the body fur is short, the tail fur is short. The tail must not look sleek, smooth or stick-like. Do not add spikes or puffiness. " +
            "The fur color and markings of the body and the tail are exactly the same as in the photos. " +
            "Do not make the fur lighter or whiter, and do not make it darker. Do not add patches, spots or darker areas that are not in the photos. " +
            "Color differences caused by sunlight, sunset light, shadows or backlight in the photos are not the fur color. " +
            "Draw the dog's real fur color as it would look under even, bright white light: " +
            "do not draw the side that catches the light darker, and do not draw the shaded side whiter. " +
            "The tail's fur color and markings are the same as this dog's fur color and markings in the photos. " +
            "Only the color and markings follow the photos here; the tail's pose and shape follow the instructions above. " +
            "In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, " +
            "and the outline of the back and hips. " +
            "In the front view, the dog faces the camera squarely, with the body straight toward the camera, not turned to either side. " +
            "Because the tail points straight back, it is hidden behind the body in the front view; at most its tip shows above the back. " +
            "Do not draw the tail beside the body or sticking out to the left or right in the front view.\n" +
            ClothesIgnoreLine + "\n" +
            ProportionLine + "\n" +
            "Even when the tail fur is long and full, the tail still extends straight backward at the level of the back and does not curl upward.";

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
            ("v3h", "v3h (12/22 밤까지 꼬리 재생성용: 포메 3464 2/2 분리, 425d는 닿음, 송이·닥스 부작용)", R2PromptV3h),
            ("v3h2", "v3h2 (12/22 밤까지 2번째 재생성용, 포메 3/3 닿음)", R2PromptV3h2),
            ("v3i", "v3i (425d: 옆·뒤 분리·털 유지, 앞모습 꼬리가 몸 옆으로 삐져나옴)", R2PromptV3i),
            ("v3i2", "v3i2 (425d: 앞모습 해결, 3D·리깅·걷기까지 꼬리 분리, 꼬리 털이 매끈해짐)", R2PromptV3i2),
            ("v3i3", "v3i3 (425d 1회: 털은 풍성, 꼬리가 위로 말려 등 쪽, 앞모습 꼬리 옆으로 나옴)", R2PromptV3i3),
            ("v3i4", "v3i4 (425d 3/3 꼬리 성공, 털 색이 흔들림: 거의 흰색 또는 진한 베이지 얼룩)", R2PromptV3i4),
            ("v3i5", "v3i5 (꼬리 재생성용 12/22 밤~: 425d 3회 색 고름, 꼬리 2/3 — 2회차 처져 엉덩이에 붙음. 12/22 밤 꼬리 뿌리 위치 문장 추가, 추가 뒤 시험 전)", R2PromptV3i5),
            ("v2", "v2 (비교용)", R2PromptV2),
        };

        /// <summary>코드에서 정리한 리깅용 프롬프트 버전. 예전 job.json에 남아 있을 수 있음 (원문: Docs/prompt-history.md)</summary>
        public static readonly string[] RetiredPromptVersions = { "v3a", "v3b", "v3c", "v3d", "v3e", "v3g" };

        /// <summary>이전 이미지 고치기(input_task_id). 12/22부터 디버그 창 비교용 (자동 수정은 tail-detach).
        /// v3d 결과에서 말린 꼬리의 늘어진 털이 엉덩이에 닿던 문제를 고침 (12/12 성공, v3e·v3f 꼬리 문장의 바탕).
        /// 12/17 폰 E2E: 꼬리를 말고 부풀려 3D에서 가시(철퇴) 꼬리가 됨 (Docs/day6-plan.md)</summary>
        public const string TailFurFixPrompt =
            "Change only the tail. The tail includes all of its long fur and plume, not just the curl. " +
            "Lift the whole tail, fur included, so the curl opens upward and the fur tips point up and back, not down. " +
            "No hair of the tail touches the hips or the back; the background is clearly visible under the entire tail. " +
            "Keep the face, fur, body proportions and everything else exactly the same.";

        public const string TailFurFixVersion = "tail-fur-fix";

        /// <summary>12/22: 꼬리 모양·길이·털 양은 그대로, 몸에 닿은 부분만 떼기. 파이프라인 자동 수정이 씀.
        /// **검증 전** (Meshy로 아직 돌려 보지 않음. Docs/prompt-history.md)</summary>
        public const string TailDetachPrompt =
            "Change only where the tail touches the body. " +
            "Keep the tail's shape, curl, length, thickness, fur length and amount of fur exactly as they are. " +
            "Do not add fur, a plume, spikes, tufts or an extra curl, and do not make the tail bigger, fluffier or more curled. " +
            "Move the tail as one piece just far enough that no part of it, fur included, touches the back, hips or hind legs, " +
            "leaving a small visible gap between the tail and the body. " +
            "In any view where the tail already does not touch the body, leave the tail as it is. " +
            "Keep the face, head fur, body, proportions, pose and everything else exactly the same.";

        public const string TailDetachVersion = "tail-detach";

        /// <summary>파이프라인 꼬리 자동 수정(이전 이미지 고치기)에 쓰는 수정 프롬프트 (job.json tailFixPrompt에 기록)</summary>
        public const string AutoTailFixVersion = TailDetachVersion;
        public const string AutoTailFixPrompt = TailDetachPrompt;

        // ---------- 12/22: 꼬리 자동 처리 두 단계 (Docs/day6-plan.md "두 단계 꼬리 처리") ----------
        // tc-v1 닿음 → 같은 이미지로 확인 판단 → 둘 다 닿음이면 v3h로 이미지 재생성, 확인이 안 닿음이면 tail-detach.
        // tc-v1 헛경보(3회 평균 4.67/14)가 v3h 부작용(송이 질감·가시, 닥스 꼬리 들림)으로 번지지 않게 한 번 더 걸러 줌.
        // 확인 판단기 버전은 TailCheckers.ConfirmPromptVersion (처음 tc-v3, 12/22 포메 실기 d51e 뒤 tc-v4)

        /// <summary>두 단계 (12/22 기본값)</summary>
        public const string TailFixModeTwoStep = "two-step";
        /// <summary>예전 방식: tc-v1 닿음이면 확인 판단 없이 tail-detach만</summary>
        public const string TailFixModeDetachOnly = "detach-only";
        /// <summary>꼬리 자동 처리 방식. TailFixModeDetachOnly로 바꾸면 예전 방식 (확인 판단·v3h 재생성 없음)</summary>
        public const string AutoTailFixMode = TailFixModeTwoStep;

        /// <summary>1번째 꼬리 처리가 재생성일 때 쓰는 R2 프롬프트 버전 (R2Prompts에 원문이 있어야 함).
        /// 12/22 밤 v3h → v3i5 (곧은 꼬리, 앱에서 뼈로 말기). v3h·v3h2 원문은 R2Prompts에 남겨 둠.
        /// 재생성본 판단은 곧은 꼬리 검사 TailCheckers.StraightPromptVersion (tc-v5)</summary>
        public const string TailRegenPromptVersion = "v3i5";
        /// <summary>1번째 재생성 이름 (job.json tailFixRoute·tailFixPrompt). 사진 + TailRegenPromptVersion으로 이미지를 새로 만듦</summary>
        public const string TailRegenVersion = TailRegenPromptVersion + "-regen";

        // ---------- 12/22 저녁: 꼬리가 붙은 채로는 3D로 넘어가지 않음 (Docs/day6-plan.md "꼬리 2번째 재생성·확인 막기") ----------
        // 1번째 처리(tail-detach 또는 재생성) 뒤 재판단을 tc-v1 + 확인 판단 둘 다. 둘 다 닿음이면 TailRegen2PromptVersion으로 한 번 더 재생성.
        // 2번째 뒤에도 둘 다 닿음이면 확인 화면에서 '괜찮아요'를 막음 (다시 만들기·사진 바꾸기만). 하나라도 안 닿음이면 진행.
        // 12/22 밤: 재생성본(1번째 재생성, 2번째 재생성)의 재판단은 tc-v1 + 확인 대신 곧은 꼬리 검사 tc-v5 한 번. 통과가 아니면 다음 재생성 또는 막기.
        //   tail-detach본의 재판단은 그대로 tc-v1 + 확인 (12/23부터 코드 틈 측정도: 닿음이면 재생성).

        /// <summary>2번째 꼬리 재생성에 쓰는 R2 프롬프트 버전 (12/22 밤 v3h2 → v3i5: 1번째와 같은 프롬프트로 한 번 더)</summary>
        public const string TailRegen2PromptVersion = "v3i5";
        /// <summary>2번째 재생성 이름 (job.json tailFix2Prompt)</summary>
        public const string TailRegen2Version = TailRegen2PromptVersion + "-regen";
        /// <summary>이미지 세트당 꼬리 처리(Meshy image-to-image) 최대 횟수. 1번째(tail-detach 또는 재생성) + 2번째(재생성)</summary>
        public const int MaxTailFixRounds = 2;
        /// <summary>지금 방식의 이미지 세트당 꼬리 처리 최대 횟수 (두 단계 2, 예전 방식 1)</summary>
        public static int TailFixRounds => AutoTailFixMode == TailFixModeTwoStep ? MaxTailFixRounds : 1;

        /// <summary>비용 확인 화면의 꼬리 단계 이름</summary>
        public const string AutoTailFixSpendLabel = "꼬리가 닿으면 자동으로 고치거나 다시 만들기(닿았을 때만, 최대 2번)";

        /// <summary>디버그 창 '이전 이미지 고치기' 선택지. 맨 앞이 고치기 모드의 기본값</summary>
        public static readonly (string Version, string Label, string Text)[] EditPrompts =
        {
            (TailDetachVersion, "꼬리 닿은 곳만 떼기 (tail-detach, 자동 수정용, 검증 전)", TailDetachPrompt),
            (TailFurFixVersion, "꼬리 털까지 들기 (tail-fur-fix, 비교용)", TailFurFixPrompt),
        };

        /// <summary>6일차: 꼬리 처리 단계(tail-fix, tail-fix-2) 하나당 POST 상한. 이미지 1세트(image-to-image 생성 1회)당.
        /// 파이프라인이 POST 직전에 job.tailFixAttempts / tailFix2Attempts와 비교함 (Docs/day6-plan.md 1장). 세트 전체 상한은 TailFixRounds</summary>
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
        public const int RigCheckCost = 1; // 디버그 창 단계별 탭의 시험 버튼만 (12/23부터 파이프라인은 리깅 확인을 안 함)
        public const int RigCost = 5;
        public static int R2TotalCost => ImageToImageCost(ImageModel) + MultiImageTo3DCost + RemeshCost + RigCost; // 46
        /// <summary>꼬리 처리가 최대로 일어날 때 (46 + 2 × 6 = 58, 예전 방식이면 52). 꼬리 처리 1번 = image-to-image 1회</summary>
        public static int R2MaxCost => R2TotalCost + TailFixRounds * ImageToImageCost(ImageModel);

        // 폴링·타임아웃·재시도
        public const int DefaultPollSec = 5;
        public const int GetTimeoutSec = 30;
        public const int PostTimeoutSec = 120;   // data URI 업로드가 수 MB라 길게
        public const int MaxAttempts = 6;
        public const int MaxBackoffSec = 30;
        public const int ConcurrencyWaitSec = 30; // 429 NoMorePendingTasks
    }
}
