// "추억의 장소" 씬 전체를 잇는다: 사진 고르기 → 배경 → 그 앞에서 강아지가 서고 걷기, 바닥을 눌러 부르기, 방으로 돌아가기.
// 강아지와 사진 가운데 어느 쪽이 먼저 준비돼도 둘 다 있으면 시작한다.
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlaceSpace : MonoBehaviour
{
    [SerializeField] GlbRuntimeLoader dog;
    [Tooltip("강아지 자리. 사진과 강아지가 준비될 때까지는 바닥 아래에 둔다")]
    [SerializeField] Transform dogRoot;
    [SerializeField] Camera cam;
    [Tooltip("사진에 쓰는 URP Unlit 재질")]
    [SerializeField] Material photoMaterial;

    static readonly Vector3 HiddenPosition = new(0f, -10f, 0f);

    DogWander wander;
    PlaceBackdrop backdrop;
    PlacePhotoPicker picker;
    ScreenBlockers blockers;
    PlaceDraft draft;   // 사진을 고르기 전에는 null
    IFloor floor;       // 강아지가 나온 뒤에만 있다

    void Awake()
    {
        blockers = ScreenBlockers.FindOrCreate();
        wander = gameObject.AddComponent<DogWander>();
        backdrop = gameObject.AddComponent<PlaceBackdrop>();
        backdrop.Bind(cam, photoMaterial);
        picker = gameObject.AddComponent<PlacePhotoPicker>();
        picker.Picked += OnPhotoPicked;
        gameObject.AddComponent<SpaceSwitchButton>()
            .Bind(dog, CreationStrings.SpaceToRoom, SpaceNavigator.RoomScene, CreationStrings.RoomLoading);
        dogRoot.position = HiddenPosition;
        dog.LoadStarted += HideDog;
        dog.Loaded += ShowDog;
    }

    // 방과 같다 (나갈 때 SpaceNavigator가 되돌린다)
    void Start() => Application.targetFrameRate = 60;

    void OnDestroy()
    {
        dog.LoadStarted -= HideDog;
        dog.Loaded -= ShowDog;
    }

    void OnPhotoPicked(Texture2D photo)
    {
        draft = new PlaceDraft((float)photo.width / photo.height);
        backdrop.Show(photo, draft.Camera);
        ShowDog();
    }

    void HideDog()
    {
        floor = null;
        wander.End();
        dogRoot.SetPositionAndRotation(HiddenPosition, Quaternion.identity);
    }

    void ShowDog()
    {
        if (draft == null || !dog.IsLoaded) return;
        wander.End();
        dog.StopWalkNow();   // End만 부르면 걷던 강아지가 제자리에서 계속 걷는다

        var area = new PolygonWalkArea(draft.Camera.FloorPolygon(draft.Corners));
        draft.Camera.TryGetFloor(draft.Start, out var start);
        var toCamera = draft.Camera.Position - start;
        toCamera.y = 0f;
        dogRoot.SetPositionAndRotation(start, Quaternion.LookRotation(toCamera));
        wander.Begin(dogRoot, dog, area);
        dogRoot.position = area.Clamp(start, wander.Radius);
        floor = new PlaneFloor(cam, area);
    }

    void Update()
    {
        var pointer = Pointer.current;
        if (floor == null || pointer == null || !pointer.press.wasPressedThisFrame) return;
        var screenPos = pointer.position.ReadValue();
        if (!blockers.IsBlocked(screenPos) && floor.TryGetPoint(screenPos, out var pose)) wander.Call(pose.position);
    }
}
