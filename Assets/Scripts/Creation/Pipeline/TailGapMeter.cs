// 12/23: 꼬리-몸 틈 코드 검사 — 미리보기에서 옆모습을 찾아 읽고 TailGapSilhouette로 잼 (무료, 네트워크 없음).
// 파이프라인 자리: PipelineOptions.TailGapMeter (고르기는 TailCheckers.GapFor). 가짜는 FakeTailContactChecker.GapMeter.
//   재생성본(v3i5)과 tail-detach본은 판정에 쓰고(닿음이면 실패), 처음 이미지(v3f)는 job.json에 기록만 함.
// 기준값: TailGapSilhouette.GapLimit, NarrowLimit, HangLimit (뿌리 붙음은 RootLimit, RootShareLimit).
using System;
using System.Collections.Generic;

namespace MyLittleAngel.Creation.Pipeline
{
    public sealed class TailGapResult
    {
        /// <summary>측정값. null이면 못 잼 (Error 참고)</summary>
        public TailGapSilhouette.Result? Value;
        /// <summary>잰 옆모습 파일 이름</summary>
        public string SideImage;
        public string Error;

        /// <summary>null이면 못 잼</summary>
        public bool? Touching => Value?.Touching;

        public override string ToString() => Value is { } v
            ? $"{(v.Touching ? "닿음" : "안 닿음")} ({v}, {SideImage})"
            : $"못 잼: {Error}";
    }

    public interface ITailGapMeter
    {
        /// <summary>로그·job 기록용 이름</summary>
        string Name { get; }
        /// <summary>이미지 세트(정면·옆·뒤)에서 옆모습을 찾아 잼. 못 재면 예외 없이 Error. 메인 스레드에서 부름</summary>
        TailGapResult Measure(IReadOnlyList<string> imagePaths);
    }

    public sealed class SilhouetteTailGapMeter : ITailGapMeter
    {
        public string Name => "silhouette-gap";

        public TailGapResult Measure(IReadOnlyList<string> imagePaths)
        {
            var res = new TailGapResult();
            try
            {
                var rgba = TailSideView.Load(imagePaths, out var w, out var h, out res.SideImage, out res.Error);
                if (rgba == null) return res;
                if (TailGapSilhouette.TryMeasure(rgba, w, h, out var r, out var why)) res.Value = r;
                else res.Error = why;
            }
            catch (Exception e)
            {
                res.Error = $"{e.GetType().Name}: {e.Message}";
            }
            return res;
        }
    }
}
