// run.js toDataUri와 같은 방식: 긴 변 2048px 이하로 축소 → 흰 배경 합성 → JPEG(90) → data URI.
// 29일차: EXIF 방향 표시대로 픽셀을 돌려 바로 세움 (run.js의 sharp().rotate()와 같음). 다른 점: webp를 읽지 못함.
using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation
{
    public static class PhotoPreprocessor
    {
        public const int MaxSide = 2048;
        public const int JpegQuality = 90;

        public struct Result
        {
            public string DataUri;
            public byte[] Jpeg;
            public string FileName;
            public int OriginalWidth, OriginalHeight;
            public long OriginalBytes;
            public int SentWidth, SentHeight;
            public int SentBytes;

            public override string ToString() =>
                $"{FileName}: {OriginalWidth}x{OriginalHeight} {OriginalBytes / 1e6:0.0}MB → {SentWidth}x{SentHeight} {SentBytes / 1e6:0.0}MB";
        }

        public static bool IsSupported(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".jpg" or ".jpeg" or ".png";
        }

        public static Result FromFile(string path, int maxSide = MaxSide)
        {
            if (!IsSupported(path))
                throw new ArgumentException($"지원하지 않는 형식: {Path.GetFileName(path)} (jpg, jpeg, png만 받음)");
            var bytes = File.ReadAllBytes(path);
            var r = FromBytes(bytes, maxSide);
            r.FileName = Path.GetFileName(path);
            return r;
        }

        public static Result FromBytes(byte[] bytes, int maxSide = MaxSide)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Texture2D dst = null;
            RenderTexture rt = null;
            try
            {
                if (!src.LoadImage(bytes, false))
                    throw new ArgumentException("이미지를 읽지 못함");
                int w = src.width, h = src.height;
                float scale = Mathf.Min(1f, (float)maxSide / Mathf.Max(w, h));
                int tw = Mathf.Max(1, Mathf.RoundToInt(w * scale));
                int th = Mathf.Max(1, Mathf.RoundToInt(h * scale));

                Color32[] px;
                if (tw == w && th == h)
                {
                    px = src.GetPixels32();
                }
                else
                {
                    rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    rt.filterMode = FilterMode.Bilinear;
                    src.filterMode = FilterMode.Bilinear;
                    Graphics.Blit(src, rt);
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    dst = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                    dst.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                    RenderTexture.active = prev;
                    px = dst.GetPixels32();
                }

                // 투명 영역 → 흰색 (JPEG엔 알파 없음)
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i];
                    if (c.a == 255) continue;
                    int a = c.a, inv = 255 - a;
                    px[i] = new Color32((byte)((c.r * a + 255 * inv) / 255), (byte)((c.g * a + 255 * inv) / 255),
                        (byte)((c.b * a + 255 * inv) / 255), 255);
                }
                if (dst == null) dst = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                dst.SetPixels32(px);
                dst.Apply(false);
                // EXIF 표시가 있으면 줄인 뒤 바로 세운다 (표시는 JPEG로 다시 만들 때 사라지므로 픽셀을 돌려야 함)
                int orientation = PhotoOrientation.Read(bytes);
                if (orientation != 1)
                {
                    px = PhotoOrientation.Apply(px, ref tw, ref th, orientation);
                    DestroyTex(dst);
                    dst = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                    dst.SetPixels32(px);
                    dst.Apply(false);
                }
                var jpg = dst.EncodeToJPG(JpegQuality);

                return new Result
                {
                    DataUri = "data:image/jpeg;base64," + Convert.ToBase64String(jpg),
                    Jpeg = jpg,
                    OriginalWidth = w, OriginalHeight = h, OriginalBytes = bytes.Length,
                    SentWidth = tw, SentHeight = th, SentBytes = jpg.Length,
                };
            }
            finally
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                DestroyTex(src);
                DestroyTex(dst);
            }
        }

        static void DestroyTex(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
