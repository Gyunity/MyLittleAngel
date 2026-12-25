// 27일차: 에디터 Play용 대체 화면. AR이 없을 때(XR 로더 없음) 단색 배경 + 바닥판을 보여 주고, 마우스 클릭을 바닥 터치로 쓴다.
// 에디터 Play는 PC로 돌아서 Android에만 켜 둔 ARCore가 없다 → 카메라 영상도 바닥도 없어 검은 화면이 된다.
// 파일 전체가 UNITY_EDITOR 안이라 폰 빌드에는 들어가지 않는다. XR Simulation을 켜면 로더가 생기므로 스스로 빠진다.
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

public class EditorArStage : MonoBehaviour
{
    static readonly Color Background = new(0.78f, 0.84f, 0.88f);
    static readonly Color Floor = new(0.62f, 0.58f, 0.53f);
    const float FloorSize = 6f;   // m

    static EditorArStage instance;
    Camera cam;
    Material floorMaterial;

    /// <summary>대체 화면을 쓰는 중</summary>
    public static bool Active => instance != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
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
        Debug.Log("[EditorArStage] AR이 없어 에디터용 바닥을 보여 줍니다. 바닥을 클릭하면 강아지를 놓고, 다시 클릭하면 걸어갑니다");
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (floorMaterial != null) Destroy(floorMaterial);
    }

    /// <summary>화면 좌표가 가리키는 바닥(y = 0) 위치. 바닥판 밖이면 false</summary>
    public static bool TryGetFloor(Vector2 screenPos, out Pose pose)
    {
        pose = Pose.identity;
        if (instance == null || !instance.cam.pixelRect.Contains(screenPos)) return false;
        var ray = instance.cam.ScreenPointToRay(screenPos);
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance)) return false;
        var p = ray.GetPoint(distance);
        if (Mathf.Abs(p.x) > FloorSize / 2f || Mathf.Abs(p.z) > FloorSize / 2f) return false;
        pose.position = p;
        return true;
    }
}
#endif
