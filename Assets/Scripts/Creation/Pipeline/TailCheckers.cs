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

        /// <summary>확인 판단(1차 tc-v1이 닿음일 때 같은 이미지로 한 번 더)에 쓰는 Claude 프롬프트 버전.
        /// 12/22 tc-v3 → tc-v4: 포메 실기 d51e에서 tc-v3가 예문을 베껴 "말린 꼬리가 떠 있음"으로 안 닿음 → tail-detach → 2차도 닿음
        /// (tc-v3는 말린 꼬리를 떠 있다고 보는 경향, 14세트 시험에서 b402·f865 놓침). 바꾸려면 이 값만 (ClaudeTailContactChecker.PromptVersions 중 하나)</summary>
        public const string ConfirmPromptVersion = "tc-v4";

        /// <summary>12/22: 주 판단기에 맞는 확인 판단기 (PipelineOptions.TailConfirmChecker).
        /// 가짜 → 같은 프리셋의 ConfirmChecker, Claude → ConfirmPromptVersion. 예전 방식(detach-only)이거나 주 판단기가 없으면 null</summary>
        public static ITailContactChecker ConfirmFor(ITailContactChecker main)
        {
            if (main == null || Meshy.MeshyDefaults.AutoTailFixMode != Meshy.MeshyDefaults.TailFixModeTwoStep) return null;
            if (main is FakeTailContactChecker fake) return fake.ConfirmChecker;
#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT
            if (main is ClaudeTailContactChecker) return new ClaudeTailContactChecker(ConfirmPromptVersion);
#endif
            return null;
        }

        /// <summary>12/22 밤: 재생성본(곧은 꼬리 v3i5)의 재판단에 쓰는 곧은 꼬리 검사 버전. tc-v1 + 확인 판단 대신 이것 한 번.
        /// 바꾸려면 이 값만 (ClaudeTailContactChecker.PromptVersions 중 IsStraightCheck인 것)</summary>
        public const string StraightPromptVersion = "tc-v5";

        /// <summary>12/22 밤: 주 판단기에 맞는 곧은 꼬리 검사기 (PipelineOptions.TailStraightChecker).
        /// 가짜 → 같은 프리셋의 StraightChecker, Claude → StraightPromptVersion. 예전 방식이거나 주 판단기가 없으면 null</summary>
        public static ITailContactChecker StraightFor(ITailContactChecker main)
        {
            if (main == null || Meshy.MeshyDefaults.AutoTailFixMode != Meshy.MeshyDefaults.TailFixModeTwoStep) return null;
            if (main is FakeTailContactChecker fake) return fake.StraightChecker;
#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT
            if (main is ClaudeTailContactChecker) return new ClaudeTailContactChecker(StraightPromptVersion);
#endif
            return null;
        }

        /// <summary>12/23: 주 판단기에 맞는 꼬리 뿌리 위치 측정기 (PipelineOptions.TailBaseMeter). AI 호출이 아니라 비용 없음.
        /// 가짜 → 같은 프리셋의 BaseMeter, Claude → SilhouetteTailBaseMeter. 예전 방식이거나 주 판단기가 없으면 null</summary>
        public static ITailBaseMeter BaseFor(ITailContactChecker main)
        {
            if (main == null || Meshy.MeshyDefaults.AutoTailFixMode != Meshy.MeshyDefaults.TailFixModeTwoStep) return null;
            if (main is FakeTailContactChecker fake) return fake.BaseMeter;
#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT
            if (main is ClaudeTailContactChecker) return new SilhouetteTailBaseMeter();
#endif
            return null;
        }

        /// <summary>12/23: 주 판단기에 맞는 꼬리-몸 틈 측정기 (PipelineOptions.TailGapMeter). AI 호출이 아니라 비용 없음.
        /// 가짜 → 같은 프리셋의 GapMeter, Claude → SilhouetteTailGapMeter. 예전 방식이거나 주 판단기가 없으면 null</summary>
        public static ITailGapMeter GapFor(ITailContactChecker main)
        {
            if (main == null || Meshy.MeshyDefaults.AutoTailFixMode != Meshy.MeshyDefaults.TailFixModeTwoStep) return null;
            if (main is FakeTailContactChecker fake) return fake.GapMeter;
#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT
            if (main is ClaudeTailContactChecker) return new SilhouetteTailGapMeter();
#endif
            return null;
        }

        /// <summary>유료 확인 창에 붙이는 한 줄 (Meshy 크레딧과 별도인 Anthropic 비용)</summary>
        public static string SpendLine(ITailContactChecker checker, string note) =>
            checker == null
                ? $"꼬리 판단: 없음 ({note}). 꼬리 자동 수정도 하지 않음"
                : checker is FakeTailContactChecker
                    ? $"꼬리 판단: {checker.Name} (가짜, 비용 없음)"
                    : $"꼬리 판단: {note} — 이미지 세트당 최대 {MaxChecksPerSet}회 (원래 이미지 tc-v1 + {ConfirmPromptVersion}, " +
                      $"tail-detach본 tc-v1 + {ConfirmPromptVersion}, 재생성본 {StraightPromptVersion} (오류면 한 번 다시)), " +
                      $"1회 약 {ClaudeCostPerCheck}, Anthropic 별도 과금 (Meshy 크레딧 아님)";

        /// <summary>이미지 세트당 판단 최대 횟수.
        /// 두 단계: 원래 이미지 2 (tc-v1·확인) + 1번째 처리본 최대 2 (tail-detach본은 tc-v1·확인, 재생성본은 tc-v5 오류면 한 번 다시 = 2)
        /// + 2번째 재생성본 최대 2 (tc-v5, 오류면 한 번 다시) = 6.
        /// 예전 방식: 원래·수정본 2</summary>
        public static int MaxChecksPerSet =>
            Meshy.MeshyDefaults.AutoTailFixMode == Meshy.MeshyDefaults.TailFixModeTwoStep ? 2 + 2 + DogCreationPipeline.StraightTriesPerImage : 2;
    }
}
