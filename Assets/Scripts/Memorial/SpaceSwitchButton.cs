// 28일차: 오른쪽 위의 공간 이동 버튼 ("우리 아이 방" / "AR로 보기" / "추억의 장소"). AR에서는 TapToPlace, 방에서는 MemorialSpace, 장소에서는 PlaceSpace가 붙인다.
// 왼쪽 위는 개발용 Model/Adjust 패널 자리. 생성 화면(sortingOrder 100)이 열리면 그 아래에 가려진다.
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.UI;

public class SpaceSwitchButton : MonoBehaviour, IScreenBlocker
{
    static readonly Color ButtonColor = new(0.97f, 0.96f, 0.94f, 0.92f);
    static readonly Color Ink = new(0.16f, 0.15f, 0.14f, 1f);
    static readonly Color HintColor = new(0f, 0f, 0f, 0.55f);
    const float HintDelay = 0.3f;   // 금방 끝나면 안내가 번쩍이고 사라지므로 이만큼 지나도 안 끝났을 때만

    GlbRuntimeLoader dog;
    RectTransform safeRoot, buttonRect, hint;
    Button button;
    float waited;   // 강아지 없이 불러오는 중인 시간
    Rect appliedSafe;
    ScreenBlockers blockers;

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
    }

    /// <param name="loadingHint">강아지를 불러오느라 화면에 없는 동안 가운데 아래에 보일 안내 (잠깐이면 안 보임). 없으면 null</param>
    /// <param name="row">위에서 몇 번째 줄 (버튼이 둘 이상일 때)</param>
    public void Bind(GlbRuntimeLoader loader, string label, string scene, string loadingHint = null, int row = 0)
    {
        dog = loader;
        DogCreationUI.EnsureEventSystem();

        var go = new GameObject("SpaceSwitchCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
        safeRoot = NewUI("SafeArea", go.transform);

        buttonRect = NewUI("Button", safeRoot);
        buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = Vector2.one;
        buttonRect.anchoredPosition = new Vector2(-24f, -24f - row * 122f);
        buttonRect.sizeDelta = new Vector2(300f, 106f);
        var image = buttonRect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        button = buttonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => SpaceNavigator.Go(scene, dog));
        AddText(buttonRect, label, Ink, 38);

        if (loadingHint != null)
        {
            hint = NewUI("Hint", safeRoot);
            hint.anchorMin = hint.anchorMax = hint.pivot = new Vector2(0.5f, 0f);
            hint.anchoredPosition = new Vector2(0f, 234f);
            hint.sizeDelta = new Vector2(902f, 84f);
            var bg = hint.gameObject.AddComponent<Image>();
            bg.color = HintColor;
            bg.raycastTarget = false;
            AddText(hint, loadingHint, Color.white, 36);
        }
        Refresh();
    }

    /// <summary>버튼 위를 누름 (바닥 터치로 처리하지 않음). Bind 전에는 버튼이 아직 없다</summary>
    public bool Blocks(Vector2 screenPos) => buttonRect != null && RectTransformUtility.RectangleContainsScreenPoint(buttonRect, screenPos, null);

    void LateUpdate() => Refresh();

    void Refresh()
    {
        button.interactable = dog.IsLoaded && SpaceNavigator.CanGo(dog);
        // 모델을 읽느라 멈춘 프레임 하나로 바로 켜지지 않게 한 프레임은 0.1초까지만 센다
        waited = dog.IsLoading && !dog.IsLoaded ? waited + Mathf.Min(Time.unscaledDeltaTime, 0.1f) : 0f;
        if (hint != null) hint.gameObject.SetActive(waited >= HintDelay);

        var safe = Screen.safeArea;
        if (safe == appliedSafe || Screen.width <= 0 || Screen.height <= 0) return;
        appliedSafe = safe;
        safeRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
        safeRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        safeRoot.offsetMin = safeRoot.offsetMax = Vector2.zero;
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void AddText(Transform parent, string label, Color color, int size)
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
    }
}