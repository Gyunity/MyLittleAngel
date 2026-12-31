using GLTFast;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

public partial class GlbRuntimeLoader : MonoBehaviour
{
    [SerializeField] private string fileName = "SampleDog.glb";
    [Tooltip("어깨 높이 측정에 실패했을 때만 사용: 전체 renderer.bounds 높이 (m)")]
    [SerializeField] private float targetHeight = 0.5f;

    [Header("실제 크기 (어깨 높이)")]
    [Tooltip("강아지 키: 바닥에서 어깨(기갑)까지, cm. 0이면 기본값 사용. Play 중에 바꾸면 바로 반영")]
    [SerializeField, Min(0f)] private float shoulderHeightCm = 0f;
    [Tooltip("입력이 없을 때 쓰는 어깨 높이 (cm). 0이면 자동: 기존 크기(전체 bounds 0.5m로 맞추던 크기)일 때의 어깨 높이를 써서 크기가 바뀌지 않음")]
    [SerializeField, Min(0f)] private float defaultShoulderHeightCm = 0f;
    private float autoDefaultShoulderCm;  // 기존 크기일 때의 어깨 높이 (로드 시 계산)

    [SerializeField, Range(0f, 1f)] private float normalStrength = 0.3f;
    [Tooltip("비워두면 이름에 'walk'가 들어간 클립, 없으면 첫 번째 클립을 사용")]
    [SerializeField] private string walkClipName = "";
    [Tooltip("비워두면 이름에 'idle'이 들어간 클립을 사용. 없으면 코드로 만든 idle 클립을 사용")]
    [SerializeField] private string idleClipName = "";
    [SerializeField] private float crossFadeTime = 0.2f;
    [Tooltip("도착 후 idle로 넘어가는 블렌드 시간")]
    [SerializeField] private float stopFadeTime = 0.4f;

    [Header("코드로 만드는 Idle (GLB에 idle 클립이 없을 때)")]
    [Tooltip("멈췄을 때 네 발을 딛고 선 자세로 바꾼다. 끄면 예전처럼 걷기 첫 프레임 자세로 멈춤. 다음 불러오기부터 적용")]
    [SerializeField] private bool standOnFourFeet = true;
    [Tooltip("숨쉬기: 가슴이 앞뒤로 기울어지는 각도")]
    [SerializeField] private float idleBreathAngle = 1.5f;
    [Tooltip("고개를 좌우로 천천히 돌리는 각도")]
    [SerializeField] private float idleHeadYawAngle = 8f;
    [Tooltip("고개를 위아래로 끄덕이는 각도")]
    [SerializeField] private float idleHeadPitchAngle = 3f;
    [Tooltip("꼬리 전체의 좌우 흔들림 각도. 마디당 각도 = 이 값 / 꼬리 마디 수 (SampleDog 5마디 x 6도 = 30도). Play 중에 바꾸면 바로 반영")]
    [SerializeField] private float idleTailWagTotalAngle = 30f;

    [Header("꼬리 끝-등 거리 (꼬리가 등에 닿는 모델)")]
    [Tooltip("걷기·멈추기·흔들기 어느 자세에서든 꼬리와 몸 사이를 몸 길이의 이 비율 이상으로 둔다. 가까우면 말림과 흔들기 폭을 줄인다 (0.03 = 50cm 강아지에서 약 1.5cm). 다음 불러오기부터 적용")]
    [SerializeField, Range(0.001f, 0.2f)] private float tailClearanceSafeRatio = 0.03f;
    [Tooltip("흔들기 폭을 줄일 때 가장 작은 배율. 말림 한계는 이 폭으로 흔들 때를 기준으로 찾는다")]
    [SerializeField, Range(0f, 1f)] private float tailWagMinScale = 0.25f;
    [Tooltip("디버그: -1이면 자동 (꼬리-등 거리로 정함), 0~1이면 그 배율로 강제. Play 중에 바꾸면 바로 반영")]
    [SerializeField, Range(-1f, 1f)] private float tailWagScaleOverride = -1f;
    private float autoTailWagScale = 1f;       // 로드할 때 꼬리-등 거리로 정한 배율
    private float builtTailWagAngle = float.NaN; // 지금 idle 클립을 만들 때 쓴 꼬리 전체 각도 (배율 적용 후)
    private float TailWagScale => tailWagScaleOverride >= 0f ? Mathf.Clamp01(tailWagScaleOverride) : autoTailWagScale;
    private float EffectiveTailWagAngle => idleTailWagTotalAngle * TailWagScale;
    [Header("크기 측정 (디버그)")]
    [Tooltip("로드 직후 Renderer, 본, 어깨 높이, 전체 높이, XR Origin 스케일을 로그로 출력하고 기즈모로 그림")]
    [SerializeField] private bool logMeasurement = true;
    [Header("어깨 높이 측정")]
    [Tooltip("어깨 위치 기준 본 이름 (여러 개는 쉼표로 구분, 평균 위치 사용). 비우면 DogBoneMap의 앞다리 뿌리 (Meshy clavicle.L/R, SampleDog frontleg/R_frontleg)")]
    [SerializeField] private string shoulderBoneName = "";
    [Tooltip("어깨 단면 반폭 = 몸 길이 x 이 값")]
    [SerializeField, Range(0.005f, 0.1f)] private float shoulderSliceRatio = 0.025f;
    [Tooltip("단면 안에서 어깨 본보다 높은 정점(등 윗면)의 이 퍼센타일을 어깨 높이로 사용. 1이면 최대값. 낮출수록 튀는 털 끝을 더 많이 무시")]
    [SerializeField, Range(0.5f, 1f)] private float shoulderPercentile = 0.98f;
    [Tooltip("어깨 높이를 잴 때 뺄 본 이름 키워드 (쉼표 구분). 이 본과 그 자식 본에 붙은 정점은 제외. " +
             "DogBoneMap이 리그를 알아본 경우(Meshy, SampleDog)에는 쓰지 않고 머리/꼬리 역할 뼈를 뺌")]
    [SerializeField] private string shoulderExcludeBones = "head,tail";
    [Tooltip("제외할 본 가중치 합이 이 값 이상인 정점은 어깨 측정에서 뺌")]
    [SerializeField, Range(0.05f, 1f)] private float shoulderExcludeMaxWeight = 0.5f;
    [Tooltip("등선을 뒷다리에서 앞쪽으로 따라가다 기울기(높이/길이)가 이 값을 처음 넘는 곳 = 목이 시작되는 곳. 그 직전 높이를 어깨로 봄. " +
             "1 = 45도, 0.5 = 약 27도. 초록 표시선이 목에 걸리면 낮추고, 등 중간에 걸리면 높임")]
    [SerializeField, Range(0.2f, 3f)] private float shoulderNeckSlope = 1f;
    [Header("대체 어깨 방식 (기준 본이 없거나 측정 실패)")]
    [Tooltip("어깨 높이 = 전체 높이(서 있는 자세의 가장 높은 정점) x 이 값. 기본값은 SampleDog에서 잰 어깨/전체 비율 " +
             "(12/10 로그: 어깨 26.8cm / 전체 36.2cm = 0.74)")]
    [SerializeField, Range(0.3f, 1f)] private float fallbackShoulderToTotalRatio = 0.74f;
    [Tooltip("디버그: 어깨 기준 본(BoneMap, 지정 이름, 키워드)과 BoneMap 머리/꼬리 제외, BoneMap 발끝을 일부러 쓰지 않고 " +
             "대체 방식으로 잰다. 다음 불러오기부터 적용 (idle 뼈는 그대로 BoneMap 사용)")]
    [SerializeField] private bool debugIgnoreBoneMap = false;

    [Tooltip("기기 화면에 측정한 어깨 위치를 초록 세로선으로 표시 (확인용, 값을 정한 뒤에는 끄기)")]
    [SerializeField] private bool showShoulderMarker = true;
    private LineRenderer shoulderMarker;
    private static readonly string[] FallbackShoulderKeywords = { "shoulder", "scapula", "clavicle", "withers", "chest" };
    private static readonly string[] CandidateBoneKeywords =
        { "shoulder", "scapula", "clavicle", "withers", "chest", "spine", "neck", "arm", "leg", "foot", "paw" };

    // 로드 직후 서 있는 자세로 한 번 잰 기준값. 크기를 바꿀 때는 이 값에 비율만 곱한다 (애니메이션 자세 영향 없음)
    private bool hasBase;
    private bool fallbackApplied;
    private Vector3 baseScale;
    private float baseShoulderHeight;   // baseScale일 때 어깨 높이 (부모 좌표, m)
    private Vector3 groundAnchorLocal;  // 꼬리를 뺀 몸 가운데 바로 아래 가장 낮은 정점 높이의 점 (이 Transform 로컬). 부모 원점에 맞춘다
    private Bounds baseLocalBounds;     // 서 있는 자세의 정점 범위 (이 Transform 로컬)
    private float appliedShoulderCm = -1f;
    private float oldFitBoundsHeight;   // 애니메이션 준비 전 renderer.bounds 높이 (기존 방식 비교용)

    // 기즈모용 마지막 측정 결과 (이 Transform 로컬 좌표)
    private bool hasMeasurement;
    private Vector3 gizmoGround, gizmoShoulder, gizmoTop;
    private Bounds gizmoSlice;
    private float gizmoShoulderScale = 1f;   // 잴 때의 Adjuster.ShoulderScale
    private bool gizmoLengthIsX;
    private const string ProceduralIdleClip = "__ProceduralIdle";
    private const float IdleLength = 6f;   // 이 길이 안에서 모든 움직임이 정수 번 반복되어 끊김 없이 루프
    private const int IdleSamples = 60;
    private float appliedNormalStrength = -1f;
    private Animation anim;
    private string firstClip;
    private string walkClip;
    private string idleClip;
    private bool isLoaded;
    public event System.Action Loaded;
    public bool IsLoaded => isLoaded;
    // 로드한 모델의 뼈 역할 매핑 (로드할 때마다 새로 만듦)
    public DogBoneMap BoneMap { get; private set; }
    // 부위 조절 (꼬리 들기·말림·길이). 첫 로드 때 이 오브젝트에 붙이고, 모델마다 다시 연결한다
    public DogBodyAdjuster Adjuster { get; private set; }
    private bool adjustRefreshPending;
    // 걷기·멈추기·흔들기 모든 자세의 꼬리-몸 최소 거리 / 몸 길이. 안전 거리보다 멀면 무한대, 재지 못했으면 NaN
    public float TailClearanceRatio { get; private set; } = float.NaN;
    public bool TailTooClose => TailClearanceRatio < tailClearanceSafeRatio;
    // 디버그: 측정과 발 그림자에서 BoneMap을 쓰지 않음 (DogGroundShadow도 따름)
    public bool IgnoreBoneMap => debugIgnoreBoneMap;
    // 어깨 높이를 재지 못해 전체 높이 x 비율로 추정했으면 true (6일차 UI "크기 추정값" 표시용)
    public bool SizeIsEstimate { get; private set; }
    // 크기 맞춘 직후 모델 바운즈 (이 Transform 로컬 좌표). 오브젝트가 꺼져 있어도 쓸 수 있도록 저장
    public Bounds LocalBounds { get; private set; }
    // 지금 적용된 어깨 높이 (cm)
    public float ShoulderHeightCm => appliedShoulderCm;
    public float DefaultShoulderHeightCm => defaultShoulderHeightCm > 0f ? defaultShoulderHeightCm : autoDefaultShoulderCm;
    // 기본 크기 대비 현재 크기 배율 (1 = 기본 크기). 어깨 측정에 실패해 기존 방식으로 맞춘 경우는 크기를 바꾸지 않으므로 1
    public float SizeRatio => hasBase && appliedShoulderCm > 0f && DefaultShoulderHeightCm > 0f
        ? appliedShoulderCm / DefaultShoulderHeightCm : 1f;
    // 다리 비율로 달라진 보폭 (1 = 조절 없음)
    public float StrideRatio => Adjuster != null ? Adjuster.StrideRatio : 1f;
    // 크기(스케일, 위치, LocalBounds)가 바뀐 뒤 호출. 로드 중 첫 적용은 Loaded보다 먼저 온다
    public event System.Action SizeChanged;

    // 테스트/외부 입력용. 0 이하면 기본값. 다음 Update(오브젝트가 켜져 있을 때)에 반영
    public void SetShoulderHeightCm(float cm) => shoulderHeightCm = Mathf.Max(0f, cm);

    /// <summary>입력한 어깨 높이 (cm). 0이면 기본 크기</summary>
    public float InputShoulderHeightCm => shoulderHeightCm;

    private float EffectiveShoulderCm =>
        shoulderHeightCm > 0f ? Mathf.Clamp(shoulderHeightCm, ShoulderHeightRange.MinCm, ShoulderHeightRange.MaxCm) : DefaultShoulderHeightCm;

    // 기본 모델 (StreamingAssets에서 persistentDataPath로 복사한 파일)
    public string DefaultModelPath => Path.Combine(Application.persistentDataPath, fileName);
    // 지금 불러와 있는 모델 파일 경로
    public string LoadedPath { get; private set; }
    public bool IsLoading => loading;
    // 새 모델을 읽는 데 성공해 이전 모델을 지우기 직전에 호출 (읽기에 실패하면 오지 않고 이전 모델이 유지됨)
    public event System.Action LoadStarted;

    private bool loading;
    private GltfImport currentImport;
    private Transform modelRoot;                  // 모델은 이 자식 아래에 만들고 다시 불러올 때 통째로 지움
    private readonly HashSet<Material> clonedMaterials = new();  // ApplyNormalStrength가 r.materials로 만든 복제 재질
    private AnimationClip proceduralIdleAsset;
    private Vector3 initialLocalScale, initialLocalPosition;      // ApplySize/FitToHeight가 바꾸므로 다시 불러올 때 되돌림

    // 모델 관련 검색은 이 아래에서만 (어깨 표시선 등 디버그 오브젝트 제외)
    private Transform ModelRoot => modelRoot != null ? modelRoot : transform;

    private void Awake()
    {
        initialLocalScale = transform.localScale;
        initialLocalPosition = transform.localPosition;
    }

    async void Start()
    {
        // 다른 공간(AR ↔ 우리 아이 방)에서 데려온 강아지가 있으면 기본 모델 대신 불러온다
        if (SelectedDog.Exists)
        {
            float ownShoulder = shoulderHeightCm;
            shoulderHeightCm = SelectedDog.ShoulderCm;
            if (await LoadAsync(SelectedDog.ModelPath) || this == null) return;
            Debug.LogWarning("[GlbLoader] 데려온 강아지를 불러오지 못해 기본 모델을 불러옵니다");
            shoulderHeightCm = ownShoulder;
        }

        string path = DefaultModelPath;
        Debug.Log($"[GlbLoader] 경로 : {path}");

        if (!File.Exists(path))
        {
            string src = Path.Combine(Application.streamingAssetsPath, fileName);
            if (!src.Contains("://")) src = "file://" + src;

            using var req = UnityEngine.Networking.UnityWebRequest.Get(src);
            await req.SendWebRequest();

            if(req.result != UnityEngine.Networking.UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[GlbLoader] 복사 실패: {req.error}");
                return;
            }

            File.WriteAllBytes(path, req.downloadHandler.data);
        }

        if (this == null) return;
        await LoadAsync(path);
    }

    /// <summary>
    /// GLB를 불러와 지금 모델을 바꾼다. 읽기에 실패하면 이전 모델을 그대로 둔다.
    /// 성공하면 LoadStarted → (이전 모델 제거, 새 모델 측정·크기 맞추기) → Loaded 순으로 호출
    /// </summary>
    public async Task<bool> LoadAsync(string path)
    {
        if (loading)
        {
            Debug.LogWarning($"[GlbLoader] 이미 불러오는 중이라 무시합니다: {path}");
            return false;
        }
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            Debug.LogError($"[GlbLoader] 파일이 없습니다: {path}");
            return false;
        }

        loading = true;
        GltfImport gltf = null;
        try
        {
            Debug.Log($"[GlbLoader] 불러오기 시작: {path}");
            var settings = new ImportSettings { AnimationMethod = AnimationMethod.Legacy };
            gltf = new GltfImport();
            if (!await gltf.Load(path, settings))
            {
                Debug.LogError($"[GlbLoader] GLB 로드 실패, 이전 모델을 유지합니다: {path}");
                return false;
            }
            if (this == null) return false;   // 기다리는 동안 파괴됨 (Play 종료 등)

            LoadStarted?.Invoke();
            UnloadCurrent();

            var rootGo = new GameObject("Model") { layer = gameObject.layer };
            rootGo.transform.SetParent(transform, false);
            modelRoot = rootGo.transform;
            if (!await gltf.InstantiateMainSceneAsync(modelRoot))
            {
                Debug.LogError($"[GlbLoader] 생성 실패: {path}");
                if (this != null) UnloadCurrent();
                return false;
            }
            if (this == null) return false;
            currentImport = gltf;
            gltf = null;   // 이제 currentImport가 관리
            LoadedPath = path;
            FinishLoad();
            Debug.Log($"[GlbLoader] 불러오기 완료: {path}");
            return true;
        }
        finally
        {
            gltf?.Dispose();   // 실패했거나 중간에 파괴된 경우의 새 import
            loading = false;
        }
    }

    // 이전 모델과 그 리소스를 지우고 상태를 처음으로 돌린다
    private void UnloadCurrent()
    {
        if (anim != null) anim.Stop();
        if (Adjuster != null) Adjuster.Unbind();
        adjustRefreshPending = false;
        ClearTailLimit();
        TailClearanceRatio = float.NaN;
        if (modelRoot != null)
        {
            // Destroy는 프레임 끝에 일어나므로, 같은 프레임의 검색에 걸리지 않도록 먼저 떼어 끈다
            var old = modelRoot.gameObject;
            old.SetActive(false);
            old.transform.SetParent(null, false);
            Destroy(old);
            modelRoot = null;
        }
        foreach (var m in clonedMaterials) if (m != null) Destroy(m);
        clonedMaterials.Clear();
        if (proceduralIdleAsset != null) { Destroy(proceduralIdleAsset); proceduralIdleAsset = null; }
        currentImport?.Dispose();   // 메시, 텍스처, 원본 재질, 클립 해제
        currentImport = null;

        transform.localScale = initialLocalScale;
        transform.localPosition = initialLocalPosition;
        BoneMap = null;
        LoadedPath = null;
        isLoaded = false;
        hasBase = false;
        fallbackApplied = false;
        SizeIsEstimate = false;
        autoTailWagScale = 1f;
        builtTailWagAngle = float.NaN;
        anim = null;
        firstClip = walkClip = idleClip = null;
        appliedShoulderCm = -1f;
        appliedNormalStrength = -1f;
        autoDefaultShoulderCm = 0f;
        oldFitBoundsHeight = 0f;
        hasMeasurement = false;
        LocalBounds = default;
        // 어깨 표시선은 남겨 두고 새 측정에서 다시 그린다
        if (shoulderMarker != null) shoulderMarker.enabled = false;
    }

    private void FinishLoad()
    {
        BoneMap = DogBoneMap.Build(modelRoot);
        Debug.Log(BoneMap.Describe());
        CaptureRestLegs();
        // 말림 축을 기본 자세에서 정하므로 애니메이션 준비보다 먼저 연결한다
        if (Adjuster == null)
        {
            Adjuster = gameObject.AddComponent<DogBodyAdjuster>();
            Adjuster.ShoulderScaleChanged += OnShoulderScaleChanged;
        }
        Adjuster.Bind(BoneMap);
        Adjuster.Limiter = LimitTail;
        Adjuster.PreviewLimiter = PreviewTail;

        // 서 있는 자세로 재야 하므로 애니메이션 준비를 먼저 한다.
        // Loaded 구독자가 오브젝트를 비활성화할 수 있으므로 크기 맞추기까지 Loaded 전에 끝낸다
        // 기존 방식(FitToHeight)은 애니메이션 준비 전에 bounds를 쟀으므로, 기본값 비교용으로 같은 시점 값을 남긴다
        var preAnimRenderers = ModelRoot.GetComponentsInChildren<Renderer>(true);
        if (preAnimRenderers.Length > 0) oldFitBoundsHeight = MeasureFrame.InverseTransformVector(
            new Vector3(0f, GetBounds(preAnimRenderers).size.y, 0f)).magnitude;
        SetupAnimation();
        Adjuster.Ground.Bind(modelRoot, anim, Legs(), walkClip, idleClip);
        if (logMeasurement) LogModelInfo();
        hasBase = MeasureBase();
        MeasureTailElevation();
        BuildTailClearance();
        // 꼬리-몸 거리로 정한 배율이 idle을 만들 때(배율 1)와 다르면 다시 만든다
        RebuildProceduralIdleIfChanged();
        ApplySize();
        if (logMeasurement) MeasureStandingPose("적용 후 서 있는 자세 (걷기 첫 프레임)");
        // 어깨 높이와 크기는 조절하지 않은 자세로 정한 뒤, 저장된 부위 조절을 건다
        Adjuster.SetValues(DogBodyAdjustStore.Load(LoadedPath));
        Adjuster.MarkSaved();
        if (SelectedDog.TakeUnsaved(LoadedPath) is { } carried) Adjuster.SetValues(carried);
        Adjuster.FitNow();   // 조절하는 중에 모델을 바꿔도 새 강아지는 맞는 크기로 나온다
        if (Adjuster.IsAdjusted)
        {
            Debug.Log($"[GlbLoader] 저장된 부위 조절 적용: {Adjuster.Describe()}");
            RefreshAdjustedPose();
        }
        isLoaded = true;
        Loaded?.Invoke();
    }

    /// <summary>SetValues로 부위 조절값을 바꾼 뒤 부른다 (슬라이더는 PreviewAdjust와 CommitAdjust). 그림자 범위를 다시 계산한다.
    /// 걷는 중이거나 오브젝트가 꺼져 있으면 멈추거나 켜진 뒤의 Update에서 처리</summary>
    public void RequestAdjustRefresh() => adjustRefreshPending = true;

    /// <summary>지금 부위 조절값을 이 모델에 저장하고 저장한 파일 경로를 돌려준다. 실패하면 예외</summary>
    public string SaveAdjust()
    {
        var file = DogBodyAdjustStore.Save(LoadedPath, Adjuster.Values);
        Adjuster.MarkSaved();
        Debug.Log($"[GlbLoader] 부위 조절 저장: {file}\n{Adjuster.Describe()}");
        return file;
    }

    private bool IsWalking => anim != null && walkClip != null && anim.IsPlaying(walkClip) && anim[walkClip].weight > 0f;

    private void RefreshAdjustedPose()
    {
        adjustRefreshPending = false;
        bool ok = WithStandingPose(() =>
        {
            if (!TrySampleCore(out var s)) return;
            if (hasBase) baseLocalBounds = ToLocalBounds(s.vertexBounds);
        });
        if (!ok) return;
        LogTailClearance(Adjuster.Describe());
        RebuildProceduralIdleIfChanged();
        if (!hasBase) return;
        UpdateLocalBounds();
        SizeChanged?.Invoke();
    }

    /// <summary>서 있는 자세(멈춘 자세)에 부위 조절을 건 상태로 action을 실행하고 idle로 돌아간다.
    /// 걷는 중이거나 꺼져 있으면 실행하지 않고 false (꺼진 오브젝트에서는 anim.Sample이 자세를 바꾸지 않을 수 있음)</summary>
    public bool WithStandingPose(System.Action action)
    {
        if (modelRoot == null || !isActiveAndEnabled || IsWalking) return false;
        bool snap = anim != null && walkClip != null;
        float idleTime = idleClip != null ? anim[idleClip].time : 0f;
        Adjuster.Restore();
        if (snap) SnapToStandPose();
        Adjuster.Apply();
        try { action(); }
        finally
        {
            Adjuster.Restore();
            if (snap && idleClip != null)
            {
                anim.Play(idleClip);
                anim[idleClip].time = idleTime;
            }
        }
        return true;
    }

    private void SetupAnimation()
    {
        anim = ModelRoot.GetComponentInChildren<Animation>(true);
        if (anim == null)
        {
            Debug.LogError("[GlbLoader] Animation 컴포넌트가 없습니다");
            return;
        }
        anim.playAutomatically = false;
        foreach (AnimationState state in anim)
        {
            Debug.Log($"[GlbLoader] 클립 : {state.name}");
            state.wrapMode = WrapMode.Loop;
            firstClip ??= state.name;
        }

        walkClip = ResolveClip(walkClipName, "walk");
        string walkMatch;
        if (walkClip == null)
        {
            walkClip = firstClip;
            walkMatch = $"아니오 (첫 클립 사용: {firstClip ?? "없음"})";
        }
        else walkMatch = walkClip == walkClipName ? $"지정 ({walkClip})" : $"예 ({walkClip})";
        Debug.Log($"[GlbLoader] walk 키워드 매칭: {walkMatch}");
        idleClip = ResolveClip(idleClipName, "idle");
        if (idleClip == walkClip) idleClip = null;
        // idle 클립이 없으면 네 발로 선 자세를 기준으로 idle 클립을 만든다
        if (idleClip == null && walkClip != null)
        {
            SnapToWalkFirstFrame();
            BuildStandPose();
            idleClip = BuildProceduralIdle();
        }
        Debug.Log($"[GlbLoader] 걷기 클립: {walkClip ?? "(없음)"}, 대기 클립: {idleClip ?? "(없음)"}");

        if (idleClip != null) anim.Play(idleClip);
        else SnapToWalkFirstFrame();
    }

    // 지금 자세(네 발로 선 자세) 위에 숨쉬기, 고개 움직임, 꼬리 흔들기를 얹은 루프 클립을 만든다.
    // 걷기에서 블렌드될 때 굳는 뼈가 없도록 모든 Transform의 위치/회전/스케일을 포함한다.
    private string BuildProceduralIdle()
    {
        var root = anim.transform;
        var clip = new AnimationClip { legacy = true, name = ProceduralIdleClip, wrapMode = WrapMode.Loop };
        proceduralIdleAsset = clip;
        var rootInv = Quaternion.Inverse(root.rotation);
        var chestBones = new List<string>();
        var headBones = new List<string>();
        var tailBones = new List<string>();

        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == root) continue;
            string path = GetPath(root, t);
            SetConstantCurves(clip, path, "localPosition", t.localPosition);
            SetConstantCurves(clip, path, "localScale", t.localScale);

            var baseRot = t.localRotation;
            var role = GetIdleRole(t);
            if (role == IdleRole.None)
            {
                SetConstantCurves(clip, path, baseRot);
                continue;
            }

            if (role == IdleRole.Chest) chestBones.Add(path);
            else if (role == IdleRole.Head) headBones.Add(path);
            else tailBones.Add(path);

            // 움직임은 강아지 기준 축(위 = Y, 오른쪽 = X, 앞 = Z)으로 정의하고 뼈의 로컬 회전으로 변환
            var parentRot = rootInv * t.parent.rotation;
            var parentInv = Quaternion.Inverse(parentRot);
            // 꼬리는 마디 순번(뿌리 0)으로 위상 지연, 나머지는 쓰지 않음
            int segment = role == IdleRole.Tail ? BoneMap.TailIndex(t) : 0;
            var x = new Keyframe[IdleSamples + 1];
            var y = new Keyframe[IdleSamples + 1];
            var z = new Keyframe[IdleSamples + 1];
            var w = new Keyframe[IdleSamples + 1];
            for (int i = 0; i <= IdleSamples; i++)
            {
                float time = IdleLength * i / IdleSamples;
                var q = parentInv * IdleMotion(role, segment, time) * parentRot * baseRot;
                x[i] = new Keyframe(time, q.x);
                y[i] = new Keyframe(time, q.y);
                z[i] = new Keyframe(time, q.z);
                w[i] = new Keyframe(time, q.w);
            }
            clip.SetCurve(path, typeof(Transform), "localRotation.x", new AnimationCurve(x));
            clip.SetCurve(path, typeof(Transform), "localRotation.y", new AnimationCurve(y));
            clip.SetCurve(path, typeof(Transform), "localRotation.z", new AnimationCurve(z));
            clip.SetCurve(path, typeof(Transform), "localRotation.w", new AnimationCurve(w));
        }
        clip.EnsureQuaternionContinuity();

        LogIdleBones("가슴", "BoneMap.Chest (chest)", chestBones);
        LogIdleBones("머리", "BoneMap.Head (head)", headBones);
        LogIdleBones("꼬리", "BoneMap.Tail (tail* 체인, hips 아래 먼저)", tailBones);

        anim.AddClip(clip, ProceduralIdleClip);
        anim[ProceduralIdleClip].wrapMode = WrapMode.Loop;
        builtTailWagAngle = EffectiveTailWagAngle;
        return ProceduralIdleClip;
    }

    // 꼬리 흔들기 값이 바뀌면 멈춘 자세로 맞춘 뒤 코드 idle 클립을 다시 만들어 재생한다.
    // 걷는 중에도 idle이 재생되고 있지 않으면 바로 만든다 (멈출 때 예전 폭으로 흔들어 몸에 닿지 않도록). 걷기는 끊기지 않는다.
    // 걷기와 idle이 섞이는 짧은 동안만 미룬다. 다시 만들었으면 true
    private bool RebuildProceduralIdleIfChanged()
    {
        if (anim == null || idleClip != ProceduralIdleClip || walkClip == null) return false;
        if (Mathf.Approximately(EffectiveTailWagAngle, builtTailWagAngle)) return false;
        bool walking = IsWalking;
        if (walking && anim.IsPlaying(idleClip)) return false;
        float idleTime = anim[idleClip].time;
        var bones = anim.GetComponentsInChildren<Transform>(true);
        var pose = System.Array.ConvertAll(bones, b => (b.localPosition, b.localRotation, b.localScale));
        if (!walking) anim.Stop();
        anim.RemoveClip(ProceduralIdleClip);
        if (proceduralIdleAsset != null) Destroy(proceduralIdleAsset);
        anim.GetClip(walkClip).SampleAnimation(anim.gameObject, 0f);
        ApplyStandPose();
        BuildProceduralIdle();
        if (walking)
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].SetLocalPositionAndRotation(pose[i].localPosition, pose[i].localRotation);
                bones[i].localScale = pose[i].localScale;
            }
        else
        {
            anim.Play(idleClip);
            anim[idleClip].time = idleTime;   // 슬라이더를 끄는 동안 흔들기가 처음으로 튀지 않게
        }
        Debug.Log($"[GlbLoader] 꼬리 흔들기 다시 적용: 전체 {EffectiveTailWagAngle:0.0}도 " +
                  $"(설정 {idleTailWagTotalAngle:0.0}도 x 배율 {TailWagScale:0.00}{(tailWagScaleOverride >= 0f ? " 강제" : " 자동")}), " +
                  $"마디 {BoneMap?.Tail.Length ?? 0}개");
        return true;
    }

    private static void LogIdleBones(string part, string pattern, List<string> bones)
    {
        if (bones.Count > 0)
            Debug.Log($"[GlbLoader] Idle {part} 뼈 {bones.Count}개: {string.Join(", ", bones)}");
        else
            Debug.LogWarning($"[GlbLoader] Idle {part} 뼈를 찾지 못했습니다 (찾는 이름: {pattern}). 이 부위는 움직이지 않습니다");
    }

    private enum IdleRole { None, Chest, Head, Tail }

    private IdleRole GetIdleRole(Transform t)
    {
        if (BoneMap == null) return IdleRole.None;
        if (t == BoneMap.Chest) return IdleRole.Chest;
        if (t == BoneMap.Head) return IdleRole.Head;
        return BoneMap.TailIndex(t) >= 0 ? IdleRole.Tail : IdleRole.None;
    }

    private Quaternion IdleMotion(IdleRole role, int segment, float time)
    {
        float phase = 2f * Mathf.PI * time / IdleLength;
        if (role == IdleRole.Chest)   // 3초 주기 숨쉬기
            return Quaternion.Euler(idleBreathAngle * Mathf.Sin(2f * phase), 0f, 0f);
        if (role == IdleRole.Head)    // 6초 주기로 천천히 두리번
            return Quaternion.Euler(idleHeadPitchAngle * Mathf.Sin(2f * phase + 1f),
                                    idleHeadYawAngle * Mathf.Sin(phase), 0f);
        return TailWag(segment, time, EffectiveTailWagAngle, BoneMap.Tail.Length);
    }

    // 꼬리: 1.2초 주기, 끝으로 갈수록 살짝 늦게 따라오도록 위상 지연
    // 마디당 각도 = 전체 각도 / 마디 수 → 마디 수와 관계없이 꼬리 끝 흔들림 폭이 같다
    private static Quaternion TailWag(int segment, float time, float totalAngle, int tailCount) =>
        Quaternion.Euler(0f, totalAngle / Mathf.Max(1, tailCount) *
                             Mathf.Sin(5f * (2f * Mathf.PI * time / IdleLength) - segment * 0.4f), 0f);

    private static void SetConstantCurves(AnimationClip clip, string path, string property, Vector3 v)
    {
        clip.SetCurve(path, typeof(Transform), property + ".x", AnimationCurve.Constant(0f, IdleLength, v.x));
        clip.SetCurve(path, typeof(Transform), property + ".y", AnimationCurve.Constant(0f, IdleLength, v.y));
        clip.SetCurve(path, typeof(Transform), property + ".z", AnimationCurve.Constant(0f, IdleLength, v.z));
    }

    private static void SetConstantCurves(AnimationClip clip, string path, Quaternion q)
    {
        clip.SetCurve(path, typeof(Transform), "localRotation.x", AnimationCurve.Constant(0f, IdleLength, q.x));
        clip.SetCurve(path, typeof(Transform), "localRotation.y", AnimationCurve.Constant(0f, IdleLength, q.y));
        clip.SetCurve(path, typeof(Transform), "localRotation.z", AnimationCurve.Constant(0f, IdleLength, q.z));
        clip.SetCurve(path, typeof(Transform), "localRotation.w", AnimationCurve.Constant(0f, IdleLength, q.w));
    }

    private static string GetPath(Transform root, Transform t)
    {
        var path = t.name;
        for (var p = t.parent; p != root; p = p.parent) path = p.name + "/" + path;
        return path;
    }

    private string ResolveClip(string clipName, string keyword)
    {
        if (!string.IsNullOrEmpty(clipName))
        {
            if (anim.GetClip(clipName) != null) return clipName;
            Debug.LogWarning($"[GlbLoader] 지정한 클립 없음: {clipName}");
        }
        foreach (AnimationState state in anim)
            if (state.name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return state.name;
        return null;
    }

    public void PlayWalk()
    {
        if (anim == null || walkClip == null) return;
        anim[walkClip].speed = 1f;
        // IsPlaying은 idle로 넘어가며 사라지는 중인 걷기도 true라서 조건 없이 항상 CrossFade.
        // 이미 걷는 중이면 처음부터 다시 재생하지 않고 그대로 이어감
        anim.CrossFade(walkClip, crossFadeTime);
    }

    // 이동 속도에 맞춰 걷기 애니메이션 재생 속도를 조절 (감속할 때 발 미끄러짐 방지)
    public void SetWalkSpeed(float speed)
    {
        if (anim == null || walkClip == null) return;
        anim[walkClip].speed = speed;
    }

    public void StopWalk()
    {
        if (anim == null) return;
        if (idleClip != null)
        {
            // idle 처음(움직임 0)부터 시작해서 걷기에서 자연스럽게 넘어가도록
            if (!anim.IsPlaying(idleClip)) anim[idleClip].time = 0f;
            anim.CrossFade(idleClip, stopFadeTime);
            return;
        }
        anim.Stop();
    }

    /// <summary>블렌드 없이 바로 idle로 (걷는 중에 강아지를 숨기기 직전). 불러온 직후와 같은 상태가 된다</summary>
    public void StopWalkNow()
    {
        if (anim == null) return;
        anim.Stop();
        if (idleClip != null) anim.Play(idleClip);
    }

    // 배치 전에 꺼졌다가 다시 켜질 때 idle이 멈춰 있으면 다시 재생
    private void OnEnable()
    {
        if (anim != null && idleClip != null && !anim.isPlaying) anim.Play(idleClip);
    }

    // 걷기 클립 첫 프레임 자세를 즉시 적용 (로드 직후 초기 자세용)
    private void SnapToWalkFirstFrame()
    {
        if (walkClip == null) return;
        anim.Stop();
        var state = anim[walkClip];
        state.enabled = true;
        state.time = 0f;
        state.weight = 1f;
        anim.Sample();
        state.enabled = false;
    }
    private void Update()
    {
        if (isLoaded && !Mathf.Approximately(normalStrength, appliedNormalStrength))
            ApplyNormalStrength(normalStrength);
        // 인스펙터나 SetShoulderHeightCm으로 바뀐 키를 반영
        if (isLoaded && !Mathf.Approximately(EffectiveShoulderCm, appliedShoulderCm))
            ApplySize();
        if (isLoaded) FinishAdjustIfReady();
        // 인스펙터에서 바꾼 꼬리 흔들기 각도/배율을 반영
        if (isLoaded) RebuildProceduralIdleIfChanged();
        // DogBodyAdjuster.Update가 먼저 돌아 지금은 조절 전 자세다
        if (isLoaded && adjustRefreshPending && !IsWalking && !Adjuster.IsSettling) RefreshAdjustedPose();
    }

    // 어깨 높이(cm)에 맞춰 스케일을 정하고, 가장 낮은 정점이 부모(DogRoot) 원점 높이에 오도록 놓는다
    private void ApplySize()
    {
        float cm = EffectiveShoulderCm;
        if (shoulderHeightCm > 0f && !Mathf.Approximately(cm, shoulderHeightCm))
            Debug.LogWarning($"[GlbLoader] 어깨 높이 {shoulderHeightCm}cm는 범위({ShoulderHeightRange.MinCm}~{ShoulderHeightRange.MaxCm}cm) 밖이라 {cm}cm로 맞춥니다");

        if (hasBase)
        {
            PlaceAtShoulder(cm);
            if (transform.parent == null) Debug.LogWarning("[GlbLoader] 부모가 없어 바닥 위치를 맞추지 않습니다");
            Debug.Log($"[GlbLoader] 크기 적용: 어깨 {cm:0.0}cm ({(shoulderHeightCm > 0f ? "입력값" : "기본값")}), 스케일 {transform.localScale.x:0.#####}" +
                      (SizeIsEstimate ? " [크기 추정값: 어깨를 전체 높이 x 비율로 추정]" : ""));
        }
        else if (!fallbackApplied)
        {
            Debug.LogWarning($"[GlbLoader] 어깨 높이를 재지 못해 기존 방식(전체 bounds {targetHeight}m)으로 맞춥니다. 어깨 높이 입력은 무시됩니다");
            FitToHeight(targetHeight);
            fallbackApplied = true;
        }
        appliedShoulderCm = cm;
        UpdateLocalBounds();
        SizeChanged?.Invoke();
    }

    private void PlaceAtShoulder(float cm)
    {
        transform.localScale = baseScale * (cm / 100f / baseShoulderHeight * Adjuster.ShoulderScale);
        if (transform.parent != null)
            transform.localPosition = -(transform.localRotation * Vector3.Scale(transform.localScale, groundAnchorLocal));
    }

    // 조절을 끝낸 뒤 크기를 옮기는 동안 매 프레임 불리므로 로그를 남기거나 메모리를 새로 만들지 않는다
    private void OnShoulderScaleChanged()
    {
        if (!hasBase || appliedShoulderCm <= 0f) return;
        PlaceAtShoulder(appliedShoulderCm);
        if (hasMeasurement) UpdateShoulderMarker();
        SizeChanged?.Invoke();
    }

    // 어깨 측정에 실패했을 때만 쓰는 기존 방식
    private void FitToHeight(float height)
    {
        var renderers = ModelRoot.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;

        Bounds bounds = GetBounds(renderers);
        if (bounds.size.y <= 0f) return;

        transform.localScale *= height / bounds.size.y;

        bounds = GetBounds(renderers);
        Vector3 offset = transform.position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        transform.position += offset;
    }

    // 그림자가 쓰는 바운즈 (이 Transform 로컬).
    // 기준 측정이 있으면 서 있는 자세의 실제 정점 범위를 쓴다. 로컬 좌표라 크기를 바꿔도 값은 그대로이고,
    // 받는 쪽에서 transform으로 변환하면 실제 크기가 된다
    private void UpdateLocalBounds()
    {
        if (hasBase)
        {
            LocalBounds = baseLocalBounds;
            return;
        }
        var renderers = ModelRoot.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;
        var bounds = GetBounds(renderers);
        var localSize = transform.InverseTransformVector(bounds.size);
        LocalBounds = new Bounds(transform.InverseTransformPoint(bounds.center),
            new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y), Mathf.Abs(localSize.z)));
    }
    private void ApplyNormalStrength(float strength)
    {
        int count = 0;
        foreach (var r in ModelRoot.GetComponentsInChildren<Renderer>())
        {
            // r.materials는 처음 부를 때 재질을 복제한다. 다시 불러올 때 지우도록 기록
            foreach (var m in r.materials)
            {
                clonedMaterials.Add(m);
                if (m.HasProperty("normalTexture_scale")) { m.SetFloat("normalTexture_scale", strength); count++; }
                if (m.HasProperty("_BumpScale")) { m.SetFloat("_BumpScale", strength); count++; }
            }
        }
        appliedNormalStrength = strength;
        Debug.Log($"[GlbLoader] 노멀 세기 {strength} 적용, 재질 {count}개");
    }
    // 모델 Renderer들의 bounds (디버그용 어깨 표시선은 제외)
    private Bounds GetBounds(Renderer[] renderers)
    {
        bool init = false;
        var bounds = new Bounds();
        foreach (var r in renderers)
        {
            if (r == shoulderMarker) continue;
            if (!init) { bounds = r.bounds; init = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return bounds;
    }

    private void OnDestroy()
    {
        ClearTailLimit();
        if (shoulderMarker != null) Destroy(shoulderMarker.material);
        foreach (var m in clonedMaterials) if (m != null) Destroy(m);
        clonedMaterials.Clear();
        if (proceduralIdleAsset != null) Destroy(proceduralIdleAsset);
        currentImport?.Dispose();
        currentImport = null;
    }

    // ---------- 크기 측정 ----------
    // 어깨 높이 = 앞다리 뿌리 위치의 몸 단면에서, 어깨 본보다 높은 정점(등 윗면)의 상위 퍼센타일 높이 - 가장 낮은 정점 높이

    private const string MeasureTag = "[GlbLoader][Measure]";

    // 측정 기준 좌표계: 부모(DogRoot). 스케일 1이면 단위가 m
    private Transform MeasureFrame => transform.parent != null ? transform.parent : transform;

    // 현재 자세의 정점으로 잰 결과 (모두 MeasureFrame 로컬)
    private struct SizeSample
    {
        public List<Vector3> points;
        public List<float> excluded;  // 정점별 머리/꼬리 본 가중치 합 (0 = 몸통, 1 = 머리나 꼬리)
        public List<float> tailW;     // 정점별 꼬리 뼈(Tail[0]과 자손) 가중치 합
        public List<float> tipW;      // 정점별 꼬리 끝 쪽 마디(BoneMap.TailTipStart와 자손) 가중치 합
        public bool hasTailRoot;
        public Vector3 tailRoot;      // 꼬리 뿌리 뼈 위치 (정점과 같은 자세, MeasureFrame 로컬)
        public float tailFirstSegment; // 꼬리 첫 마디 길이 (Tail[0] → Tail[1])
        public Bounds vertexBounds;
        public float shoulderYNoExclude, shoulderYStrict; // 비교용: 머리/꼬리 제외 없이, 엄격하게(가중치 0.1 미만만)
        public bool lengthIsX;
        public float groundY, topY;
        public string anchorInfo;
        public bool hasAnchor;
        public Vector3 shoulderRef;   // 어깨 기준 본들의 평균 위치
        public float halfWidth;
        public int sliceCount;        // 단면 안 등 윗면 정점 수 (비교용 단면 방식)
        public float sliceShoulderY, sliceMaxY; // 비교용 단면 방식 결과
        public bool found;
        public bool estimated;        // 기준 본 측정에 실패해 전체 높이 x 비율로 추정
        public string method;         // 어깨 높이를 정한 방식
        public float shoulderY;       // 최종 어깨 높이
        public Vector3 withersPoint;  // 어깨(기갑) 위치 (윗면 위의 점)
        public Vector3? withersVertex; // 그 높이를 정한 정점의 자리 (전체 높이로 추정했으면 없음)
        public float hipAlong, frontAlong, binSize;
        public Bounds sliceBounds;    // 어깨로 잡은 구간의 몸통 정점 범위 (기즈모용)
        public float Along(Vector3 p) => lengthIsX ? p.x : p.z;
        public Vector3 AtAlong(float along, float y, Vector3 lateralRef) =>
            lengthIsX ? new Vector3(along, y, lateralRef.z) : new Vector3(lateralRef.x, y, along);
        public float BodyLength => lengthIsX ? vertexBounds.size.x : vertexBounds.size.z;
        public bool HasShoulder => found;
        public float ShoulderHeight => shoulderY - groundY;
        public float TotalHeight => topY - groundY;
    }

    // 정점을 읽었는데 어깨를 찾지 못하면 전체 높이 x fallbackShoulderToTotalRatio로 추정한다 (automation-plan.md 6-3).
    // 정점을 아예 읽지 못하면 false (호출한 쪽에서 기존 FitToHeight)
    private bool TrySample(out SizeSample s)
    {
        if (!TrySampleCore(out s)) return false;
        if (s.found) return true;
        s.found = true;
        s.estimated = true;
        s.method = $"대체: 전체 높이 x {fallbackShoulderToTotalRatio:0.000} (추정값, {s.anchorInfo})";
        s.shoulderY = s.groundY + s.TotalHeight * fallbackShoulderToTotalRatio;
        var c = s.vertexBounds.center;
        s.withersPoint = new Vector3(c.x, s.shoulderY, c.z);
        s.sliceBounds = new Bounds(s.withersPoint, Vector3.zero);
        return true;
    }

    private bool TrySampleCore(out SizeSample s)
    {
        s = default;
        var frame = MeasureFrame;
        var renderers = ModelRoot.GetComponentsInChildren<Renderer>(true);
        var points = new List<Vector3>();
        var excluded = new List<float>();
        var tailW = new List<float>();
        var tipW = new List<float>();
        foreach (var r in renderers) CollectVertices(r, frame, points, excluded, tailW, tipW);
        if (points.Count == 0)
        {
            Debug.LogWarning($"{MeasureTag} 정점을 읽지 못해 측정할 수 없습니다");
            return false;
        }

        var vb = new Bounds(points[0], Vector3.zero);
        foreach (var p in points) vb.Encapsulate(p);
        s.points = points;
        s.excluded = excluded;
        s.tailW = tailW;
        s.tipW = tipW;
        if (BoneMap != null && BoneMap.Tail.Length > 0)
        {
            s.hasTailRoot = true;
            s.tailRoot = frame.InverseTransformPoint(BoneMap.Tail[0].position);
            s.tailFirstSegment = BoneMap.Tail.Length > 1
                ? Vector3.Distance(s.tailRoot, frame.InverseTransformPoint(BoneMap.Tail[1].position)) : 0f;
        }
        s.vertexBounds = vb;
        s.lengthIsX = vb.size.x >= vb.size.z; // 몸 길이 방향 = 수평 바운즈에서 더 긴 축
        s.groundY = vb.min.y;
        s.topY = vb.max.y;

        var anchors = FindShoulderAnchors(out string info);
        s.anchorInfo = info;
        if (anchors.Count == 0) return true;
        s.hasAnchor = true;
        var refP = Vector3.zero;
        foreach (var b in anchors) refP += frame.InverseTransformPoint(b.position);
        refP /= anchors.Count;
        s.shoulderRef = refP;
        s.halfWidth = s.BodyLength * shoulderSliceRatio;

        // 단면 안에서 어깨 본보다 높은 정점만 = 등 윗면 (다리, 배, 가슴 아래쪽 제외).
        // 머리가 앞다리 위로 와 있는 자세가 있으므로 머리/꼬리 본에 붙은 정점도 뺀다
        float center = s.Along(refP);
        var ys = new List<float>();
        var ysAll = new List<float>();
        var ysStrict = new List<float>();
        var sb = new Bounds();
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (Mathf.Abs(s.Along(p) - center) > s.halfWidth || p.y <= refP.y) continue;
            ysAll.Add(p.y);
            if (excluded[i] < 0.1f) ysStrict.Add(p.y);
            if (excluded[i] >= shoulderExcludeMaxWeight) continue;
            if (ys.Count == 0) sb = new Bounds(p, Vector3.zero);
            else sb.Encapsulate(p);
            ys.Add(p.y);
        }
        ysAll.Sort();
        ysStrict.Sort();
        s.shoulderYNoExclude = ysAll.Count > 0 ? Percentile(ysAll, shoulderPercentile) : float.NaN;
        s.shoulderYStrict = ysStrict.Count > 0 ? Percentile(ysStrict, shoulderPercentile) : float.NaN;
        s.sliceCount = ys.Count;
        ys.Sort();
        s.sliceShoulderY = ys.Count > 0 ? Percentile(ys, shoulderPercentile) : float.NaN;
        s.sliceMaxY = ys.Count > 0 ? ys[ys.Count - 1] : float.NaN;

        // 기본 방식: 등선이 꺾이는 곳 (목 시작 직전) = 어깨(기갑).
        // 목이 chest 본에 붙어 있어서 가중치만으로는 목과 어깨를 구분할 수 없기 때문
        if (FindWithers(ref s, frame)) return true;

        // 꺾이는 곳을 못 찾으면 엄격한 단면 값 -> 단면 값 순으로 대체
        float fallback = !float.IsNaN(s.shoulderYStrict) ? s.shoulderYStrict : s.sliceShoulderY;
        if (float.IsNaN(fallback)) return true;
        s.found = true;
        s.method = !float.IsNaN(s.shoulderYStrict) ? "앞다리 위 단면 (엄격, 대체)" : "앞다리 위 단면 (대체)";
        s.shoulderY = fallback;
        s.withersPoint = new Vector3(refP.x, fallback, refP.z);
        for (int i = 0; i < points.Count && s.withersVertex == null; i++)   // 그 높이의 정점 (목이 굵으면 withersPoint는 몸속일 수 있다)
            if (points[i].y == fallback && excluded[i] < shoulderExcludeMaxWeight && Mathf.Abs(s.Along(points[i]) - center) <= s.halfWidth) s.withersVertex = points[i];
        s.sliceBounds = sb;
        return true;
    }

    // 뒷다리 뿌리 -> 앞다리 뿌리 방향으로 몸통 정점의 윗면 높이를 구간별로 구하고,
    // 기울기가 shoulderNeckSlope를 처음 넘기 직전 구간의 높이를 어깨 높이로 한다
    private bool FindWithers(ref SizeSample s, Transform frame)
    {
        // 뒷다리 뿌리 (BoneMap). 없으면 몸 중앙에서 시작
        var hips = BoneMap != null && !debugIgnoreBoneMap ? BoneMap.BackLegs : new List<Transform>();
        float hipAlong;
        if (hips.Count > 0)
        {
            float sum = 0f;
            foreach (var h in hips) sum += s.Along(frame.InverseTransformPoint(h.position));
            hipAlong = sum / hips.Count;
        }
        else hipAlong = s.Along(s.vertexBounds.center);

        float frontAlong = s.Along(s.shoulderRef);
        float span = frontAlong - hipAlong;
        float binSize = s.BodyLength / 30f;
        if (Mathf.Abs(span) < binSize * 2f) return false;
        float dir = Mathf.Sign(span);
        int binCount = Mathf.CeilToInt(Mathf.Abs(span) / binSize) + 1;

        var top = new float[binCount];
        var topAt = new int[binCount];
        for (int i = 0; i < binCount; i++) top[i] = float.NaN;
        for (int i = 0; i < s.points.Count; i++)
        {
            if (s.excluded[i] >= shoulderExcludeMaxWeight) continue;
            var p = s.points[i];
            int bi = Mathf.RoundToInt((s.Along(p) - hipAlong) * dir / binSize);
            if (bi < 0 || bi >= binCount) continue;
            if (float.IsNaN(top[bi]) || p.y > top[bi]) (top[bi], topAt[bi]) = (p.y, i);
        }

        int withers = -1;
        for (int i = 0; i + 1 < binCount; i++)
        {
            if (float.IsNaN(top[i]) || float.IsNaN(top[i + 1])) continue;
            if ((top[i + 1] - top[i]) / binSize > shoulderNeckSlope) { withers = i; break; }
        }
        if (withers < 0) return false;

        float along = hipAlong + dir * withers * binSize;
        s.found = true;
        s.method = $"등선 꺾임 (기울기 {shoulderNeckSlope:0.0} 초과 직전)";
        s.shoulderY = top[withers];
        s.withersPoint = s.AtAlong(along, top[withers], s.shoulderRef);
        s.withersVertex = s.points[topAt[withers]];
        s.hipAlong = hipAlong;
        s.frontAlong = frontAlong;
        s.binSize = binSize;

        // 기즈모용: 그 구간 몸통 정점 범위
        bool init = false;
        var b = new Bounds();
        for (int i = 0; i < s.points.Count; i++)
        {
            if (s.excluded[i] >= shoulderExcludeMaxWeight) continue;
            var p = s.points[i];
            if (Mathf.RoundToInt((s.Along(p) - hipAlong) * dir / binSize) != withers) continue;
            if (!init) { b = new Bounds(p, Vector3.zero); init = true; }
            else b.Encapsulate(p);
        }
        s.sliceBounds = b;
        return true;
    }

    // 로드 직후, 크기를 바꾸기 전에 서 있는 자세로 한 번 잰다
    private bool MeasureBase()
    {
        bool snapped = anim != null && walkClip != null;
        if (snapped) SnapToWalkFirstFrame();
        bool ok = TrySample(out var s) && s.HasShoulder;
        if (ok) Adjuster.Shoulder.Measure(MeasureFrame, modelRoot, s.points, i => s.excluded[i] < shoulderExcludeMaxWeight,
            s.withersVertex ?? s.withersPoint, s.BodyLength * 0.02f, s.ShoulderHeight, Adjuster.Head, Adjuster.Leg);
        // 크기는 예전과 같게 걷기 첫 프레임으로 재고, 몸 가운데와 그림자 범위는 멈춘 자세로 잰다
        var stand = s;
        if (ok && HasStandPose)
        {
            ApplyStandPose();
            if (TrySampleCore(out var core)) stand = core;
        }
        if (snapped && idleClip != null) anim.Play(idleClip);
        if (!ok)
        {
            Debug.LogWarning($"{MeasureTag} 정점을 읽지 못해 어깨 높이를 잴 수 없습니다 ({s.anchorInfo}). 기존 방식(전체 bounds)으로 맞춥니다");
            return false;
        }
        SizeIsEstimate = s.estimated;
        if (s.estimated)
            Debug.LogWarning($"{MeasureTag} 어깨 기준 측정 실패 ({s.anchorInfo}). 전체 높이 x {fallbackShoulderToTotalRatio:0.000}를 어깨 높이로 " +
                             "보고 크기를 맞춥니다 (크기 추정값). shoulderBoneName을 지정하거나 shoulderSliceRatio를 키우면 정확해집니다");
        // 어깨/전체 비율과 k(전체/어깨)는 logMeasurement와 관계없이 남긴다 (대체 비율, 6일차 ShoulderToRigHeight 계수용)
        Debug.Log($"{MeasureTag} 어깨/전체 {s.ShoulderHeight / Mathf.Max(s.TotalHeight, 1e-6f):0.000}, " +
                  $"k = 전체/어깨 {s.TotalHeight / Mathf.Max(s.ShoulderHeight, 1e-6f):0.000} " +
                  $"(어깨 {s.ShoulderHeight * 100f:0.00}, 전체 {s.TotalHeight * 100f:0.00}, 모델 단위 x100) " +
                  $"[{s.method}]{(s.estimated ? " 추정값" : "")}");


        var frame = MeasureFrame;
        baseScale = transform.localScale;
        baseShoulderHeight = s.ShoulderHeight;
        // 기준점(DogRoot)은 꼬리를 뺀 몸 가운데. 꼬리까지 넣으면 몸이 앞으로 3~9cm(키 40cm) 치우쳐
        // 카메라, 방 영역, 누른 자리로 걷기가 모두 꼬리 쪽을 기준으로 삼았다
        var center = BodyCenter(stand);
        groundAnchorLocal = transform.InverseTransformPoint(frame.TransformPoint(new Vector3(center.x, s.groundY, center.z)));

        baseLocalBounds = ToLocalBounds(stand.vertexBounds);

        // 기존 방식(전체 renderer.bounds = targetHeight)이었다면 어깨가 몇 cm였는지 = 자동 기본값.
        // 이 값을 쓰면 스케일이 기존과 정확히 같아진다
        float oldScale = oldFitBoundsHeight > 1e-6f ? targetHeight / oldFitBoundsHeight : 1f;
        autoDefaultShoulderCm = s.ShoulderHeight * oldScale * 100f;
        if (logMeasurement)
            Debug.Log($"{MeasureTag} 기준 측정 (크기 맞추기 전, 스케일 {baseScale.x:0.#####}): 어깨 {s.ShoulderHeight * 100f:0.00} [{s.method}], " +
                      $"전체 {s.TotalHeight * 100f:0.00}, 애니메이션 전 renderer.bounds {oldFitBoundsHeight * 100f:0.00} (모델 단위 x100)\n" +
                      $"  기존 방식(전체 bounds {targetHeight}m, 스케일 {oldScale:0.#####})이었다면 어깨 높이 = {autoDefaultShoulderCm:0.00}cm, " +
                      $"전체 높이 = {s.TotalHeight * oldScale * 100f:0.00}cm\n" +
                      $"  기본값: {DefaultShoulderHeightCm:0.00}cm ({(defaultShoulderHeightCm > 0f ? "인스펙터 지정" : "자동 = 기존 크기 유지")})");
        return true;
    }

    // 꼬리를 뺀 몸(코끝 ~ 엉덩이, 발 포함)의 가운데. 꼬리를 모르는 모델은 전체 가운데
    private static Vector3 BodyCenter(SizeSample s)
    {
        bool init = false;
        var b = new Bounds();
        for (int i = 0; i < s.points.Count; i++)
        {
            if (s.tailW[i] >= BodyMaxTailWeight) continue;
            if (!init) { b = new Bounds(s.points[i], Vector3.zero); init = true; }
            else b.Encapsulate(s.points[i]);
        }
        return init ? b.center : s.vertexBounds.center;
    }

    // MeasureFrame 기준 정점 범위를 이 Transform 로컬로 (회전이 있어도 맞도록 8개 꼭짓점을 모두 변환)
    private Bounds ToLocalBounds(Bounds vb)
    {
        var frame = MeasureFrame;
        var result = new Bounds();
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? vb.min.x : vb.max.x,
                                     (i & 2) == 0 ? vb.min.y : vb.max.y,
                                     (i & 4) == 0 ? vb.min.z : vb.max.z);
            var local = transform.InverseTransformPoint(frame.TransformPoint(corner));
            if (i == 0) result = new Bounds(local, Vector3.zero);
            else result.Encapsulate(local);
        }
        return result;
    }

    // 꼬리 끝 정점 / 몸 정점 판정 기준.
    // 꼬리 끝이 등에 붙은 모델(Meshy)은 붙은 부분의 메시가 하나로 이어져 있고 그 띠의 정점은 꼬리와 몸 가중치가 섞여 있다.
    // 예전 기준(끝 뼈 0.5 이상 vs 꼬리 0.01 미만)은 이 띠를 양쪽에서 모두 빼서 붙어 있어도 3.6cm로 나왔다 (12/10 Play).
    // 지금 기준: 꼬리 끝 쪽 마디(마지막 2개) 가중치 0.5 이상 vs 꼬리 가중치 0.5 미만 = 각 정점을 더 많이 따르는 쪽으로 나눔.
    // GLB 바인드 포즈 분석: Meshy 0.4% (붙음), SampleDog 11.2% (떨어짐)
    private const float TailTipMinWeight = 0.5f;
    private const float BodyMaxTailWeight = 0.5f;

    // 몸 앞 방향 (MeasureFrame 로컬, 수평 단위 벡터): hips→chest. 둘 중 하나가 없으면 몸 길이 축의 + 방향
    private Vector3 BodyForward(SizeSample s)
    {
        var frame = MeasureFrame;
        Vector3 fwd = Vector3.zero;
        if (BoneMap.Hips != null && BoneMap.Chest != null)
            fwd = frame.InverseTransformPoint(BoneMap.Chest.position) - frame.InverseTransformPoint(BoneMap.Hips.position);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-10f) fwd = s.lengthIsX ? Vector3.right : Vector3.forward;
        return fwd.normalized;
    }

    // a의 점과 b의 점 사이 최소 거리. b를 cell 크기 격자에 넣고 a의 각 점 주변을 고리 모양으로 넓혀 가며 찾는다 (정확한 값).
    // maxRings 고리 안에 없으면 beyond = true이고 (maxRings - 1) x cell을 돌려준다 (실제 거리는 그 이상)
    // bestA, bestB: 가장 가까운 쌍의 a, b 안 인덱스 (beyond여도 찾은 것 중 가장 가까운 쌍, 하나도 못 찾으면 -1)
    private static float NearestDistance(List<Vector3> a, List<Vector3> b, float cell, int maxRings, out bool beyond, out int bestA, out int bestB)
    {
        var grid = new Dictionary<Vector3Int, List<int>>();
        Vector3Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
        for (int i = 0; i < b.Count; i++)
        {
            var k = Key(b[i]);
            if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<int>();
            list.Add(i);
        }

        float bestSq = float.MaxValue;
        bestA = bestB = -1;
        for (int ai = 0; ai < a.Count; ai++)
        {
            var p = a[ai];
            var c = Key(p);
            for (int r = 0; r <= maxRings; r++)
            {
                // r번째 고리의 점은 적어도 (r - 1) x cell 떨어져 있다. 이미 찾은 값보다 멀면 더 볼 필요 없음
                float lower = Mathf.Max(0, r - 1) * cell;
                if (lower * lower >= bestSq) break;
                for (int x = -r; x <= r; x++)
                for (int y = -r; y <= r; y++)
                for (int z = -r; z <= r; z++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z))) != r) continue; // 고리 테두리만
                    if (!grid.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                    foreach (var bi in list)
                    {
                        float d = (p - b[bi]).sqrMagnitude;
                        if (d < bestSq) { bestSq = d; bestA = ai; bestB = bi; }
                    }
                }
            }
        }
        // 고리 maxRings까지 다 봤으므로 (maxRings - 1) x cell 안의 점은 모두 확인됨. 그 안에 없으면 그 이상
        float limit = (maxRings - 1) * cell;
        beyond = bestSq > limit * limit;
        return beyond ? limit : Mathf.Sqrt(bestSq);
    }

    [ContextMenu("크기 측정 로그 출력 (현재 자세)")]
    private void MeasureCurrentPoseFromMenu()
    {
        if (!isLoaded) { Debug.LogWarning($"{MeasureTag} 아직 로드되지 않았습니다"); return; }
        MeasureSize("현재 자세 (메뉴에서 실행)", true);
    }

    private void LogModelInfo()
    {
        var renderers = ModelRoot.GetComponentsInChildren<Renderer>(true);
        Debug.Log($"{MeasureTag} Renderer {renderers.Length}개, Dog localScale {transform.localScale.x:0.#####}, " +
                  $"Dog lossyScale {transform.lossyScale.x:0.#####}, 측정 기준 '{MeasureFrame.name}' lossyScale {MeasureFrame.lossyScale}");
        foreach (var r in renderers)
        {
            var mesh = GetSourceMesh(r);
            var mats = System.Array.ConvertAll(r.sharedMaterials, m => m != null ? m.name : "null");
            string extra = r is SkinnedMeshRenderer smr
                ? $", 본 {smr.bones.Length}개, rootBone '{(smr.rootBone != null ? smr.rootBone.name : "없음")}'"
                : "";
            Debug.Log($"{MeasureTag} Renderer '{GetPathSafe(r.transform)}' ({r.GetType().Name}) " +
                      $"정점 {(mesh != null ? mesh.vertexCount : 0)}, 서브메시 {(mesh != null ? mesh.subMeshCount : 0)}, " +
                      $"읽기 가능 {(mesh != null && mesh.isReadable)}, 재질 [{string.Join(", ", mats)}], " +
                      $"bounds 높이 {r.bounds.size.y * 100f:0.0}cm, lossyScale {r.transform.lossyScale.x:0.#####}{extra}");
        }

        // Logcat은 한 줄 길이 제한이 있어서 나눠서 출력
        var all = ModelRoot.GetComponentsInChildren<Transform>(true);
        const int chunk = 40;
        for (int i = 0; i < all.Length; i += chunk)
        {
            var names = new List<string>();
            for (int j = i; j < Mathf.Min(i + chunk, all.Length); j++) names.Add(all[j].name);
            Debug.Log($"{MeasureTag} 본/노드 {i + 1}-{i + names.Count} / {all.Length}: {string.Join(", ", names)}");
        }

        LogXrOriginScale();
    }

    private static void LogXrOriginScale()
    {
        var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
        if (origin == null)
        {
            Debug.LogWarning($"{MeasureTag} XR Origin을 찾지 못했습니다");
            return;
        }
        string offset = origin.CameraFloorOffsetObject != null
            ? origin.CameraFloorOffsetObject.transform.lossyScale.ToString("0.####") : "없음";
        string cam = origin.Camera != null ? origin.Camera.transform.lossyScale.ToString("0.####") : "없음";
        Debug.Log($"{MeasureTag} XR Origin '{origin.name}' localScale {origin.transform.localScale:0.####}, " +
                  $"lossyScale {origin.transform.lossyScale:0.####}, Camera Offset lossyScale {offset}, Camera lossyScale {cam}" +
                  " (모두 1이어야 AR에서 1 unit = 1m)");
    }

    // 걷기 첫 프레임(서 있는 자세)으로 잠깐 맞춰 재고, idle 재생 상태를 원래대로 돌려놓는다
    private void MeasureStandingPose(string label)
    {
        if (anim == null || walkClip == null)
        {
            MeasureSize(label + " - 걷기 클립 없어 현재 자세", true);
            return;
        }
        SnapToWalkFirstFrame();
        MeasureSize(label, true);
        if (idleClip != null) anim.Play(idleClip);
    }

    // 현재 자세를 재서 로그와 기즈모로 보여준다 (크기에는 영향 없음)
    private void MeasureSize(string label, bool logDetails)
    {
        if (!TrySample(out var s)) return;
        var frame = MeasureFrame;
        var vb = s.vertexBounds;
        float groundY = s.groundY;
        float Cm(float y) => (y - groundY) * 100f;

        var rb = GetBounds(ModelRoot.GetComponentsInChildren<Renderer>(true));
        float boundsHeight = frame.InverseTransformVector(new Vector3(0f, rb.size.y, 0f)).magnitude;
        float boundsMinY = frame.InverseTransformPoint(rb.min).y;

        var log = new System.Text.StringBuilder();
        log.AppendLine($"{MeasureTag} [{label}]");
        log.AppendLine($"  정점 {s.points.Count}개, 몸 길이 축 {(s.lengthIsX ? "X" : "Z")}, 몸 길이 {s.BodyLength * 100f:0.0}cm, 폭 {(s.lengthIsX ? vb.size.z : vb.size.x) * 100f:0.0}cm");
        log.AppendLine($"  전체 높이: 정점 기준 {s.TotalHeight * 100f:0.0}cm, renderer.bounds 기준 {boundsHeight * 100f:0.0}cm");
        log.AppendLine($"  바닥: 가장 낮은 정점이 '{frame.name}' 원점보다 {groundY * 100f:+0.00;-0.00}cm (0이면 발이 바닥에 닿음), " +
                       $"renderer.bounds 바닥은 {boundsMinY * 100f:+0.00;-0.00}cm");
        log.AppendLine($"  어깨 기준: {s.anchorInfo}");
        if (s.hasAnchor)
            log.AppendLine($"  어깨 단면: 위치 {(s.Along(s.shoulderRef) - s.Along(vb.center)) * 100f:+0.0;-0.0}cm (몸 중앙 기준), 반폭 {s.halfWidth * 100f:0.0}cm, " +
                           $"어깨 본 높이 {Cm(s.shoulderRef.y):0.0}cm 위 정점 {s.sliceCount}개");
        if (s.HasShoulder)
        {
            string pos = s.binSize > 0f
                ? $", 위치 {(s.Along(s.withersPoint) - s.Along(vb.center)) * 100f:+0.0;-0.0}cm (뒷다리 {(s.hipAlong - s.Along(vb.center)) * 100f:+0.0;-0.0}, 앞다리 {(s.frontAlong - s.Along(vb.center)) * 100f:+0.0;-0.0})"
                : "";
            log.AppendLine($"  => 어깨 높이 {s.ShoulderHeight * 100f:0.0}cm [{s.method}{pos}] / 전체 높이 {s.TotalHeight * 100f:0.0}cm " +
                           $"= {s.ShoulderHeight / Mathf.Max(s.TotalHeight, 1e-6f):0.000}  (적용 값 {appliedShoulderCm:0.0}cm)");
        }
        else
            log.AppendLine("  어깨 높이를 찾지 못했습니다. shoulderBoneName / shoulderNeckSlope를 확인하세요");
        if (s.hasAnchor)
            log.AppendLine($"  비교 (앞다리 위 단면): 머리/꼬리 가중치 {shoulderExcludeMaxWeight:0.00} 미만 {Cm(s.sliceShoulderY):0.0}cm, " +
                           $"제외 없이 {Cm(s.shoulderYNoExclude):0.0}cm, 엄격하게(0.1 미만) {Cm(s.shoulderYStrict):0.0}cm");
        Debug.Log(log.ToString());

        if (logDetails)
        {
            LogCandidateBones(frame, groundY, s.Along, s.Along(vb.center));
            LogTopProfile(s.points, s.excluded, frame, groundY, s.Along, s.lengthIsX ? vb.min.x : vb.min.z, s.BodyLength, s.Along(vb.center));
        }

        // 기즈모용으로 이 Transform 로컬 좌표에 저장 (강아지가 움직여도 따라감)
        if (s.HasShoulder)
        {
            Vector3 ToLocal(Vector3 p) => transform.InverseTransformPoint(frame.TransformPoint(p));
            gizmoGround = ToLocal(new Vector3(s.withersPoint.x, groundY, s.withersPoint.z));
            gizmoShoulder = ToLocal(s.withersPoint);
            gizmoTop = ToLocal(new Vector3(vb.center.x, s.topY, vb.center.z));
            gizmoLengthIsX = s.lengthIsX;
            gizmoShoulderScale = Adjuster.ShoulderScale;
            var size = transform.InverseTransformVector(frame.TransformVector(s.sliceBounds.size));
            gizmoSlice = new Bounds(ToLocal(s.sliceBounds.center), new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)));
            hasMeasurement = true;
            UpdateShoulderMarker();
        }
    }

    // 기기에서도 보이도록 어깨 위치를 초록 선으로 그린다 (바닥 -> 어깨, 어깨에서 짧은 가로선)
    private void UpdateShoulderMarker()
    {
        if (!showShoulderMarker)
        {
            if (shoulderMarker != null) shoulderMarker.enabled = false;
            return;
        }
        if (shoulderMarker == null)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) { Debug.LogWarning($"{MeasureTag} 어깨 표시선 셰이더(Sprites/Default)가 없습니다"); return; }
            var go = new GameObject("ShoulderMarker (debug)");
            go.transform.SetParent(transform, false);
            shoulderMarker = go.AddComponent<LineRenderer>();
            shoulderMarker.useWorldSpace = false;
            shoulderMarker.material = new Material(shader);
            shoulderMarker.startColor = shoulderMarker.endColor = Color.green;
            shoulderMarker.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shoulderMarker.receiveShadows = false;
            shoulderMarker.widthMultiplier = 0.004f;
        }
        shoulderMarker.enabled = true;
        // 가로선은 몸 옆쪽(좌우)으로 8cm씩 뻗게 해서 몸 밖에서도 보이게 함
        var frame = MeasureFrame;
        var sideLocal = transform.InverseTransformVector((gizmoLengthIsX ? frame.forward : frame.right) * 0.08f);
        // 선은 몸과 함께 커지므로 배율을 되돌려 입력한 어깨 높이에 둔다
        float keep = gizmoShoulderScale / Adjuster.ShoulderScale;
        var shoulder = keep == 1f ? gizmoShoulder : Vector3.LerpUnclamped(gizmoGround, gizmoShoulder, keep);
        shoulderMarker.positionCount = 4;
        shoulderMarker.SetPosition(0, gizmoGround);
        shoulderMarker.SetPosition(1, shoulder);
        shoulderMarker.SetPosition(2, shoulder + sideLocal);
        shoulderMarker.SetPosition(3, shoulder - sideLocal);
    }

    private void LogCandidateBones(Transform frame, float groundY, System.Func<Vector3, float> along, float centerAlong)
    {
        var lines = new List<string>();
        foreach (var t in ModelRoot.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name.ToLowerInvariant();
            bool match = false;
            foreach (var k in CandidateBoneKeywords) if (n.Contains(k)) { match = true; break; }
            if (!match) continue;
            var p = frame.InverseTransformPoint(t.position);
            lines.Add($"{t.name}: 높이 {(p.y - groundY) * 100f:0.0}cm, 앞뒤 {(along(p) - centerAlong) * 100f:+0.0;-0.0}cm");
        }
        if (lines.Count == 0)
        {
            Debug.Log($"{MeasureTag} 어깨/다리 후보 본 없음");
            return;
        }
        const int chunk = 25;
        for (int i = 0; i < lines.Count; i += chunk)
            Debug.Log($"{MeasureTag} 후보 본 {i + 1}-{Mathf.Min(i + chunk, lines.Count)} / {lines.Count}\n  " +
                      string.Join("\n  ", lines.GetRange(i, Mathf.Min(chunk, lines.Count - i))));
    }

    // 몸 길이 방향으로 2cm 구간마다 가장 높은 점(윗면 실루엣)을 출력. 등선 / 목 / 머리를 구분해 어깨 위치를 정하기 위함
    private void LogTopProfile(List<Vector3> points, List<float> excluded, Transform frame, float groundY,
        System.Func<Vector3, float> along, float minAlong, float bodyLength, float centerAlong)
    {
        const float binSize = 0.02f;
        int binCount = Mathf.Max(1, Mathf.CeilToInt(bodyLength / binSize));
        var bins = new List<float>[binCount];
        var bodyMax = new float[binCount]; // 머리/꼬리 제외한 몸통 정점의 최대 높이
        for (int i = 0; i < binCount; i++) { bins[i] = new List<float>(); bodyMax[i] = float.NaN; }
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            int bi = Mathf.Clamp((int)((along(p) - minAlong) / binSize), 0, binCount - 1);
            bins[bi].Add(p.y);
            if (excluded[i] < shoulderExcludeMaxWeight && (float.IsNaN(bodyMax[bi]) || p.y > bodyMax[bi])) bodyMax[bi] = p.y;
        }

        // 구간 안에 들어오는 본 표시 (앞다리 뿌리 = 어깨 위치 후보)
        var markers = new Dictionary<int, List<string>>();
        var markerBones = new List<Transform>();
        if (BoneMap != null)
        {
            if (BoneMap.Chest != null) markerBones.Add(BoneMap.Chest);
            if (BoneMap.Head != null) markerBones.Add(BoneMap.Head);
            markerBones.AddRange(BoneMap.FrontLegs);
            markerBones.AddRange(BoneMap.BackLegs);
        }
        foreach (var t in markerBones)
        {
            int bi = Mathf.Clamp((int)((along(frame.InverseTransformPoint(t.position)) - minAlong) / binSize), 0, binCount - 1);
            if (!markers.TryGetValue(bi, out var list)) markers[bi] = list = new List<string>();
            list.Add(t.name);
        }

        var lines = new List<string>();
        for (int i = 0; i < binCount; i++)
        {
            float from = (minAlong + i * binSize - centerAlong) * 100f;
            string mark = markers.TryGetValue(i, out var names) ? $"  <- {string.Join(", ", names)}" : "";
            if (bins[i].Count == 0) { lines.Add($"{from:+0;-0}~{from + binSize * 100f:+0;-0}cm: (정점 없음){mark}"); continue; }
            bins[i].Sort();
            string body = float.IsNaN(bodyMax[i]) ? "-" : $"{(bodyMax[i] - groundY) * 100f:0.0}";
            lines.Add($"{from:+0;-0}~{from + binSize * 100f:+0;-0}cm: 최대 {(bins[i][bins[i].Count - 1] - groundY) * 100f:0.0}, " +
                      $"몸통만 최대 {body} (정점 {bins[i].Count}){mark}");
        }
        const int chunk = 25;
        for (int i = 0; i < lines.Count; i += chunk)
            Debug.Log($"{MeasureTag} 윗면 실루엣 (앞뒤 위치 기준, 높이 cm) {i + 1}-{Mathf.Min(i + chunk, lines.Count)} / {lines.Count}\n  " +
                      string.Join("\n  ", lines.GetRange(i, Mathf.Min(chunk, lines.Count - i))));
    }

    // 어깨 위치 기준 본: 지정한 이름 -> BoneMap 앞다리 뿌리 -> 이름 키워드 순으로 찾는다
    private List<Transform> FindShoulderAnchors(out string info)
    {
        var all = ModelRoot.GetComponentsInChildren<Transform>(true);
        var result = new List<Transform>();
        if (debugIgnoreBoneMap)
        {
            info = "debugIgnoreBoneMap: 어깨 기준 본을 일부러 쓰지 않음";
            return result;
        }
        bool custom = !string.IsNullOrWhiteSpace(shoulderBoneName);
        if (custom)
        {
            var names = System.Array.ConvertAll(shoulderBoneName.Split(','), n => n.Trim());
            foreach (var t in all)
                if (System.Array.IndexOf(names, t.name) >= 0) result.Add(t);
            if (result.Count > 0)
            {
                info = $"본 [{string.Join(", ", result.ConvertAll(b => b.name))}] (지정)";
                return result;
            }
            Debug.LogWarning($"{MeasureTag} 지정한 어깨 본 없음: {shoulderBoneName}");
        }
        else if (BoneMap != null && BoneMap.FrontLegs.Count > 0)
        {
            result = BoneMap.FrontLegs;
            info = $"본 [{string.Join(", ", result.ConvertAll(b => b.name))}] (BoneMap {BoneMap.Profile} 앞다리)";
            return result;
        }

        // 좌우 한 쌍일 수 있으므로 같은 키워드에 걸린 본을 모두 모아 평균 위치를 씀
        foreach (var k in FallbackShoulderKeywords)
        {
            foreach (var t in all)
                if (t.name.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) result.Add(t);
            if (result.Count > 0)
            {
                info = $"본 [{string.Join(", ", result.ConvertAll(b => b.name))}] (대체 키워드 '{k}', 부정확할 수 있음)";
                return result;
            }
        }
        info = "어깨 기준 본 없음";
        return result;
    }

    private static Mesh GetSourceMesh(Renderer r)
    {
        if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
        return r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
    }

    // 현재 자세의 정점을 frame 로컬 좌표로 모은다
    // bone 자신이나 조상(이 Transform 아래) 이름에 제외 키워드가 있으면 true
    private bool IsExcludedBone(Transform bone, string[] keywords)
    {
        for (var t = bone; t != null && t != transform; t = t.parent)
            foreach (var k in keywords)
                if (k.Length > 0 && t.name.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    private void CollectVertices(Renderer r, Transform frame, List<Vector3> output, List<float> excludedOut,
        List<float> tailOut, List<float> tipOut)
    {
        var mesh = GetSourceMesh(r);
        if (mesh == null) return;
        if (!mesh.isReadable)
        {
            Debug.LogWarning($"{MeasureTag} 메시를 읽을 수 없어 건너뜀: '{r.name}'");
            return;
        }

        var verts = mesh.vertices;
        var toFrame = frame.worldToLocalMatrix;
        var smr = r as SkinnedMeshRenderer;
        var bones = smr != null ? smr.bones : null;
        var bindposes = smr != null ? mesh.bindposes : null;
        var weights = smr != null ? mesh.boneWeights : null;

        if (smr != null && bones.Length > 0 && bindposes.Length == bones.Length && weights.Length == verts.Length)
        {
            // GPU 스키닝과 같은 계산을 CPU에서 직접 한다: 월드 = sum(가중치 x 본 localToWorld x 바인드포즈) x 정점.
            // BakeMesh의 스케일 처리 방식에 의존하지 않기 위함
            for (int i = 0; i < mesh.blendShapeCount; i++)
                if (smr.GetBlendShapeWeight(i) != 0f)
                {
                    Debug.LogWarning($"{MeasureTag} '{r.name}' 블렌드셰이프는 측정에 반영하지 않습니다");
                    break;
                }
            var m = new Matrix4x4[bones.Length];
            var ex = new float[bones.Length];
            var tail = new float[bones.Length];
            var tip = new float[bones.Length];
            // 리그를 알아봤으면 머리/꼬리 역할 뼈로, 아니면 이름 키워드로 제외 판정
            bool useMap = BoneMap != null && BoneMap.IsKnown && !debugIgnoreBoneMap;
            var keywords = System.Array.ConvertAll(shoulderExcludeBones.Split(','), k => k.Trim());
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            for (int i = 0; i < bones.Length; i++)
            {
                m[i] = toFrame * (bones[i] != null ? bones[i].localToWorldMatrix : r.transform.localToWorldMatrix) * bindposes[i];
                bool excludedBone = bones[i] != null &&
                                    (useMap ? BoneMap.IsHeadOrTail(bones[i]) : IsExcludedBone(bones[i], keywords));
                ex[i] = excludedBone ? 1f : 0f;
                // 꼬리 가중치는 꼬리 흔들기용이라 debugIgnoreBoneMap과 관계없이 BoneMap 사용 (idle과 같음)
                tail[i] = bones[i] != null && BoneMap != null && BoneMap.IsTail(bones[i]) ? 1f : 0f;
                tip[i] = bones[i] != null && BoneMap != null && BoneMap.IsTailTip(bones[i]) ? 1f : 0f;
            }
            for (int i = 0; i < verts.Length; i++)
            {
                var v = verts[i];
                var w = RenderedWeights(weights[i], weightCount);
                output.Add(m[w.boneIndex0].MultiplyPoint3x4(v) * w.weight0 +
                           m[w.boneIndex1].MultiplyPoint3x4(v) * w.weight1 +
                           m[w.boneIndex2].MultiplyPoint3x4(v) * w.weight2 +
                           m[w.boneIndex3].MultiplyPoint3x4(v) * w.weight3);
                excludedOut.Add(ex[w.boneIndex0] * w.weight0 + ex[w.boneIndex1] * w.weight1 +
                                ex[w.boneIndex2] * w.weight2 + ex[w.boneIndex3] * w.weight3);
                tailOut.Add(tail[w.boneIndex0] * w.weight0 + tail[w.boneIndex1] * w.weight1 +
                            tail[w.boneIndex2] * w.weight2 + tail[w.boneIndex3] * w.weight3);
                tipOut.Add(tip[w.boneIndex0] * w.weight0 + tip[w.boneIndex1] * w.weight1 +
                           tip[w.boneIndex2] * w.weight2 + tip[w.boneIndex3] * w.weight3);
            }
            return;
        }

        if (smr != null)
            Debug.LogWarning($"{MeasureTag} '{r.name}' 스킨 정보가 없어 정지 메시로 처리합니다 " +
                             $"(본 {bones.Length}, 바인드포즈 {bindposes.Length}, 가중치 {weights.Length}/{verts.Length})");
        var toFrameMesh = toFrame * r.transform.localToWorldMatrix;
        foreach (var v in verts)
        {
            output.Add(toFrameMesh.MultiplyPoint3x4(v));
            excludedOut.Add(0f);
            tailOut.Add(0f);
            tipOut.Add(0f);
        }
    }

    // 화면에 그릴 때 실제로 쓰는 가중치. 품질 설정이 정점당 뼈 2개(Mobile)면 glTFast는 앞 2개만 합 1로 맞추고
    // 나머지는 메시에 그대로 남긴다. 4개를 다 더하면 합이 1을 넘어 크기가 커진다 (12/24 포메 6c5c: 전체 높이 50 → 61)
    internal static BoneWeight RenderedWeights(BoneWeight w, int count)
    {
        if (count < 4) w.weight3 = 0f;
        if (count < 3) w.weight2 = 0f;
        if (count < 2) w.weight1 = 0f;
        float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
        if (sum <= 0f) return w;
        w.weight0 /= sum; w.weight1 /= sum; w.weight2 /= sum; w.weight3 /= sum;
        return w;
    }

    private static float Percentile(List<float> sorted, float p)
    {
        int i = Mathf.Clamp(Mathf.RoundToInt(p * (sorted.Count - 1)), 0, sorted.Count - 1);
        return sorted[i];
    }

    private string GetPathSafe(Transform t) => t == transform ? t.name : GetPath(transform, t);

    private void OnDrawGizmosSelected()
    {
        if (!hasMeasurement) return;
        var ground = transform.TransformPoint(gizmoGround);
        var shoulder = transform.TransformPoint(gizmoShoulder);
        var top = transform.TransformPoint(gizmoTop);

        Gizmos.color = Color.green;   // 바닥 -> 어깨
        Gizmos.DrawLine(ground, shoulder);
        Gizmos.DrawWireSphere(shoulder, 0.008f);
        Gizmos.color = Color.yellow;  // 전체 높이
        Gizmos.DrawLine(new Vector3(top.x, ground.y, top.z), top);
        Gizmos.DrawWireSphere(top, 0.008f);

        Gizmos.color = Color.cyan;    // 어깨 단면 범위
        var old = Gizmos.matrix;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(gizmoSlice.center, gizmoSlice.size);
        Gizmos.matrix = old;
    }
}
