// 5일차: 실기기에서 모델을 다시 불러오는 IMGUI 디버그 패널 (Sample / Latest dog)
// 그림자 조절 패널(왼쪽 위)과 겹치지 않도록 오른쪽 위에 그린다. 기기 폰트 문제를 피하려고 화면 글자는 영어로 둠.
using System.IO;
using MyLittleAngel.Creation.Pipeline;
using UnityEngine;

public class DogModelSwitcher : MonoBehaviour
{
    [SerializeField] GlbRuntimeLoader loader;
    [Tooltip("화면 오른쪽 위에 모델 전환 버튼을 띄움. 시험이 끝나면 끄고 빌드")]
    [SerializeField] bool showPanel = true;

    const float PanelWidth = 160f;   // 가상 좌표 (짧은 변을 400으로 맞춘 기준)
    static Rect panelScreenRect;
    static int panelFrame = -10;
    bool panelOpen;
    bool busy;
    string status = "";

    // TapToPlace가 바닥 터치로 처리하기 전에 확인. screenPos는 Input System 좌표(왼쪽 아래 원점)
    public static bool IsPointerOverPanel(Vector2 screenPos)
    {
        if (Time.frameCount - panelFrame > 2) return false;
        return panelScreenRect.Contains(new Vector2(screenPos.x, Screen.height - screenPos.y));
    }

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

        float scale = Mathf.Min(Screen.width, Screen.height) / 400f;
        var safe = Screen.safeArea; // 왼쪽 아래 원점
        float width = panelOpen ? PanelWidth : 80f;
        float right = safe.xMax / scale - 8f;
        float top = (Screen.height - safe.yMax) / scale + 8f;

        var rect = panelOpen
            ? new Rect(right - width, top, width, 150f)
            : new Rect(right - width, top, width, 40f);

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
