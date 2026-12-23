// 12/23: 꼬리 뿌리 위치 코드 검사 — 재생성본 미리보기에서 옆모습을 찾아 읽고 TailBaseSilhouette로 잼 (무료, 네트워크 없음).
// 파이프라인 자리: PipelineOptions.TailBaseMeter (고르기는 TailCheckers.BaseFor). 가짜는 FakeTailContactChecker.BaseMeter.
// 기준값: TailBaseSilhouette.FailPercent.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.Pipeline
{
    public sealed class TailBaseResult
    {
        /// <summary>엉덩이 끝부터 꼬리 윗선이 솟아 있는 구간 ÷ 몸 길이 (%). null이면 못 잼 (Error 참고)</summary>
        public float? Percent;
        /// <summary>잰 옆모습 파일 이름</summary>
        public string SideImage;
        public string Error;

        /// <summary>null이면 못 잼</summary>
        public bool? Pass => Percent is { } p ? TailBaseSilhouette.IsPass(p) : null;

        public override string ToString() => Percent is { } p
            ? $"{p:0.0}% → {(Pass == true ? "통과" : "실패")} (기준 {TailBaseSilhouette.FailPercent:0}% 이상 실패, {SideImage})"
            : $"못 잼: {Error}";
    }

    public interface ITailBaseMeter
    {
        /// <summary>로그·job 기록용 이름</summary>
        string Name { get; }
        /// <summary>이미지 세트(정면·옆·뒤)에서 옆모습을 찾아 잼. 못 재면 예외 없이 Error. 메인 스레드에서 부름</summary>
        TailBaseResult Measure(IReadOnlyList<string> imagePaths);
    }

    public sealed class SilhouetteTailBaseMeter : ITailBaseMeter
    {
        public string Name => "silhouette";

        public TailBaseResult Measure(IReadOnlyList<string> imagePaths)
        {
            var res = new TailBaseResult();
            try
            {
                var rgba = TailSideView.Load(imagePaths, out var w, out var h, out res.SideImage, out res.Error);
                if (rgba == null) return res;
                if (TailBaseSilhouette.TryMeasure(rgba, w, h, out var r, out var why)) res.Percent = r.Percent;
                else res.Error = why;
            }
            catch (Exception e)
            {
                res.Error = $"{e.GetType().Name}: {e.Message}";
            }
            return res;
        }
    }

    /// <summary>세 이미지 중 옆모습 찾기·읽기. 12/23에 ClaudeTailContactChecker에서 옮김 (tc-v5의 side view 이름표와 뿌리 위치·틈 측정이 같은 이미지를 보게)</summary>
    public static class TailSideView
    {
        /// <summary>제일 넓은 이미지가 두 번째보다 이만큼은 넓어야 옆모습으로 봄</summary>
        public const float WidthRatio = 1.25f;

        /// <summary>가로가 제일 넓은 이미지를 옆 이미지로. 크기를 못 읽거나, 두 장 미만이거나,
        /// 제일 넓은 폭이 두 번째의 WidthRatio배 미만이면(크기가 같거나 구분이 안 됨) -1. why에 이유</summary>
        public static int Find(IReadOnlyList<string> imagePaths, out string why)
        {
            if (imagePaths == null || imagePaths.Count < 2) { why = "이미지가 2장 미만"; return -1; }
            var widths = new List<int>();
            foreach (var p in imagePaths)
            {
                if (!TryReadSize(p, out var w, out _)) { why = $"크기를 못 읽음 ({Path.GetFileName(p)})"; return -1; }
                widths.Add(w);
            }
            var sizes = string.Join(", ", imagePaths.Select((p, i) => $"{Path.GetFileName(p)} 폭 {widths[i]}"));
            int best = 0;
            for (int i = 1; i < widths.Count; i++) if (widths[i] > widths[best]) best = i;
            int second = widths.Where((_, i) => i != best).Max();
            if (widths[best] < second * WidthRatio)
            {
                why = $"제일 넓은 폭이 두 번째의 {WidthRatio}배 미만 ({sizes})";
                return -1;
            }
            why = sizes;
            return best;
        }

        /// <summary>옆모습을 찾아 픽셀을 읽음 (R,G,B,A 4바이트, 맨 윗줄부터). 옆모습이 없거나 이미지가 깨졌으면 null과 error.
        /// 파일 읽기 예외는 그대로 던짐 (sideImage는 그 전에 채움). 메인 스레드에서 부름</summary>
        public static byte[] Load(IReadOnlyList<string> imagePaths, out int w, out int h, out string sideImage, out string error)
        {
            w = h = 0;
            sideImage = error = null;
            var side = Find(imagePaths, out var why);
            if (side < 0) { error = $"옆모습을 찾지 못함: {why}"; return null; }
            sideImage = Path.GetFileName(imagePaths[side]);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(imagePaths[side]))) { error = "이미지를 읽지 못함"; return null; }
                w = tex.width;
                h = tex.height;
                var px = tex.GetPixels32();
                var rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = px[(h - 1 - y) * w + x]; // Unity는 아랫줄부터라 위아래를 뒤집음
                    int i = (y * w + x) * 4;
                    rgba[i] = c.r;
                    rgba[i + 1] = c.g;
                    rgba[i + 2] = c.b;
                    rgba[i + 3] = c.a;
                }
                return rgba;
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        /// <summary>PNG·JPEG 헤더에서 크기만 읽음 (텍스처를 만들지 않음)</summary>
        public static bool TryReadSize(string path, out int w, out int h)
        {
            w = h = 0;
            try
            {
                using var f = File.OpenRead(path);
                var head = new byte[24];
                if (f.Read(head, 0, 24) < 24) return false;
                if (head[0] == 0x89 && head[1] == 'P' && head[2] == 'N' && head[3] == 'G')
                {
                    w = BigEndian(head, 16);
                    h = BigEndian(head, 20);
                    return w > 0 && h > 0;
                }
                if (head[0] == 0xFF && head[1] == 0xD8)
                {
                    f.Position = 2;
                    var b = new byte[7];
                    while (f.Position < f.Length)
                    {
                        if (f.ReadByte() != 0xFF) continue;
                        int marker = f.ReadByte();
                        while (marker == 0xFF) marker = f.ReadByte();
                        if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                        if (f.Read(b, 0, 2) < 2) return false;
                        int len = (b[0] << 8) | b[1];
                        bool sof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                        if (sof)
                        {
                            if (f.Read(b, 0, 5) < 5) return false;
                            h = (b[1] << 8) | b[2];
                            w = (b[3] << 8) | b[4];
                            return w > 0 && h > 0;
                        }
                        f.Position += len - 2;
                    }
                }
            }
            catch { /* 읽기 실패 → 모름 */ }
            return false;
        }

        static int BigEndian(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
    }
}
