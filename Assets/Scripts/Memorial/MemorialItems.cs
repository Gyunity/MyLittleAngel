// 28일차: 방에 놓는 물건. 종류마다 만드는 함수 하나 (나중에 석상, 유품을 여기에 더한다).
// 자리(parent)의 원점은 벽면(또는 바닥), forward는 방 안쪽이다.
// 바닥에 놓는 물건은 room.Area.AddObstacle로 강아지가 피해 가게 한다.
using System;
using System.Collections.Generic;
using System.IO;
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.UI;

public static class MemorialItems
{
    // 저장 파일에 들어가는 이름이라 바꾸지 않는다
    public const string Photo = "photo";
    public const string NamePlate = "nameplate";

    static readonly Dictionary<string, Action<MemorialItem, MemorialData, MemorialRoom, Transform>> builders = new()
    {
        [Photo] = BuildPhoto,
        [NamePlate] = BuildNamePlate,
    };

    static readonly Color FrameWood = new(0.62f, 0.45f, 0.31f);
    static readonly Color Mat = new(0.99f, 0.98f, 0.95f);
    static readonly Color Ink = new(0.29f, 0.22f, 0.17f);
    static readonly Color MutedInk = new(0.55f, 0.50f, 0.45f);
    // Quad와 Canvas는 forward 반대쪽에서 보이므로 방 안쪽을 보게 돌린다
    static readonly Quaternion FaceRoom = Quaternion.Euler(0f, 180f, 0f);

    /// <summary>모르는 종류면 false</summary>
    public static bool TryBuild(MemorialItem item, MemorialData data, MemorialRoom room, Transform parent)
    {
        if (!builders.TryGetValue(item.Type, out var build)) return false;
        build(item, data, room, parent);
        return true;
    }

    static void BuildPhoto(MemorialItem item, MemorialData data, MemorialRoom room, Transform parent)
    {
        const float maxSide = 0.56f, matWidth = 0.035f, frameWidth = 0.03f;
        var texture = LoadPhoto(item, data);
        // 사진 비율을 지키고 긴 변을 맞춘다
        var size = texture == null ? new Vector2(maxSide * 0.8f, maxSide)
            : new Vector2(texture.width, texture.height) * (maxSide / Mathf.Max(texture.width, texture.height));
        var inner = size + Vector2.one * (matWidth * 2f);
        var outer = inner + Vector2.one * (frameWidth * 2f);
        room.AddBox("Frame", new Vector3(0f, 0f, 0.0125f), new Vector3(outer.x, outer.y, 0.025f), FrameWood, parent);
        room.AddQuad("Mat", new Vector3(0f, 0f, 0.028f), FaceRoom, inner, Mat, parent);
        if (texture != null) room.AddPhoto(new Vector3(0f, 0f, 0.031f), FaceRoom, size, texture, parent);
        else AddText(parent, CreationStrings.RoomPhotoEmpty, new Vector3(0f, 0f, 0.031f), size, MutedInk, 34);
    }

    static Texture2D LoadPhoto(MemorialItem item, MemorialData data)
    {
        if (string.IsNullOrEmpty(item.File)) return null;
        var path = Path.Combine(data.Dir, item.File);
        Texture2D texture = null;
        try
        {
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
            if (texture.LoadImage(File.ReadAllBytes(path), true)) return texture;
            Debug.LogWarning($"[MemorialItems] 사진을 읽지 못했습니다: {path}");
        }
        catch (Exception e) { Debug.LogWarning($"[MemorialItems] 사진을 읽지 못했습니다 ({path}): {e.Message}"); }
        UnityEngine.Object.Destroy(texture);
        return null;
    }

    static void BuildNamePlate(MemorialItem item, MemorialData data, MemorialRoom room, Transform parent)
    {
        var size = new Vector2(0.52f, 0.15f);
        room.AddBox("Plate", new Vector3(0f, 0f, 0.009f), new Vector3(size.x + 0.03f, size.y + 0.03f, 0.018f), FrameWood, parent);
        room.AddQuad("Face", new Vector3(0f, 0f, 0.021f), FaceRoom, size, Mat, parent);
        var name = string.IsNullOrWhiteSpace(data.Name) ? CreationStrings.RoomDefaultName : data.Name;
        AddText(parent, name, new Vector3(0f, 0f, 0.024f), size, Ink, 78);
    }

    /// <summary>벽에 붙는 한 줄 글자. size는 m, fontSize는 mm쯤</summary>
    static void AddText(Transform parent, string s, Vector3 pos, Vector2 size, Color color, int fontSize)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;   // 가까이 봐도 글자가 흐리지 않게
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = size * 1000f;
        rt.localScale = Vector3.one * 0.001f;
        rt.SetLocalPositionAndRotation(pos, FaceRoom);

        var textGo = new GameObject("Label", typeof(RectTransform));
        var textRt = (RectTransform)textGo.transform;
        textRt.SetParent(rt, false);
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = textRt.offsetMax = Vector2.zero;
        var text = textGo.AddComponent<Text>();
        text.font = KoreanFonts.Bold;
        text.fontSize = fontSize;
        text.text = s;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        textGo.AddComponent<OneLineText>().MaxSize = fontSize;
    }
}