// 6일차: 모드별 꼬리 판단기 고르기 (Docs/day6-plan.md 1장).
// 실제 모드: ClaudeTailContactChecker (tc-v1, 12/16 확정). 가짜 시험 모드는 FakeTailContactChecker를 직접 만들어 씀.
// 판단기가 실패하면(키 없음 포함) 파이프라인이 기록만 하고 꼬리 수정 없이 진행 (크레딧 안 씀).
namespace MyLittleAngel.Creation.Pipeline
{
    public static class TailCheckers
    {
        /// <summary>실제 모드 판단기. 이 빌드에 판단기가 없으면 null (파이프라인은 꼬리 확인 없이 진행).
        /// note: 화면·로그용 한 줄 (모델, 키 상태)</summary>
        public static ITailContactChecker ForRealMode(out string note)
        {
#if UNITY_EDITOR
            var c = new ClaudeTailContactChecker(ClaudeTailContactChecker.DefaultPromptVersion);
            note = ClaudeTailContactChecker.TryGetKey(out _, out var keyError)
                ? $"{c.Name} (.env 키)"
                : $"{c.Name} — {keyError} → 판단 실패로 기록하고 꼬리 수정 없이 진행";
            return c;
#else
            note = "이 빌드에는 꼬리 판단기가 없음 → 꼬리 확인 없이 진행";
            return null;
#endif
        }
    }
}
