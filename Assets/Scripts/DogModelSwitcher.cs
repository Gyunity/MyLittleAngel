// 5일차: 실기기에서 모델을 다시 불러오는 IMGUI 디버그 패널 (Sample / Latest dog)
// 6일차: 오른쪽 위는 생성 화면(DogCreationUI)의 '닫기' 버튼 자리라 왼쪽 위로 옮김 (safeArea 안).
//   그림자 조절 패널이 그려지고 있으면 그 Shadow 버튼 오른쪽, 아니면 왼쪽 위 여백 자리.
//   생성 화면이 열려 있는 동안은 숨김. 기기 폰트 문제를 피하려고 화면 글자는 영어로 둠.
using System.IO;
using MyLittleAngel.Creation.Pipeline;
using UnityEngine;

public class DogModelSwitcher : MonoBehaviour, IScreenBlocker
{
    [SerializeField] GlbRuntimeLoader loader;
    [Tooltip("화면 오른쪽 위에 모델 전환 버튼을 띄움. 시험이 끝나면 끄고 빌드")]
    [SerializeField] bool showPanel = true;

    const float PanelWidth = 160f;   // 가상 좌표 (짧은 변을 400으로 맞춘 기준)
    const float Margin = 8f;         // safeArea 안쪽 여백 (같은 가상 좌표)
    static Rect panelScreenRect;
    static int panelFrame = -10;
    bool panelOpen;
    bool busy;
    string status = "";
    ScreenBlockers blockers;

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
    }

    public bool Blocks(Vector2 screenPos)
    {
        if (Time.frameCount - panelFrame > 2) return false;
        return panelScreenRect.Contains(new Vector2(screenPos.x, Screen.height - screenPos.y));
    }

    /// <summary>지금 그려지는 패널의 화면 영역 (왼쪽 위 원점). 그리지 않으면 null. DogAdjustPanel이 옆자리를 정할 때 씀</summary>
    public static Rect? VisibleScreenRect => Time.frameCount - panelFrame is < 0 or > 2 ? null : panelScreenRect;

    void Awake()
    {
        if (loader == null) loader = FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
    }

    /// <summary>DogId 내림차순(최근 것부터)에서 Done이고 model.glb가 있는 첫 job</summary>
    static DogCreationJob FindLatestDoneJob(string baseDir)
    {
        foreach (var job in DogCreationJob.ListAll(baseDir))
            if (job.State == JobState.Done && File.Exists(job.ModelFile)) return job;
        return null;
    }

    async void Load(string path, string label)
    {
        if (loader == null) { status = "No loader"; Debug.LogWarning("[DogModelSwitcher] 씬에 GlbRuntimeLoader가 없습니다"); return; }
        busy = true;
        status = $"Loading {label}...";
        try
        {
            bool ok = await loader.LoadAsync(path);
            status = ok ? $"Loaded {label}" : $"Failed {label}";
            Debug.Log($"[DogModelSwitcher] {(ok ? "불러오기 성공" : "불러오기 실패 (이전 모델 유지 또는 무시)")}: {path}");
        }
        catch (System.Exception e)
        {
            status = $"Error {label}";
            Debug.LogException(e);
        }
        finally
        {
            busy = false;
        }
    }

    void LoadLatest()
    {
        var baseDir = Application.persistentDataPath;
        var job = FindLatestDoneJob(baseDir);
        if (job == null)
        {
            status = "No done job";
            Debug.LogWarning($"[DogModelSwitcher] State=Done이고 model.glb가 있는 job이 없습니다 ({DogCreationJob.DogsDir(baseDir)})");
            return;
        }
        Debug.Log($"[DogModelSwitcher] 마지막 강아지: {job.DogId} (프롬프트 {job.PromptVersion})");
        Load(job.ModelFile, job.DogId);
    }

    void OnGUI()
    {
        if (!showPanel || loader == null) return;
        // 전체 화면(생성, 액자)이 열려 있으면 숨김 (IMGUI는 항상 uGUI 위에 그려져 화면 글을 가림). 닫히면 다시 그림.
        // 그리지 않는 동안 panelFrame이 갱신되지 않아 Blocks는 2프레임 뒤 false가 됨
        if (blockers.IsFullScreenOpen) return;

        float scale = Mathf.Min(Screen.width, Screen.height) / 400f;
        var safe = Screen.safeArea; // 왼쪽 아래 원점
        float width = panelOpen ? PanelWidth : 80f;
        // 왼쪽 위, safeArea 안 (상태 표시줄·노치를 피함).
        // 그림자 조절 패널이 그려지고 있으면 그 Shadow 버튼 옆, 없으면(ARTest 기본값 showTuningPanel 꺼짐) 왼쪽 위 여백 자리
        float left = safe.xMin / scale + Margin;
        if (DogGroundShadow.IsTuningPanelVisible) left += DogGroundShadow.TuningButtonWidth + Margin;
        float top = (Screen.height - safe.yMax) / scale + Margin;

        var rect = panelOpen
            ? new Rect(left, top, width, 150f)
            : new Rect(left, top, width, 40f);

        KoreanFonts.ApplyToGUISkin();
        var oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUILayout.BeginArea(rect, GUI.skin.box);

        if (GUILayout.Button(panelOpen ? "Close" : "Model", GUILayout.Height(28f))) panelOpen = !panelOpen;
        if (panelOpen)
        {
            GUI.enabled = !busy;
            if (GUILayout.Button("Sample", GUILayout.Height(28f))) Load(loader.DefaultModelPath, "Sample");
            if (GUILayout.Button("Latest dog", GUILayout.Height(28f))) LoadLatest();
            GUI.enabled = true;
            GUILayout.Label(status);
        }

        GUILayout.EndArea();
        GUI.matrix = oldMatrix;

        panelScreenRect = new Rect(rect.x * scale, rect.y * scale, rect.width * scale, rect.height * scale);
        panelFrame = Time.frameCount;
    }
}
