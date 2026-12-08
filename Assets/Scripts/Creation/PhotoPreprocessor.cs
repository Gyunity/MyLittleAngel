// run.js toDataUri와 같은 방식: 긴 변 2048px 이하로 축소 → 흰 배경 합성 → JPEG(90) → data URI.
// 다른 점: Unity LoadImage는 EXIF 회전을 적용하지 않음 (6일차 갤러리 연동 때 처리), webp를 읽지 못함.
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

        public static Result FromFile(string path)
        {
            if (!IsSupported(path))
                throw new ArgumentException($"지원하지 않는 형식: {Path.GetFileName(path)} (jpg, jpeg, png만 받음)");
            var bytes = File.ReadAllBytes(path);
            var r = FromBytes(bytes);
            r.FileName = Path.GetFileName(path);
            return r;
        }

        public static Result FromBytes(byte[] bytes)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Texture2D dst = null;
            RenderTexture rt = null;
            try
            {
                if (!src.LoadImage(bytes, false))
                    throw new ArgumentException("이미지를 읽지 못함");
                int w = src.width, h = src.height;
                float scale = Mathf.Min(1f, (float)MaxSide / Mathf.Max(w, h));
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
                var jpg = dst.EncodeToJPG(JpegQuality);

                return new Result
                {
                    DataUri = "data:image/jpeg;base64," + Convert.ToBase64String(jpg),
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
