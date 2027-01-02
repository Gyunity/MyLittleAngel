// 코드로 만드는 화면의 공통 도우미 (캔버스, 안전 영역, 글자, 버튼). 새 화면만 쓴다. 예전 화면은 각자 만든 것을 그대로 둔다.
using System;
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.UI;

public static class UiKit
{
    public static readonly Color Paper = new(0.89f, 0.87f, 0.84f, 1f);   // 공간 이동 버튼(0.97)이 묻히지 않는 색
    public static readonly Color Ink = new(0.16f, 0.15f, 0.14f, 1f);
    public static readonly Color Muted = new(0.45f, 0.43f, 0.41f, 1f);
    public static readonly Color Primary = new(0.93f, 0.55f, 0.36f, 1f);
    public static readonly Color Shade = new(0f, 0f, 0f, 0.55f);

    /// <param name="order">화면이 겹칠 때의 순서 (공간 이동 버튼 50, 액자 편집 90, 생성 화면 100)</param>
    public static Canvas NewCanvas(string name, Transform parent, int order)
    {
        DogCreationUI.EnsureEventSystem();
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    public static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    /// <summary>노치와 둥근 모서리를 피한 영역</summary>
    public static RectTransform NewSafeArea(Transform parent)
    {
        var rt = NewUI("SafeArea", parent);
        rt.gameObject.AddComponent<SafeAreaFitter>();
        return rt;
    }

    /// <summary>부모 안의 비율 자리 (왼쪽 아래가 0,0)</summary>
    public static void Stretch(RectTransform rt, float x0 = 0f, float y0 = 0f, float x1 = 1f, float y1 = 1f)
    {
        rt.anchorMin = new Vector2(x0, y0);
        rt.anchorMax = new Vector2(x1, y1);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    /// <summary>가운데 아래에서 bottom만큼 올린 칸</summary>
    public static RectTransform NewBottomRow(string name, Transform parent, float bottom, Vector2 size)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, bottom);
        rt.sizeDelta = size;
        return rt;
    }

    public static Image AddImage(RectTransform rt, Color color, bool catchesTouch = false)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = catchesTouch;
        return image;
    }

    public static Text AddText(Transform parent, string s, int size, Color color, bool bold)
    {
        var rt = NewUI("Text", parent);
        Stretch(rt);
        var text = rt.gameObject.AddComponent<Text>();
        text.font = bold ? KoreanFonts.Bold : KoreanFonts.Regular;
        text.fontSize = size;
        text.text = s;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    /// <summary>rt를 버튼으로 만들고 글자를 돌려준다</summary>
    public static Text AddButton(RectTransform rt, string label, Action onClick)
    {
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = AddImage(rt, Primary, true);
        button.onClick.AddListener(() => onClick());
        var text = AddText(rt, label, 40, Color.white, true);
        text.gameObject.AddComponent<OneLineText>().MaxSize = 40;
        return text;
    }
}

/// <summary>붙은 칸을 화면의 안전 영역에 맞춘다 (폰을 돌려도 따라감)</summary>
public class SafeAreaFitter : MonoBehaviour
{
    Rect applied;

    void OnEnable() => LateUpdate();

    void LateUpdate()
    {
        var safe = Screen.safeArea;
        if (safe == applied || Screen.width <= 0 || Screen.height <= 0) return;
        applied = safe;
        UiKit.Stretch((RectTransform)transform, safe.xMin / Screen.width, safe.yMin / Screen.height, safe.xMax / Screen.width, safe.yMax / Screen.height);
    }
}
