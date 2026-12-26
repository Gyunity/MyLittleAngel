// 28일차: "우리 아이 방" 씬 전체를 잇는다: 방 만들기 → 강아지 불러오기(GlbRuntimeLoader가 SelectedDog으로) → 돌아다니기, 카메라, AR로 돌아가기.
using MyLittleAngel.Creation.UI;
using UnityEngine;

public class MemorialSpace : MonoBehaviour
{
    [SerializeField] GlbRuntimeLoader dog;
    [Tooltip("강아지 자리. 불러와 크기를 맞출 때까지는 바닥 아래에 둔다")]
    [SerializeField] Transform dogRoot;
    [SerializeField] MemorialRoom room;
    [SerializeField] OrbitCamera orbit;

    static readonly Vector3 HiddenPosition = new(0f, -10f, 0f);

    Camera cam;
    DogWander wander;
    SpaceSwitchButton toAr;
    PhotoFrameEditor frameEditor;
    MemorialData data;

    void Awake()
    {
        cam = orbit.GetComponent<Camera>();
        wander = gameObject.AddComponent<DogWander>();
        toAr = gameObject.AddComponent<SpaceSwitchButton>();
        toAr.Bind(dog, CreationStrings.SpaceToAr, SpaceNavigator.ArScene, CreationStrings.RoomLoading);
        frameEditor = gameObject.AddComponent<PhotoFrameEditor>();
        room.Build(RoomTheme.Get(RoomTheme.DefaultId), cam);
        dogRoot.position = HiddenPosition;
        dog.LoadStarted += OnDogLoadStarted;
        dog.Loaded += OnDogLoaded;
        orbit.IsBlocked = IsOverUI;
        orbit.Tapped += OnTapped;
    }

    // 안드로이드 기본값은 30프레임. AR로 돌아갈 때 SpaceNavigator가 되돌린다
    void Start() => Application.targetFrameRate = 60;

    void OnDestroy()
    {
        dog.LoadStarted -= OnDogLoadStarted;
        dog.Loaded -= OnDogLoaded;
    }

    void OnDogLoadStarted()
    {
        frameEditor.Close();
        data = null;
        wander.End();
        dogRoot.SetPositionAndRotation(HiddenPosition, Quaternion.identity);
    }

    void OnDogLoaded()
    {
        data = MemorialData.Load(dog.LoadedPath);
        var theme = RoomTheme.Get(data.Theme);
        if (theme != room.Theme) room.Build(theme, cam);
        room.PlaceItems(data);

        dogRoot.SetPositionAndRotation(Vector3.zero, Quaternion.LookRotation(Vector3.back));   // 카메라 쪽을 봄
        wander.Begin(dogRoot, dog, room.Area);
        float height = dogRoot.InverseTransformVector(dog.transform.TransformVector(dog.LocalBounds.size)).y;
        orbit.Follow(dogRoot, Mathf.Abs(height), wander.Radius);
    }

    void OnTapped(Vector2 screenPos)
    {
        var ray = cam.ScreenPointToRay(screenPos);
        // 벽의 액자를 누르면 사진 바꾸기 (강아지가 가리고 있으면 아님)
        if (data != null && !IsDogHit(ray) && room.PhotoAt(ray) is { } photo)
        {
            frameEditor.Open(photo, data, dog.LoadedPath, () => room.PlaceItems(data));
            return;
        }
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance)) return;
        var point = ray.GetPoint(distance);
        if (room.Area.Contains(point)) wander.Call(point);   // 벽이나 방 밖을 누르면 무시
    }

    bool IsDogHit(Ray ray)
    {
        var t = dog.transform;
        return dog.LocalBounds.IntersectRay(new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformVector(ray.direction)));
    }

    bool IsOverUI(Vector2 screenPos) =>
        PhotoFrameEditor.IsOpen || toAr.IsPointerOver(screenPos) || DogAdjustPanel.IsPointerOverPanel(screenPos) || DogModelSwitcher.IsPointerOverPanel(screenPos);
}