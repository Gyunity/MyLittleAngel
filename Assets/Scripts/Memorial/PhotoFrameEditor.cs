// 29일차: 방의 액자를 누르면 열리는 화면. 사진 고르기, 만들 때 쓴 사진으로 되돌리기, 90도 돌리기, 자르기.
// "걸기"를 눌러야 저장된다 (고른 사진 복사 + memorial.json). 취소하면 아무것도 바뀌지 않는다.
using System;
using System.IO;
using MyLittleAngel.Creation;
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class PhotoFrameEditor : MonoBehaviour, IScreenBlocker
{
    static readonly Color Bg = new(0.97f, 0.96f, 0.94f, 1f);
    static readonly Color Ink = new(0.16f, 0.15f, 0.14f, 1f);
    static readonly Color Muted = new(0.45f, 0.43f, 0.41f, 1f);
    static readonly Color Primary = new(0.93f, 0.55f, 0.36f, 1f);
    static readonly Color Secondary = new(0.87f, 0.85f, 0.82f, 1f);
    static readonly Color Shade = new(0f, 0f, 0f, 0.55f);

    /// <summary>열려 있음 (화면 전체를 덮음)</summary>
    public bool IsFullScreen => item != null;

    ScreenBlockers blockers;
    GameObject canvas;
    RectTransform safeRoot, area, picture, photo, cropBox;
    readonly RectTransform[] shades = new RectTransform[4];
    RawImage raw;
    Text message;
    Button original, turn, whole, save;
    Rect appliedSafe;
    Vector2 shownArea;

    MemorialItem item;
    MemorialData data;
    string modelPath;
    Action saved;
    byte[] picked;       // 새로 고른 사진 (아직 저장 전). null이면 file을 씀
    string file;
    int rotation;
    Rect crop;
    Texture2D texture;

    public int Rotation => rotation;
    public Rect Crop => crop;
    public RectTransform Picture => picture;

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
    }

    /// <param name="onSaved">저장한 뒤 (방을 다시 그림)</param>
    public void Open(MemorialItem photoItem, MemorialData memorial, string model, Action onSaved)
    {
        if (canvas == null) Build();
        item = photoItem;
        data = memorial;
        modelPath = model;
        saved = onSaved;
        canvas.SetActive(true);
        Show(null, item.File, FramePhoto.Rotation(item), FramePhoto.Crop(item));
    }

    public void Close()
    {
        if (item == null) return;
        item = null;
        picked = null;
        ClearTexture();
        canvas.SetActive(false);
    }

    public void PickPhoto() => PhotoPicker.Pick(path =>
    {
        if (path != null && item != null) UsePhoto(path);
    });

    /// <summary>고른 사진을 바로 세우고 줄여서 보여 준다. 저장은 Save에서</summary>
    public void UsePhoto(string path)
    {
        try { Show(PhotoPreprocessor.FromFile(path).Jpeg, null, 0, new Rect(0f, 0f, 1f, 1f)); }
        catch (Exception e)
        {
            Debug.LogWarning($"[PhotoFrameEditor] 고른 사진을 읽지 못했습니다: {e.Message}");
            message.text = CreationStrings.FrameReadFailed;
        }
    }

    public void UseOriginal() => Show(null, MemorialData.CreationPhoto(modelPath), 0, new Rect(0f, 0f, 1f, 1f));

    public void Turn()
    {
        rotation = (rotation + 90) % 360;
        crop = FramePhoto.TurnCrop(crop);
        Refresh();
    }

    public void SetCrop(Rect value)
    {
        crop = value;
        PlaceCrop();
    }

    public bool Save()
    {
        var before = (item.File, item.Rotate, item.Crop);
        try
        {
            if (picked != null) item.File = FramePhoto.Write(data.Dir, picked);
            else item.File = file;
            FramePhoto.SetEdit(item, rotation, crop);
            data.Save(modelPath);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            (item.File, item.Rotate, item.Crop) = before;
            message.text = CreationStrings.FrameSaveFailed;
            return false;
        }
        var done = saved;
        Close();
        done?.Invoke();
        return true;
    }

    void Show(byte[] bytes, string savedFile, int turned, Rect cut)
    {
        ClearTexture();
        picked = bytes;
        file = savedFile;
        rotation = turned;
        crop = cut;
        message.text = "";
        try
        {
            bytes ??= string.IsNullOrEmpty(file) ? null : File.ReadAllBytes(Path.Combine(data.Dir, file));
            if (bytes != null)
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                if (!texture.LoadImage(bytes, true)) ClearTexture();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PhotoFrameEditor] 사진을 읽지 못했습니다: {e.Message}");
            ClearTexture();
        }
        if (texture == null) message.text = bytes == null ? CreationStrings.FrameEmpty : CreationStrings.FrameReadFailed;
        raw.texture = texture;
        picture.gameObject.SetActive(texture != null);
        turn.interactable = whole.interactable = save.interactable = texture != null;
        original.interactable = MemorialData.CreationPhoto(modelPath) != null;
        Refresh();
    }

    void ClearTexture()
    {
        if (texture != null) Destroy(texture);
        texture = null;
    }

    void OnDestroy() => ClearTexture();

    void Update()
    {
        if (item == null) return;
        var keyboard = Keyboard.current;   // 안드로이드 뒤로 가기도 Esc로 들어온다
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) Close();
    }

    void LateUpdate()
    {
        if (item == null) return;
        var safe = Screen.safeArea;
        if (safe != appliedSafe && Screen.width > 0 && Screen.height > 0)
        {
            appliedSafe = safe;
            safeRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            safeRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        }
        if (area.rect.size != shownArea) Refresh();
    }

    // 돌린 사진을 칸 안에 비율대로 맞춘다
    void Refresh()
    {
        shownArea = area.rect.size;
        if (texture == null) return;
        bool side = rotation % 180 != 0;
        var size = side ? new Vector2(texture.height, texture.width) : new Vector2(texture.width, texture.height);
        size *= Mathf.Min(shownArea.x / size.x, shownArea.y / size.y);
        picture.sizeDelta = size;
        photo.sizeDelta = side ? new Vector2(size.y, size.x) : size;
        photo.localRotation = Quaternion.Euler(0f, 0f, -rotation);
        PlaceCrop();
    }

    void PlaceCrop()
    {
        var c = crop;
        SetAnchors(cropBox, c.xMin, c.yMin, c.xMax, c.yMax);
        SetAnchors(shades[0], 0f, 0f, 1f, c.yMin);
        SetAnchors(shades[1], 0f, c.yMax, 1f, 1f);
        SetAnchors(shades[2], 0f, c.yMin, c.xMin, c.yMax);
        SetAnchors(shades[3], c.xMax, c.yMin, 1f, c.yMax);
    }

    // 왼쪽 위가 원점인 비율 → 앵커
    static void SetAnchors(RectTransform rt, float x0, float y0, float x1, float y1)
    {
        rt.anchorMin = new Vector2(x0, 1f - y1);
        rt.anchorMax = new Vector2(x1, 1f - y0);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    // ---------- 화면 만들기 ----------

    void Build()
    {
        DogCreationUI.EnsureEventSystem();
        canvas = new GameObject("PhotoFrameEditor", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas.transform.SetParent(transform, false);
        var c = canvas.GetComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 90;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;

        var bg = NewUI("Bg", canvas.transform);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = Bg;
        safeRoot = NewUI("SafeArea", canvas.transform);
        Stretch(safeRoot);

        AddText(TopRow(48, 80), CreationStrings.FrameTitle, 56, Ink, true);
        AddText(TopRow(136, 60), CreationStrings.FrameGuide, 32, Muted, false);

        area = NewUI("Area", safeRoot);
        Stretch(area);
        area.offsetMin = new Vector2(70f, 560f);
        area.offsetMax = new Vector2(-70f, -250f);
        BuildPicture();

        var note = NewUI("Message", safeRoot);
        note.anchorMin = Vector2.zero;
        note.anchorMax = new Vector2(1f, 0f);
        note.offsetMin = new Vector2(48f, 470f);
        note.offsetMax = new Vector2(-48f, 540f);
        message = AddText(note, "", 34, Muted, false);

        bool canPick = PhotoPicker.Available;
        if (canPick) AddButton(320, 0f, 0.5f, CreationStrings.FramePick, PickPhoto);
        original = AddButton(320, canPick ? 0.5f : 0f, 1f, CreationStrings.FrameOriginal, UseOriginal);
        turn = AddButton(180, 0f, 0.5f, CreationStrings.FrameTurn, Turn);
        whole = AddButton(180, 0.5f, 1f, CreationStrings.FrameWhole, () => SetCrop(new Rect(0f, 0f, 1f, 1f)));
        AddButton(40, 0f, 0.5f, CreationStrings.FloorCancel, Close);
        save = AddButton(40, 0.5f, 1f, CreationStrings.FrameSave, () => Save(), true);
    }

    void BuildPicture()
    {
        picture = NewUI("Picture", area);
        photo = NewUI("Photo", picture);
        raw = photo.gameObject.AddComponent<RawImage>();
        raw.raycastTarget = false;
        for (int i = 0; i < 4; i++)
        {
            shades[i] = NewUI("Shade", picture);
            AddImage(shades[i], Shade);
        }
        cropBox = NewUI("Crop", picture);
        for (int i = 0; i < 4; i++)
        {
            // 테두리 네 줄
            var line = NewUI("Line", cropBox);
            bool horizontal = i < 2;
            float at = i % 2;
            line.anchorMin = horizontal ? new Vector2(0f, at) : new Vector2(at, 0f);
            line.anchorMax = horizontal ? new Vector2(1f, at) : new Vector2(at, 1f);
            line.sizeDelta = horizontal ? new Vector2(0f, 5f) : new Vector2(5f, 0f);
            AddImage(line, Color.white);
        }
        for (int i = 0; i < 4; i++)
        {
            // 모서리 손잡이
            var knob = NewUI("Knob", cropBox);
            knob.anchorMin = knob.anchorMax = new Vector2(i % 2, i / 2);
            knob.sizeDelta = new Vector2(44f, 44f);
            AddImage(knob, Primary);
        }
        // 사진 가장자리의 손잡이도 잡히도록 사진보다 넓게 받는다
        var touch = NewUI("Touch", picture);
        Stretch(touch);
        touch.offsetMin = new Vector2(-60f, -60f);
        touch.offsetMax = new Vector2(60f, 60f);
        touch.gameObject.AddComponent<Image>().color = Color.clear;
        touch.gameObject.AddComponent<PhotoCropDrag>().Editor = this;
    }

    RectTransform TopRow(float top, float height)
    {
        var rt = NewUI("Row", safeRoot);
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(48f, -top - height);
        rt.offsetMax = new Vector2(-48f, -top);
        return rt;
    }

    Button AddButton(float bottom, float x0, float x1, string label, Action onClick, bool primary = false)
    {
        var rt = NewUI("Button", safeRoot);
        rt.anchorMin = new Vector2(x0, 0f);
        rt.anchorMax = new Vector2(x1, 0f);
        rt.offsetMin = new Vector2(x0 == 0f ? 48f : 12f, bottom);
        rt.offsetMax = new Vector2(x1 == 1f ? -48f : -12f, bottom + 120f);
        var image = rt.gameObject.AddComponent<Image>();
        image.color = primary ? Primary : Secondary;
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => onClick());
        AddText(rt, label, 40, primary ? Color.white : Ink, true).gameObject.AddComponent<OneLineText>().MaxSize = 40;
        return button;
    }

    static void AddImage(RectTransform rt, Color color)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
    }

    static Text AddText(Transform parent, string s, int size, Color color, bool bold)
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

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}

/// <summary>자르기 상자 끌기: 모서리를 끌면 크기, 안쪽을 끌면 자리가 바뀐다</summary>
public class PhotoCropDrag : MonoBehaviour, IPointerDownHandler, IDragHandler
{
    const float Reach = 90f;
    public PhotoFrameEditor Editor;

    int corner = -1;
    Rect start;
    Vector2 from;

    public void OnPointerDown(PointerEventData e)
    {
        start = Editor.Crop;
        from = ToPhoto(e.position);
        corner = Grab(from);
    }

    public void OnDrag(PointerEventData e)
    {
        if (corner >= 0) Editor.SetCrop(FramePhoto.DragCrop(start, corner, ToPhoto(e.position) - from));
    }

    int Grab(Vector2 p)
    {
        var size = Editor.Picture.rect.size;
        bool inside = start.Contains(p);
        // 상자가 작을 때도 안쪽을 잡아 옮길 수 있게 안에서는 모서리 범위를 줄인다
        float reach = inside ? Mathf.Min(Reach, 0.35f * Mathf.Min(start.width * size.x, start.height * size.y)) : Reach;
        int best = -1;
        for (int i = 0; i < 4; i++)
        {
            var c = new Vector2(i % 2 == 0 ? start.xMin : start.xMax, i < 2 ? start.yMin : start.yMax);
            float d = Vector2.Scale(p - c, size).magnitude;
            if (d > reach) continue;
            reach = d;
            best = i;
        }
        return best >= 0 ? best : inside ? 4 : -1;
    }

    Vector2 ToPhoto(Vector2 screen)
    {
        var rt = Editor.Picture;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, null, out var p);
        return new Vector2((p.x - rt.rect.xMin) / rt.rect.width, (rt.rect.yMax - p.y) / rt.rect.height);
    }
}
