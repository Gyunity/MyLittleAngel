// 29일차: 액자 사진의 파일, 돌리기, 자르기. 사진 파일은 고치지 않고 값만 memorial.json에 두므로 언제든 다시 편집할 수 있다.
// 자르기는 돌린 뒤의 사진 기준 비율 (왼쪽 위가 0,0).
using System;
using System.IO;
using MyLittleAngel.Creation;
using UnityEngine;

public static class FramePhoto
{
    public const string Folder = "memorial";
    public const float MinCrop = 0.1f;
    static readonly Rect Full = new(0f, 0f, 1f, 1f);

    public static int Rotation(MemorialItem item) => ((Mathf.RoundToInt(item.Rotate / 90f) * 90 % 360) + 360) % 360;

    /// <summary>저장된 자르기. 없거나 잘못된 값이면 전체</summary>
    public static Rect Crop(MemorialItem item)
    {
        var c = item.Crop;
        if (c is not { Length: 4 } || !Array.TrueForAll(c, float.IsFinite)) return Full;
        var r = Rect.MinMaxRect(Mathf.Clamp01(c[0]), Mathf.Clamp01(c[1]), Mathf.Clamp01(c[0] + c[2]), Mathf.Clamp01(c[1] + c[3]));
        return r.width < 0.01f || r.height < 0.01f ? Full : r;
    }

    public static void SetEdit(MemorialItem item, int rotation, Rect crop)
    {
        item.Rotate = rotation;
        bool all = crop.xMin < 0.002f && crop.yMin < 0.002f && crop.xMax > 0.998f && crop.yMax > 0.998f;
        static float R(float v) => (float)Math.Round(v, 4);
        item.Crop = all ? null : new[] { R(crop.x), R(crop.y), R(crop.width), R(crop.height) };
    }

    /// <summary>사진을 시계 방향으로 90도 돌릴 때 같은 부분을 가리키는 자르기</summary>
    public static Rect TurnCrop(Rect c) => new(1f - c.yMax, c.xMin, c.height, c.width);

    /// <summary>자르기 상자를 끈다. corner: 0 왼쪽 위, 1 오른쪽 위, 2 왼쪽 아래, 3 오른쪽 아래, 4 통째로 옮기기</summary>
    public static Rect DragCrop(Rect start, int corner, Vector2 move)
    {
        if (corner == 4)
            return new Rect(Mathf.Clamp(start.x + move.x, 0f, 1f - start.width), Mathf.Clamp(start.y + move.y, 0f, 1f - start.height), start.width, start.height);
        float x0 = start.xMin, x1 = start.xMax, y0 = start.yMin, y1 = start.yMax;
        if (corner is 0 or 2) x0 = Mathf.Clamp(x0 + move.x, 0f, x1 - MinCrop); else x1 = Mathf.Clamp(x1 + move.x, x0 + MinCrop, 1f);
        if (corner is 0 or 1) y0 = Mathf.Clamp(y0 + move.y, 0f, y1 - MinCrop); else y1 = Mathf.Clamp(y1 + move.y, y0 + MinCrop, 1f);
        return Rect.MinMaxRect(x0, y0, x1, y1);
    }

    /// <summary>고른 사진(바로 세워 줄인 JPEG)을 강아지 폴더에 넣고 상대 경로를 돌려준다. 이름이 매번 달라 예전 사진을 덮어쓰지 않는다</summary>
    public static string Write(string dir, byte[] jpeg)
    {
        var name = $"photo-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N").Substring(0, 4)}.jpg";
        Directory.CreateDirectory(Path.Combine(dir, Folder));
        File.WriteAllBytes(Path.Combine(dir, Folder, name), jpeg);
        return Folder + "/" + name;
    }

    /// <summary>액자에 걸 그림 (돌리고 자른 것). 읽지 못하면 null</summary>
    public static Texture2D Load(MemorialItem item, string dir)
    {
        if (string.IsNullOrEmpty(item.File)) return null;
        var path = Path.Combine(dir, item.File);
        Texture2D source = null, result = null;
        try
        {
            int rotation = Rotation(item);
            var crop = Crop(item);
            bool plain = rotation == 0 && crop == Full;
            source = NewTexture(2, 2);
            if (!source.LoadImage(File.ReadAllBytes(path), plain))
            {
                Debug.LogWarning($"[FramePhoto] 사진을 읽지 못했습니다: {path}");
                return null;
            }
            if (plain)
            {
                result = source;
                return result;
            }
            int w = source.width, h = source.height;
            var px = PhotoOrientation.Apply(source.GetPixels32(), ref w, ref h, PhotoOrientation.FromDegrees(rotation));
            int x0 = Mathf.Clamp(Mathf.RoundToInt(crop.xMin * w), 0, w - 1), x1 = Mathf.Clamp(Mathf.RoundToInt(crop.xMax * w), x0 + 1, w);
            int y0 = Mathf.Clamp(Mathf.RoundToInt((1f - crop.yMax) * h), 0, h - 1), y1 = Mathf.Clamp(Mathf.RoundToInt((1f - crop.yMin) * h), y0 + 1, h);
            int cw = x1 - x0, ch = y1 - y0;
            var cut = new Color32[cw * ch];
            for (int y = 0; y < ch; y++) Array.Copy(px, (y0 + y) * w + x0, cut, y * cw, cw);
            var texture = NewTexture(cw, ch);
            texture.SetPixels32(cut);
            texture.Apply(true, true);
            result = texture;
            return result;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FramePhoto] 사진을 읽지 못했습니다 ({path}): {e.Message}");
            return null;
        }
        finally { if (source != null && source != result) UnityEngine.Object.Destroy(source); }
    }

    static Texture2D NewTexture(int w, int h) =>
        new(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
}
