// 28일차: AR 바닥 버튼 (강아지 옮기기 / 취소, 바닥 새로 찾기, 바닥 영역 켜기·끄기)와 안내 한 줄.
// TapToPlace가 붙이고 상태를 갖는다. 여기서는 보여 주고 누른 것만 전한다 (씬 수정 없음).
// 생성 화면(sortingOrder 100)이 열리면 그 아래에 가려진다.
using System;
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.UI;

public class FloorPlacementUI : MonoBehaviour, IScreenBlocker
{
    // 1080 기준 좌표. '내 강아지 만들기' 버튼(아래에서 80~210) 바로 위
    const float RowBottom = 234f, RowHeight = 110f, ButtonWidth = 290f, Gap = 16f, HintHeight = 84f;
    static readonly Color ButtonColor = new(0.97f, 0.96f, 0.94f, 0.92f);
    static readonly Color Ink = new(0.16f, 0.15f, 0.14f, 1f);
    static readonly Color HintColor = new(0f, 0f, 0f, 0.55f);

    TapToPlace place;
    RectTransform safeRoot, hint;
    Text hintText, replaceLabel, areaLabel;
    RectTransform replaceButton, rescanButton, areaButton;
    Rect appliedSafe;
    ScreenBlockers blockers;

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
    }

    public void Bind(TapToPlace owner)
    {
        place = owner;
        DogCreationUI.EnsureEventSystem();
        Build();
        Refresh();
    }

    /// <summary>버튼 위를 누름 (바닥 터치로 처리하지 않음). Bind 전에는 버튼이 아직 없다</summary>
    public bool Blocks(Vector2 screenPos)
    {
        foreach (var b in new[] { replaceButton, rescanButton, areaButton })
            if (b != null && b.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(b, screenPos, null)) return true;
        return false;
    }

    void LateUpdate() => Refresh();

    void Refresh()
    {
        ApplySafeArea();
        bool ready = place.IsReady;
        safeRoot.gameObject.SetActive(ready);
        if (!ready) return;

        bool placing = place.IsPlacing;
        hint.gameObject.SetActive(placing);
        hintText.text = !place.HasFloor ? CreationStrings.FloorSearching
            : place.IsReplacing ? CreationStrings.FloorTapToMove : CreationStrings.FloorTapToPlace;
        // 처음 놓기 전에는 취소할 자리가 없다
        replaceButton.gameObject.SetActive(!placing || place.IsReplacing);
        replaceLabel.text = placing ? CreationStrings.FloorCancel : CreationStrings.FloorReplace;
        rescanButton.gameObject.SetActive(placing);
        areaLabel.text = place.PlanesVisible ? CreationStrings.FloorHideArea : CreationStrings.FloorShowArea;
    }

    void ApplySafeArea()
    {
        var safe = Screen.safeArea;
        if (safe == appliedSafe || Screen.width <= 0 || Screen.height <= 0) return;
        appliedSafe = safe;
        safeRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        safeRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        safeRoot.offsetMin = safeRoot.offsetMax = Vector2.zero;
    }

    void Build()
    {
        var go = new GameObject("FloorPlacementCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
        safeRoot = NewUI("SafeArea", go.transform);

        var row = NewUI("Buttons", safeRoot);
        PlaceAtBottom(row, RowBottom, new Vector2(ButtonWidth * 3f + Gap * 2f, RowHeight));
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = Gap;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        (replaceButton, replaceLabel) = AddButton(row, () =>
        {
            if (place.IsReplacing) place.CancelReplace();
            else place.BeginReplace();
        });
        (rescanButton, _) = AddButton(row, place.RescanFloor, CreationStrings.FloorRescan);
        (areaButton, areaLabel) = AddButton(row, () => place.SetPlanesVisible(!place.PlanesVisible));

        hint = NewUI("Hint", safeRoot);
        PlaceAtBottom(hint, RowBottom + RowHeight + Gap, new Vector2(ButtonWidth * 3f + Gap * 2f, HintHeight));
        var bg = hint.gameObject.AddComponent<Image>();
        bg.color = HintColor;
        bg.raycastTarget = false;
        hintText = AddText(hint, "", Color.white, 36);
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void PlaceAtBottom(RectTransform rt, float bottom, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
        rt.sizeDelta = size;
        rt.anchoredPosition = new Vector2(0f, bottom);
    }

    static (RectTransform, Text) AddButton(Transform parent, Action onClick, string label = "")
    {
        var rt = NewUI("Button", parent);
        rt.sizeDelta = new Vector2(ButtonWidth, RowHeight);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => onClick());
        return (rt, AddText(rt, label, Ink, 38));
    }

    static Text AddText(Transform parent, string label, Color color, int size)
    {
        var rt = NewUI("Text", parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var text = rt.gameObject.AddComponent<Text>();
        text.font = KoreanFonts.Bold;
        text.fontSize = size;
        text.text = label;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        rt.gameObject.AddComponent<OneLineText>().MaxSize = size;
        return text;
    }
}