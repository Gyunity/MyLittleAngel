// 27일차: 에디터 Play용 대체 화면. AR이 없을 때(XR 로더 없음) 단색 배경 + 바닥판을 보여 주고, 마우스 클릭을 바닥 터치로 쓴다.
// 에디터 Play는 PC로 돌아서 Android에만 켜 둔 ARCore가 없다 → 카메라 영상도 바닥도 없어 검은 화면이 된다.
// 파일 전체가 UNITY_EDITOR 안이라 폰 빌드에는 들어가지 않는다. XR Simulation을 켜면 로더가 생기므로 스스로 빠진다.
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

public class EditorArStage : MonoBehaviour
{
    static readonly Color Background = new(0.78f, 0.84f, 0.88f);
    static readonly Color Floor = new(0.62f, 0.58f, 0.53f);
    static readonly Color Step = new(0.70f, 0.66f, 0.60f);
    static readonly Color Area = new(0.72f, 0.88f, 0.93f, 0.35f);   // 폰의 바닥 영역 표시와 비슷한 연한 하늘색
    const float FloorSize = 6f;   // m
    // 강아지 옮기기 시험용: 높이가 다른 두 번째 바닥 (강아지 자리 뒤쪽의 단)
    const float StepHeight = 0.25f;
    static readonly Rect FloorRect = new(-FloorSize / 2f, -FloorSize / 2f, FloorSize, FloorSize);
    static readonly Rect StepRect = new(-0.7f, 1f, 1.4f, 0.9f);     // x, z

    static EditorArStage instance;
    Camera cam;
    Material floorMaterial, stepMaterial, areaMaterial;
    GameObject areas;

    /// <summary>대체 화면을 쓰는 중</summary>
    public static bool Active => instance != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        // 방에 갔다가 AR 씬으로 돌아왔을 때도 만든다 (이 속성은 첫 씬에서만 불림)
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Create();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Create();

    static void Create()
    {
        if (Active) return;
        // AR을 쓰는 씬(TapToPlace가 있음)에서, 켜진 AR 로더가 없을 때만
        if (FindAnyObjectByType<TapToPlace>() == null || LoaderUtility.GetActiveLoader() != null) return;
        new GameObject("EditorArStage (에디터 전용)").AddComponent<EditorArStage>();
    }

    void Awake()
    {
        instance = this;

        // AR 카메라는 위치 추적이 없으면 바닥 높이 원점에 남으므로 끄고, 사람 눈높이쯤에서 내려다보는 카메라를 따로 쓴다
        var arCamera = Camera.main;
        if (arCamera != null) arCamera.enabled = false;
        var camGo = new GameObject("EditorArCamera") { tag = "MainCamera" };
        camGo.transform.SetParent(transform, false);
        camGo.transform.position = new Vector3(0f, 1.1f, -2.1f);
        camGo.transform.LookAt(new Vector3(0f, 0.15f, 0f));
        cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Background;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 30f;

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "EditorFloor";
        Destroy(floor.GetComponent<Collider>());
        floor.transform.SetParent(transform, false);
        // 발 그림자(바닥 +1mm)와 겹쳐 깜빡이지 않도록 살짝 아래
        floor.transform.position = new Vector3(0f, -0.003f, 0f);
        floor.transform.localScale = Vector3.one * (FloorSize / 10f);   // 기본 Plane은 10m
        var r = floor.GetComponent<MeshRenderer>();
        floorMaterial = new Material(GraphicsSettings.currentRenderPipeline.defaultMaterial) { color = Floor };
        floorMaterial.SetFloat("_Smoothness", 0f);
        // 폰에서도 바닥에는 DogGroundShadow만 보인다 (URP는 Renderer.receiveShadows가 아니라 재질 키워드를 봄)
        floorMaterial.SetFloat("_ReceiveShadows", 0f);
        floorMaterial.EnableKeyword("_RECEIVE_SHADOWS_OFF");
        r.sharedMaterial = floorMaterial;

        var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
        step.name = "EditorStep";
        Destroy(step.GetComponent<Collider>());
        step.transform.SetParent(transform, false);
        step.transform.position = new Vector3(StepRect.center.x, StepHeight / 2f - 0.003f, StepRect.center.y);
        step.transform.localScale = new Vector3(StepRect.width, StepHeight, StepRect.height);
        stepMaterial = new Material(floorMaterial) { color = Step };
        step.GetComponent<MeshRenderer>().sharedMaterial = stepMaterial;

        areaMaterial = new Material(Shader.Find("Sprites/Default")) { color = Area };
        areas = new GameObject("EditorFloorAreas");
        areas.transform.SetParent(transform, false);
        AddArea(FloorRect, 0f);
        AddArea(StepRect, StepHeight);
        Debug.Log("[EditorArStage] AR이 없어 에디터용 바닥(바닥 + 25cm 높은 단)을 보여 줍니다. 바닥을 클릭하면 강아지를 놓고, 다시 클릭하면 걸어갑니다");
    }

    void AddArea(Rect rect, float height)
    {
        var area = GameObject.CreatePrimitive(PrimitiveType.Quad);
        area.name = "Area";
        Destroy(area.GetComponent<Collider>());
        area.transform.SetParent(areas.transform, false);
        area.transform.SetPositionAndRotation(new Vector3(rect.center.x, height - 0.001f, rect.center.y), Quaternion.Euler(90f, 0f, 0f));
        area.transform.localScale = new Vector3(rect.width * 0.96f, rect.height * 0.96f, 1f);
        area.GetComponent<MeshRenderer>().sharedMaterial = areaMaterial;
    }

    /// <summary>폰의 인식된 바닥 영역 표시를 대신한다</summary>
    public static void SetAreaVisible(bool visible)
    {
        if (instance != null && instance.areas.activeSelf != visible) instance.areas.SetActive(visible);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        foreach (var m in new[] { floorMaterial, stepMaterial, areaMaterial })
            if (m != null) Destroy(m);
    }

    /// <summary>화면 좌표가 가리키는 바닥(바닥판 또는 단 윗면) 위치. 바닥 밖이면 false</summary>
    public static bool TryGetFloor(Vector2 screenPos, out Pose pose)
    {
        pose = Pose.identity;
        if (instance == null || !instance.cam.pixelRect.Contains(screenPos)) return false;
        var ray = instance.cam.ScreenPointToRay(screenPos);
        // 단이 카메라에 더 가까우므로 먼저 본다. 단 옆면을 누르면 그 뒤 바닥이 단 밑이므로 무시
        if (Hit(ray, StepRect, StepHeight, out pose.position)) return true;
        return Hit(ray, FloorRect, 0f, out pose.position) && !StepRect.Contains(new Vector2(pose.position.x, pose.position.z));
    }

    static bool Hit(Ray ray, Rect rect, float height, out Vector3 point)
    {
        point = default;
        if (!new Plane(Vector3.up, new Vector3(0f, height, 0f)).Raycast(ray, out float distance)) return false;
        point = ray.GetPoint(distance);
        return rect.Contains(new Vector2(point.x, point.z));
    }
}
#endif
