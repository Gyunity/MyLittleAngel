using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public class TapToPlace : MonoBehaviour
{
    [SerializeField] ARRaycastManager raycastManager;
    [SerializeField] Transform dogRoot;
    [SerializeField] GlbRuntimeLoader dog;
    [SerializeField] float yawOffset;
    [SerializeField] ARPlaneManager planeManager;

    [Header("디버그")]
    [Tooltip("탭한 바닥 지점, 이전 탭과의 거리, 바닥에서 카메라까지 높이를 로그로 출력 (AR 크기 확인용)")]
    [SerializeField] bool logTaps = true;
    bool hasLastTap;
    Vector3 lastTap;

    [Header("Plane Look")]
    [SerializeField] Color planeFillColor = new(0.72f, 0.88f, 0.93f, 0.18f); // 연한 하늘색, 반투명
    [SerializeField] Color planeLineColor = new(1f, 1f, 1f, 0.35f);          // 흐린 흰색 테두리


    static readonly List<ARRaycastHit> hits = new();
    bool placed;
    bool replacing;      // 놓은 강아지를 그대로 둔 채 새 자리를 기다리는 중
    bool showPlanes = true;   // 놓기 전에는 켜짐, 놓으면 꺼짐. 그 사이에는 버튼으로 바꿀 수 있음
    DogWalker walker;
    FloorPlacementUI ui;
    SpaceSwitchButton toRoom;
    Material planeMaterial;

    public bool IsReady => dog.IsLoaded;
    /// <summary>다음 바닥 터치가 (걷기가 아니라) 강아지를 놓는 터치임</summary>
    public bool IsPlacing => !placed || replacing;
    public bool IsReplacing => replacing;
    public bool PlanesVisible => showPlanes;
    /// <summary>인식된 바닥이 하나라도 있음</summary>
    public bool HasFloor
    {
        get
        {
#if UNITY_EDITOR
            if (EditorArStage.Active) return true;
#endif
            return planeManager.trackables.count > 0;
        }
    }

    private void Awake()
    {
        ui = gameObject.AddComponent<FloorPlacementUI>();
        ui.Bind(this);
        toRoom = gameObject.AddComponent<SpaceSwitchButton>();
        toRoom.Bind(dog, MyLittleAngel.Creation.UI.CreationStrings.SpaceToRoom, SpaceNavigator.RoomScene);
        walker = new DogWalker(dogRoot, dog, yawOffset);
        dog.Loaded += OnDogLoaded;
        dog.LoadStarted += OnDogLoadStarted;
    }
    private void OnDestroy()
    {
        dog.Loaded -= OnDogLoaded;
        dog.LoadStarted -= OnDogLoadStarted;
        if (planeMaterial != null) Destroy(planeMaterial);
    }

    private void OnEnable()
    {
        planeManager.trackablesChanged.AddListener(OnPlanesChanged);
        foreach (var plane in planeManager.trackables) StylePlane(plane);
    }
    private void OnDisable()
    {
        planeManager.trackablesChanged.RemoveListener(OnPlanesChanged);
    }

    private void OnPlanesChanged(ARTrackablesChangedEventArgs<ARPlane> args)
    {
        foreach (var plane in args.added) StylePlane(plane);
    }

    private void StylePlane(ARPlane plane)
    {
        if (plane.TryGetComponent<MeshRenderer>(out var meshRenderer))
        {
            // 평면마다 머티리얼을 복제하지 않도록 하나를 만들어 공유
            if (planeMaterial == null)
            {
                planeMaterial = new Material(meshRenderer.sharedMaterial);
                var fill = planeFillColor;
                // DebugPlane 머티리얼은 Premultiply 블렌딩이라 RGB에 알파를 미리 곱해야 의도한 투명도가 나옴
                if (planeMaterial.HasProperty("_SrcBlend") &&
                    Mathf.Approximately(planeMaterial.GetFloat("_SrcBlend"), (float)UnityEngine.Rendering.BlendMode.One))
                {
                    fill.r *= fill.a; fill.g *= fill.a; fill.b *= fill.a;
                }
                if (planeMaterial.HasProperty("_BaseColor")) planeMaterial.SetColor("_BaseColor", fill);
                if (planeMaterial.HasProperty("_Color")) planeMaterial.SetColor("_Color", fill);
            }
            meshRenderer.sharedMaterial = planeMaterial;
        }
        if (plane.TryGetComponent<LineRenderer>(out var line))
        {
            line.startColor = planeLineColor;
            line.endColor = planeLineColor;
        }
    }

    // 다시 불러오기: 배치를 처음으로 돌린다. 첫 로드와 같은 조건(DogRoot 켜짐)에서 측정하도록 DogRoot를 잠깐 켠다
    // (꺼진 오브젝트에서는 anim.Sample이 자세를 바꾸지 않을 수 있음). Loaded에서 다시 숨긴다
    private void OnDogLoadStarted()
    {
        placed = false;
        replacing = false;
        walker.Forget();
        showPlanes = true;
        dogRoot.gameObject.SetActive(true);
    }

    private void OnDogLoaded()
    {
        if (!placed) dogRoot.gameObject.SetActive(false);
    }

    /// <summary>강아지 옮기기: 강아지는 그대로 두고 다음 바닥 터치로 옮긴다.
    /// 모델을 다시 불러오지 않으므로 크기, 꾸미기 값(저장 안 한 값도), 꼬리 안 닿음 한계가 그대로다</summary>
    public void BeginReplace()
    {
        if (!placed || replacing) return;
        walker.Stop();
        replacing = true;
        showPlanes = true;
    }

    public void CancelReplace()
    {
        if (!replacing) return;
        replacing = false;
        showPlanes = false;
    }

    public void SetPlanesVisible(bool visible) => showPlanes = visible;

    /// <summary>잘못 잡힌 바닥을 모두 버리고 처음부터 찾는다. AR 원점이 바뀌어 강아지의 지금 자리는 뜻이 없어지므로
    /// 숨겼다가 새 바닥을 누르면 놓는다 (모델은 그대로)</summary>
    public void RescanFloor()
    {
        if (!dog.IsLoaded) return;
        placed = false;
        replacing = false;
        walker.Forget();
        showPlanes = true;
        hasLastTap = false;
        dog.StopWalkNow();
        dogRoot.gameObject.SetActive(false);
#if UNITY_EDITOR
        if (EditorArStage.Active) return;
#endif
        var session = FindAnyObjectByType<ARSession>();
        if (session != null) session.Reset();
        else Debug.LogWarning("[TapToPlace] ARSession이 없어 바닥을 새로 찾지 못했습니다");
    }

    private void Update()
    {
        ApplyPlaneVisibility();
        walker.Tick();
        if (!dog.IsLoaded) return;
        var pointer = Pointer.current;
        if (pointer == null || !pointer.press.wasPressedThisFrame) return;
        var screenPos = pointer.position.ReadValue();
        // 그림자 조절 패널을 누른 건 바닥 터치로 처리하지 않음
        if (DogGroundShadow.IsPointerOverTuningPanel(screenPos)) return;
        if (DogModelSwitcher.IsPointerOverPanel(screenPos)) return;
        if (DogAdjustPanel.IsPointerOverPanel(screenPos)) return;
        // 생성 화면(열려 있으면 화면 전체, 닫혀 있으면 '내 강아지 만들기' 버튼)을 누른 것도 바닥 터치가 아님
        if (MyLittleAngel.Creation.UI.DogCreationUI.IsPointerOverUI(screenPos)) return;
        if (ui.IsPointerOver(screenPos) || toRoom.IsPointerOver(screenPos)) return;
        if (!TryGetFloor(screenPos, out var pose)) return;

        if (logTaps) LogTap(pose.position);
        if (!IsPlacing)
        {
            walker.WalkTo(pose.position);
            return;
        }

        var toCamera = Camera.main.transform.position - pose.position;
        toCamera.y = 0f;
        var rotation = Quaternion.LookRotation(toCamera) * Quaternion.Euler(0f, yawOffset, 0f);

        dogRoot.SetPositionAndRotation(pose.position, rotation);
        dogRoot.gameObject.SetActive(true);
        placed = true;
        replacing = false;
        showPlanes = false;
    }

    private bool TryGetFloor(Vector2 screenPos, out Pose pose)
    {
#if UNITY_EDITOR
        if (EditorArStage.Active) return EditorArStage.TryGetFloor(screenPos, out pose);
#endif
        pose = default;
        if (!raycastManager.Raycast(screenPos, hits, TrackableType.PlaneWithinPolygon)) return false;
        foreach (var hit in hits)
        {
            // 천장이나 책상 아랫면, 이미 다른 바닥에 합쳐진 바닥은 건너뜀
            if (hit.trackable is ARPlane plane &&
                (plane.subsumedBy != null || plane.alignment == PlaneAlignment.HorizontalDown)) continue;
            pose = hit.pose;
            return true;
        }
        return false;
    }

    // AR 크기 확인: 바닥에 실제 거리를 아는 두 점을 차례로 탭하면 AR이 잰 거리가 나온다
    private void LogTap(Vector3 point)
    {
        float cameraHeight = Camera.main.transform.position.y - point.y;
        string distance = "";
        if (hasLastTap)
        {
            var d = point - lastTap;
            float horizontal = new Vector2(d.x, d.z).magnitude;
            distance = $", 이전 탭과 거리 {d.magnitude * 100f:0.0}cm (수평 {horizontal * 100f:0.0}cm, 높이차 {d.y * 100f:+0.0;-0.0}cm)";
        }
        Debug.Log($"[TapToPlace] 탭 지점 ({point.x:0.000}, {point.y:0.000}, {point.z:0.000}), " +
                  $"바닥에서 카메라까지 {cameraHeight * 100f:0}cm{distance}");
        lastTap = point;
        hasLastTap = true;
    }

    // 놓은 뒤에 새로 찾은 바닥도 따르도록 매 프레임 맞춘다. 꺼 두어도 바닥 인식과 터치는 계속된다
    private void ApplyPlaneVisibility()
    {
#if UNITY_EDITOR
        if (EditorArStage.Active) EditorArStage.SetAreaVisible(showPlanes);
#endif
        foreach (var plane in planeManager.trackables)
            if (plane.gameObject.activeSelf != showPlanes) plane.gameObject.SetActive(showPlanes);
    }
}
