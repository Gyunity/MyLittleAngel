// 추억의 장소: 사진을 고르는 화면. 사진이 없을 때는 화면을 덮고 안내하고, 고른 뒤에는 오른쪽 위의 작은 버튼만 남는다.
// 취소하거나 읽지 못하면 지금 화면을 그대로 둔다. 방으로 돌아가는 버튼은 SpaceSwitchButton이 늘 위에 보여 준다.
using System;
using MyLittleAngel.Creation;
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.UI;

public class PlacePhotoPicker : MonoBehaviour, IScreenBlocker
{
    /// <summary>사진을 읽음. 받은 쪽이 그림을 맡는다</summary>
    public event Action<Texture2D> Picked;

    const float MessageSeconds = 4f;   // 사진이 있을 때는 강아지를 계속 가리지 않게 안내를 지운다

    ScreenBlockers blockers;
    GameObject cover;
    RectTransform button, note;
    Text label, message;
    float saidAt;

    public bool IsFullScreen => cover.activeSelf;
    public bool Blocks(Vector2 screenPos) => RectTransformUtility.RectangleContainsScreenPoint(button, screenPos, null);

    void Awake()
    {
        var canvas = UiKit.NewCanvas("PlacePhotoPicker", transform, 40);   // 방으로 돌아가는 버튼(50)보다 아래
        var back = UiKit.NewUI("Cover", canvas.transform);
        UiKit.Stretch(back);
        UiKit.AddImage(back, UiKit.Paper, true);
        cover = back.gameObject;
        var title = UiKit.NewUI("Title", back);
        UiKit.Stretch(title, 0.05f, 0.56f, 0.95f, 0.64f);
        UiKit.AddText(title, CreationStrings.PlaceTitle, 56, UiKit.Ink, true);
        var guide = UiKit.NewUI("Guide", back);
        UiKit.Stretch(guide, 0.05f, 0.44f, 0.95f, 0.55f);
        UiKit.AddText(guide, CreationStrings.PlaceGuide, 36, UiKit.Muted, false);

        var safe = UiKit.NewSafeArea(canvas.transform);
        // 강아지를 데려오는 안내(아래에서 234~318) 위
        note = UiKit.NewBottomRow("Message", safe, 340f, new Vector2(902f, 84f));
        UiKit.AddImage(note, UiKit.Shade);
        message = UiKit.AddText(note, "", 34, Color.white, false);
        message.gameObject.AddComponent<OneLineText>().MaxSize = 34;
        button = UiKit.NewBottomRow("Pick", safe, 64f, new Vector2(440f, 120f));
        label = UiKit.AddButton(button, CreationStrings.FramePick, Pick);
        button.gameObject.SetActive(PhotoPicker.Available);
        Say(PhotoPicker.Available ? "" : CreationStrings.PlaceUnavailable);
    }

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
    }

    // 갤러리를 여는 동안 방으로 돌아갔으면 늦게 온 사진은 버린다
    public void Pick() => PhotoPicker.Pick(path =>
    {
        if (this != null) Use(path);
    });

    /// <param name="path">고른 사진. 취소했으면 null</param>
    public void Use(string path)
    {
        Say("");
        if (path == null) return;
        Texture2D photo;
        try { photo = PlacePhoto.Load(path, PlacePhoto.SideFor(Screen.width, Screen.height)); }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlacePhotoPicker] 고른 사진을 읽지 못했습니다: {e.Message}");
            Say(CreationStrings.FrameReadFailed);
            return;
        }
        cover.SetActive(false);
        label.text = CreationStrings.PlaceChange;
        // 가운데 아래는 강아지가 걷는 곳이라 방으로 가는 버튼 밑으로 옮긴다
        button.anchorMin = button.anchorMax = button.pivot = Vector2.one;
        button.anchoredPosition = new Vector2(-24f, -146f);
        button.sizeDelta = new Vector2(300f, 106f);
        Picked?.Invoke(photo);
    }

    void Update()
    {
        if (note.gameObject.activeSelf && !cover.activeSelf && Time.unscaledTime - saidAt > MessageSeconds) Say("");
    }

    void Say(string text)
    {
        saidAt = Time.unscaledTime;
        message.text = text;
        note.gameObject.SetActive(text.Length > 0);
    }
}
