// 6일차: 리깅용 이미지(정면·옆·뒤)를 보고 "꼬리나 꼬리털이 등·엉덩이에 닿았는지" 판단 (Docs/day6-plan.md 1장).
// 구현: FakeTailContactChecker (가짜 시험 모드), ClaudeTailContactChecker (실제 모드, Claude Haiku 5.5 tc-v1, 에디터와 ANTHROPIC_DIRECT_CLIENT 개발 빌드만). 고르기는 TailCheckers.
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

        public override string ToString() => $"{(Touching ? "닿음" : "안 닿음")}: {Reason}";
    }

    public interface ITailContactChecker
    {
        /// <summary>로그·job 기록용 이름 (예: fake, claude-haiku-5-5)</summary>
        string Name { get; }

        /// <summary>이미지 경로(job 폴더의 미리보기 파일)를 보고 판단. 실패하면 예외 (파이프라인은 수정 없이 진행).</summary>
        Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default);
    }
}
