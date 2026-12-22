// 6일차: 리깅용 이미지(정면·옆·뒤)를 보고 "꼬리나 꼬리털이 등·엉덩이에 닿았는지" 판단 (Docs/day6-plan.md 1장).
// 구현: FakeTailContactChecker (가짜 시험 모드), ClaudeTailContactChecker (실제 모드, Claude Haiku 5.5 tc-v1, 에디터와 ANTHROPIC_DIRECT_CLIENT 개발 빌드만). 고르기는 TailCheckers.
// 12/22 밤: 곧은 꼬리 재생성본 검사(tc-v5)는 같은 인터페이스로 Pass·두 질문 답·관찰 칸을 더 채움 (Touching = !Pass).
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MyLittleAngel.Creation.Pipeline
{
    public sealed class TailContactResult
    {
        /// <summary>꼬리(털 포함)가 등·엉덩이·다리에 닿음</summary>
        public bool Touching;
        /// <summary>판단 이유 한 줄</summary>
        public string Reason;

        // ---- 12/22 밤: 곧은 꼬리 검사(tc-v5)만 채움. 다른 판단기는 null ----
        /// <summary>tc-v5 통과 (앞모습에 꼬리 안 보임 + 옆모습에서 꼬리가 몸에 안 닿음). Touching = !Pass</summary>
        public bool? Pass;
        /// <summary>질문 1: 앞모습에서 꼬리가 보임 (실패)</summary>
        public bool? FrontTailVisible;
        /// <summary>질문 2: 옆모습에서 뿌리 밖 꼬리가 엉덩이·등·뒷다리에 닿음 (실패)</summary>
        public bool? TailTouchingBody;
        /// <summary>질문 3 (12/22 밤): 옆모습에서 꼬리 뿌리가 엉덩이 끝이 아니라 등 중간·허리에서 나옴 (실패). 질문 3 전 기록은 null</summary>
        public bool? TailBaseMisplaced;
        /// <summary>관찰: 앞모습에서 꼬리가 보이는지·어디에</summary>
        public string FrontNote;
        /// <summary>관찰: 옆모습에서 꼬리 뿌리가 몸의 어디에서 나오는지 (질문 3)</summary>
        public string BaseNote;
        /// <summary>관찰: 옆모습에서 꼬리 방향과 몸 사이</summary>
        public string SideNote;

        public override string ToString() =>
            Pass is { } pass
                ? $"{(pass ? "통과" : "실패")} (앞 꼬리 {Yn(FrontTailVisible, "보임", "안 보임")}, 옆 {Yn(TailTouchingBody, "닿음", "안 닿음")}, 뿌리 {Yn(TailBaseMisplaced, "등 중간", "엉덩이 끝")}): {Reason}"
                : $"{(Touching ? "닿음" : "안 닿음")}: {Reason}";

        static string Yn(bool? v, string yes, string no) => v == null ? "?" : v.Value ? yes : no;
    }

    public interface ITailContactChecker
    {
        /// <summary>로그·job 기록용 이름 (예: fake, claude-haiku-5-5)</summary>
        string Name { get; }

        /// <summary>이미지 경로(job 폴더의 미리보기 파일)를 보고 판단. 실패하면 예외 (파이프라인은 수정 없이 진행).</summary>
        Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default);
    }
}
