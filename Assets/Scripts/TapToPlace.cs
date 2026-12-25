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

    // 아래 이동 값은 기본 크기 기준. 강아지 키를 바꾸면 dog.SizeRatio만큼 곱해서 써서
    // 큰 강아지는 더 빨리, 작은 강아지는 더 느리게 걸음 (걷기 애니메이션과 발 미끄러짐이 맞도록)
    [Header("Move (기본 크기 기준)")]
    [SerializeField] float moveSpeed = 0.3f;       // m/s
    [SerializeField] float turnSpeed = 360f;       // deg/s
    [SerializeField] float arriveDistance = 0.02f; // m
    [Tooltip("목표까지 이 거리 안에 들어오면 감속 시작")]
    [SerializeField] float slowDownDistance = 0.15f; // m
    [Tooltip("감속 구간 끝에서의 최소 속도 비율")]
    [SerializeField, Range(0.1f, 1f)] float minSpeedFactor = 0.3f;

    [Header("디버그")]
    [Tooltip("탭한 바닥 지점, 이전 탭과의 거리, 바닥에서 카메라까지 높이를 로그로 출력 (AR 크기 확인용)")]
    [SerializeField] bool logTaps = true;
    bool hasLastTap;
    Vector3 lastTap;

    [Header("Plane Look")]
    [SerializeField] Color planeFillColor = new(0.72f, 0.88f, 0.93f, 0.18f); // 연한 하늘색, 반투명
    [SerializeField] Color planeLineColor = new(1f, 1f, 1f, 0.35f);          // 흐린 흰색 테두리

    float SizeRatio => dog.SizeRatio;
    float ScaledMoveSpeed => moveSpeed * SizeRatio;
    float ScaledArriveDistance => arriveDistance * SizeRatio;
    float ScaledSlowDownDistance => slowDownDistance * SizeRatio;

    static readonly List<ARRaycastHit> hits = new();
    bool placed;
    bool moving;
    Vector3 target;
    Material planeMaterial;

    private void Awake()
    {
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
        moving = false;
        ShowPlanes();
        dogRoot.gameObject.SetActive(true);
    }

    private void OnDogLoaded()
    {
        if (!placed) dogRoot.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (placed) HidePlanes();
        if (moving) MoveTowardsTarget();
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
        if (!TryGetFloor(screenPos, out var pose)) return;

        if (logTaps) LogTap(pose.position);
        if (placed)
        {
            SetTarget(pose.position);
            return;
        }

        var toCamera = Camera.main.transform.position - pose.position;
        toCamera.y = 0f;
        var rotation = Quaternion.LookRotation(toCamera) * Quaternion.Euler(0f, yawOffset, 0f);

        dogRoot.SetPositionAndRotation(pose.position, rotation);
        dogRoot.gameObject.SetActive(true);
        placed = true;
    }

    private bool TryGetFloor(Vector2 screenPos, out Pose pose)
    {
#if UNITY_EDITOR
        if (EditorArStage.Active) return EditorArStage.TryGetFloor(screenPos, out pose);
#endif
        pose = default;
        if (!raycastManager.Raycast(screenPos, hits, TrackableType.PlaneWithinPolygon)) return false;
        pose = hits[0].pose;
        return true;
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

    private void SetTarget(Vector3 point)
    {
        // 처음 놓은 바닥 높이를 유지 (다른 평면을 눌러도 공중으로 걸어가지 않음)
        point.y = dogRoot.position.y;
        float arrive = ScaledArriveDistance;
        if ((point - dogRoot.position).sqrMagnitude <= arrive * arrive) return;

        target = point;
        moving = true;
        // 이동 중에 새로 터치해도 걷기 애니메이션이 확실히 재생되도록 매번 호출
        dog.PlayWalk();
    }

    private void MoveTowardsTarget()
    {
        var position = dogRoot.position;
        var toTarget = target - position;
        toTarget.y = 0f;

        float arrive = ScaledArriveDistance;
        if (toTarget.sqrMagnitude <= arrive * arrive)
        {
            dogRoot.position = target;
            moving = false;
            dog.StopWalk();
            return;
        }

        // 도착 직전에 서서히 감속하고, 걷기 애니메이션 속도도 같이 낮춤
        float speedFactor = Mathf.Lerp(minSpeedFactor, 1f,
            Mathf.Clamp01(toTarget.magnitude / Mathf.Max(ScaledSlowDownDistance, 0.0001f)));
        // 애니메이션 재생 속도는 크기와 무관 (이동 속도가 크기에 비례하므로 보폭과 맞음)
        dog.SetWalkSpeed(speedFactor);

        var lookRotation = Quaternion.LookRotation(toTarget) * Quaternion.Euler(0f, yawOffset, 0f);
        dogRoot.SetPositionAndRotation(
            Vector3.MoveTowards(position, target, ScaledMoveSpeed * speedFactor * Time.deltaTime),
            Quaternion.RotateTowards(dogRoot.rotation, lookRotation, turnSpeed * Time.deltaTime));
    }

    private void HidePlanes()
    {
        foreach(var plane in planeManager.trackables)
            if (plane.gameObject.activeSelf) plane.gameObject.SetActive(false);
    }

    private void ShowPlanes()
    {
        foreach (var plane in planeManager.trackables)
            if (!plane.gameObject.activeSelf) plane.gameObject.SetActive(true);
    }
}
