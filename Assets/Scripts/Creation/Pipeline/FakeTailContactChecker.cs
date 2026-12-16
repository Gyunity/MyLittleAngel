// 6일차: 크레딧·비전 AI 없이 꼬리 판단을 흉내냄. 디버그 창과 가짜 점검에서 결과를 직접 고름.
// 원래 이미지와 자동 수정본(파일 이름이 fix_로 시작)에 각각 다른 답을 줌 → 앱을 다시 켜고 이어하기를 해도 같은 답.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MyLittleAngel.Creation.Pipeline
{
    public class FakeTailContactChecker : ITailContactChecker
    {
        public enum Answer
        {
            NotTouching,
            Touching,
            Error,
        }

        /// <summary>디버그 창에서 고르는 순서 그대로</summary>
        public static readonly (string Label, Answer Original, Answer Fixed)[] Presets =
        {
            ("안 닿음 (수정 없음)", Answer.NotTouching, Answer.NotTouching),
            ("닿음 → 수정 후 떨어짐", Answer.Touching, Answer.NotTouching),
            ("닿음 → 수정 후에도 닿음", Answer.Touching, Answer.Touching),
            ("판단 오류 (수정 없이 진행)", Answer.Error, Answer.Error),
        };

        /// <summary>원래 이미지에 대한 답</summary>
        public Answer Original = Answer.NotTouching;
        /// <summary>자동 수정본에 대한 답</summary>
        public Answer Fixed = Answer.NotTouching;
        public int DelayMs = 200;

        /// <summary>호출 횟수 (점검용)</summary>
        public int Calls { get; private set; }
        public List<IReadOnlyList<string>> Received { get; } = new();

        public string Name => "fake";

        public FakeTailContactChecker() { }

        public FakeTailContactChecker(Answer original, Answer fixedAnswer)
        {
            Original = original;
            Fixed = fixedAnswer;
        }

        public void ApplyPreset(int index)
        {
            var p = Presets[Math.Clamp(index, 0, Presets.Length - 1)];
            Original = p.Original;
            Fixed = p.Fixed;
        }

        public async Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
        {
            Calls++;
            Received.Add(imagePaths?.ToList() ?? new List<string>());
            if (DelayMs > 0) await Task.Delay(DelayMs, ct);
            ct.ThrowIfCancellationRequested();
            if (imagePaths == null || imagePaths.Count == 0) throw new ArgumentException("판단할 이미지가 없음");

            bool isFix = imagePaths.All(p => Path.GetFileName(p).StartsWith(DogCreationPipeline.FixPreviewPrefix, StringComparison.Ordinal));
            var answer = isFix ? Fixed : Original;
            return answer switch
            {
                Answer.Touching => new TailContactResult { Touching = true, Reason = $"가짜: {(isFix ? "수정본" : "원래 이미지")} 뒤 보기에서 꼬리털이 엉덩이에 닿음" },
                Answer.NotTouching => new TailContactResult { Touching = false, Reason = $"가짜: {(isFix ? "수정본" : "원래 이미지")} 꼬리와 몸 사이에 배경이 보임" },
                _ => throw new InvalidOperationException("가짜 판단 오류 (비전 AI 응답 없음 흉내)"),
            };
        }
    }
}
