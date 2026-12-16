// 6일차: 모드별 꼬리 판단기 고르기 (Docs/day6-plan.md 1장, 3장).
// 실제 모드: ClaudeTailContactChecker (tc-v1, 12/16 확정). 가짜 시험 모드는 FakeTailContactChecker를 직접 만들어 씀.
// 판단기가 실패하면(키 없음 포함) 파이프라인이 기록만 하고 꼬리 수정 없이 진행 (크레딧 안 씀).
// 폰: ANTHROPIC_DIRECT_CLIENT 심볼이 있는 개발 빌드에서만 Claude 판단기가 있음. 출시 빌드는 null → 꼬리 확인 없이 진행.
using UnityEngine;

namespace MyLittleAngel.Creation.Pipeline
{
    public static class TailCheckers
    {
        /// <summary>판단 1회 예상 비용 (Docs/day6-plan.md 1장 추정, 실제 시험 평균 약 $0.0004)</summary>
        public const string ClaudeCostPerCheck = "$0.0005";

        /// <summary>실제 모드 판단기. 이 빌드에 판단기가 없으면 null (파이프라인은 꼬리 확인 없이 진행).
        /// note: 화면·로그용 한 줄 (모델, 키 상태)</summary>
        public static ITailContactChecker ForRealMode(out string note)
        {
#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT
#if !UNITY_EDITOR
            // 이중 안전장치: 심볼이 실수로 출시 빌드에 들어가도 키 파일을 읽지 않음 (빌드 가드가 먼저 막음)
            if (!Debug.isDebugBuild)
            {
                note = "출시 빌드라 꼬리 판단기를 쓰지 않음 → 꼬리 확인 없이 진행";
                Debug.LogWarning("[TailCheck] " + note);
                return null;
            }
#endif
            var c = new ClaudeTailContactChecker(ClaudeTailContactChecker.DefaultPromptVersion);
            note = ClaudeTailContactChecker.TryGetKey(out _, out var keyError)
                ? $"{c.Name} ({ClaudeTailContactChecker.KeySourceLabel})"
                : $"{c.Name} — {keyError} → 판단 실패로 기록하고 꼬리 수정 없이 진행";
            Debug.Log("[TailCheck] 실제 모드 판단기: " + note);
            return c;
#else
            note = "이 빌드에는 꼬리 판단기가 없음 (ANTHROPIC_DIRECT_CLIENT 없음) → 꼬리 확인 없이 진행";
            return null;
#endif
        }

        /// <summary>유료 확인 창에 붙이는 한 줄 (Meshy 크레딧과 별도인 Anthropic 비용)</summary>
        public static string SpendLine(ITailContactChecker checker, string note) =>
            checker == null
                ? $"꼬리 판단: 없음 ({note}). 꼬리 자동 수정도 하지 않음"
                : checker is FakeTailContactChecker
                    ? $"꼬리 판단: {checker.Name} (가짜, 비용 없음)"
                    : $"꼬리 판단: {note} — 이미지 세트당 최대 2회, 1회 약 {ClaudeCostPerCheck}, Anthropic 별도 과금 (Meshy 크레딧 아님)";
    }
}
