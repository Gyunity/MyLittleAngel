// 27일차: 부위 조절 디버그 슬라이더 (꼬리 들기·말림·길이, 머리 크기, 다리 비율). 에디터와 Development Build에서만 스스로 생긴다 (씬 수정 없음).
// 강아지가 꺼져 있어도(배치 전) 보이도록 강아지와 따로 만든 오브젝트에 붙는다.
// 다른 디버그 패널처럼 IMGUI, 화면 글자는 영어.
using UnityEngine;
using UnityEngine.SceneManagement;

public class DogAdjustPanel : MonoBehaviour, IScreenBlocker
{
    const float ButtonWidth = 80f, PanelWidth = 250f, PanelHeight = 625f, TestResultHeight = 180f, Margin = 8f;   // 가상 좌표 (짧은 변 400 기준)
    Rect panelScreenRect;
    int panelFrame = -10;

    static DogAdjustPanel instance;

    GlbRuntimeLoader loader;
    DogWander wander;   // 방에만 있음. 패널을 펼쳐 꾸미는 동안 돌아다니지 않게 한다
    ScreenBlockers blockers;
    bool open;
    bool refreshNeeded;
    DogFrameTest frameTest;
#pragma warning disable UAC0009   // DogTiming.cs 참고
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    DogTiming timing;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        // 에디터는 Play 때 도메인을 다시 읽지 않으므로 이전 Play의 값을 지운다
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (!Application.isEditor && !Debug.isDebugBuild) return;
        // AR ↔ 우리 아이 방을 오갈 때도 새 씬의 강아지에 붙인다 (이 속성은 첫 씬에서만 불림)
        SceneManager.sceneLoaded += OnSceneLoaded;
        Create();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Create();

    static void Create()
    {
        if (instance != null) return;
        var found = FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
        if (found == null) return;
        instance = new GameObject("DogAdjustPanel (debug)").AddComponent<DogAdjustPanel>();
        instance.loader = found;
        instance.wander = FindAnyObjectByType<DogWander>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        instance.timing = instance.gameObject.AddComponent<DogTiming>();
        instance.timing.Bind(found);
#endif
    }

    void Awake() => frameTest = gameObject.AddComponent<DogFrameTest>();

    void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

    void OnDisable()
    {
        if (blockers != null) blockers.Unregister(this);
        SetOpen(false);   // 펼친 채 꺼지거나 사라져도 강아지가 멈추거나 조절 중인 채로 남지 않게
    }

    void SetOpen(bool value)
    {
        if (open == value) return;
        open = value;
        if (wander != null) wander.Paused = value;
        // 펼친 동안 만진 부위만 바뀌고, 닫으면 입력한 어깨 높이에 맞춘다
        if (loader == null || loader.Adjuster == null) return;
        if (value) { loader.Adjuster.BeginAdjust(); return; }
        // 슬라이더를 끄는 중에 꺼졌으면 놓은 것으로 본다. 그러지 않으면 꼬리 한계가 끄는 동안의 어림값으로 남는다
        if (refreshNeeded && loader.IsLoaded) { refreshNeeded = false; loader.CommitAdjust(); }
        loader.Adjuster.EndAdjust();
    }

    // 그려지지 않으면 2프레임 뒤부터 막지 않는다
    public bool Blocks(Vector2 screenPos) =>
        Time.frameCount - panelFrame <= 2 &&
        panelScreenRect.Contains(new Vector2(screenPos.x, Screen.height - screenPos.y));

    void OnGUI()
    {
        if (loader == null || !loader.IsLoaded || blockers.IsFullScreenOpen) return;

        float scale = Mathf.Min(Screen.width, Screen.height) / 400f;
        var safe = Screen.safeArea; // 왼쪽 아래 원점
        float left = safe.xMin / scale + Margin;
        float top = (Screen.height - safe.yMax) / scale + Margin;
        // 닫혔을 때는 Model 버튼 오른쪽, 열렸을 때는 그 아래
        var other = DogModelSwitcher.VisibleScreenRect;
        Rect rect;
        if (open)
        {
            if (other.HasValue) top = other.Value.yMax / scale + Margin;
            float maxHeight = (Screen.height - safe.yMin) / scale - Margin - top;
            rect = new Rect(left, top, PanelWidth, Mathf.Min(PanelHeight + (frameTest.Status.Length > 0 ? TestResultHeight : 0f), maxHeight));
        }
        else
        {
            if (other.HasValue) left = other.Value.xMax / scale + Margin;
            else if (DogGroundShadow.IsTuningPanelVisible) left += DogGroundShadow.TuningButtonWidth + Margin;
            rect = new Rect(left, top, ButtonWidth, 40f);
        }

        KoreanFonts.ApplyToGUISkin();
        var oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUILayout.BeginArea(rect, GUI.skin.box);
        if (GUILayout.Button(open ? "Close" : "Adjust", GUILayout.Height(28f))) SetOpen(!open);
        else if (open) DrawContents();
        GUILayout.EndArea();
        GUI.matrix = oldMatrix;

        panelScreenRect = new Rect(rect.x * scale, rect.y * scale, rect.width * scale, rect.height * scale);
        panelFrame = Time.frameCount;

        // 꼬리 한계 계산은 무거우므로 끄는 동안에는 어림값만 보여 주고, 슬라이더를 놓았을 때 한 번만 정확히 계산한다
        if (refreshNeeded && GUIUtility.hotControl == 0)
        {
            refreshNeeded = false;
            loader.CommitAdjust();
        }
        else if (open && !refreshNeeded && Event.current.type == EventType.Repaint) loader.WarmAdjust();
    }

    void DrawContents()
    {
        var adjuster = loader.Adjuster;
        var limits = adjuster.Tail.Limits;
        var v = adjuster.Values.Clone();
        bool changed = false;

        GUILayout.Label($"Tail bones: {limits.BoneCount}" + (loader.gameObject.activeInHierarchy ? "" : "  (place the dog first)"));
        bool late = loader.IsTailChecking;   // 보이는 꼬리가 고른 값보다 늦음
        v.TailLift = Slider("Lift", limits.CanLift, adjuster.Effective.TailLift, DogTailLimits.MinLift, DogTailLimits.MaxLift, "0", v.TailLift, ref changed, late: late);
        v.TailCurl = Slider("Curl total", limits.CanCurl, adjuster.Effective.TailCurl, 0f, limits.MaxCurl, "0", v.TailCurl, ref changed, late: late);
        v.TailLength = Slider("Length x", limits.CanLength, adjuster.Effective.TailLength, DogTailLimits.MinLength, DogTailLimits.MaxLength, "0.00", v.TailLength, ref changed, late: late);

        float clearance = loader.TailClearanceRatio;
        GUILayout.Label("Tail-body gap: " + (loader.IsAdjustPending || refreshNeeded ? "..." : float.IsNaN(clearance) ? "?" : float.IsInfinity(clearance) ? "OK"
            : $"{clearance * 100f:0.0}%{(loader.LegTooClose ? "  TOO CLOSE (leg)" : loader.TailTooClose ? "  TOO CLOSE" : "")}") +
            (adjuster.IsLimited ? "  (limited)" : ""));

        v.HeadSize = Slider("Head size x", adjuster.Head.CanSize, adjuster.Effective.HeadSize, HeadPart.MinSize, HeadPart.MaxSize, "0.00", v.HeadSize, ref changed);
        v.LegRatio = Slider("Leg ratio x", adjuster.Leg.CanScale, adjuster.Effective.LegRatio, LegPart.MinRatio, LegPart.MaxRatio, "0.00", v.LegRatio, ref changed, LegPart.Snap);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Reset", GUILayout.Height(28f))) { v = new DogBodyAdjust(); changed = true; }
        var rec = loader.RecommendedAdjust;
        if (GUILayout.Button($"Rec {rec.Lift:0}/{rec.Curl:0}", GUILayout.Height(28f))) { v.Tail = rec; changed = true; }
        if (GUILayout.Button("Save", GUILayout.Height(28f))) Save();
        GUILayout.EndHorizontal();
        GUILayout.Label(adjuster.HasUnsavedChanges ? "Not saved" : "Saved");

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        timing.DrawContents();
#endif
        GUILayout.Label($"Skin weights: {(int)QualitySettings.skinWeights} per vertex");
        GUI.enabled = !frameTest.Running;
        if (GUILayout.Button("Frame test 2 vs 4 (40s)", GUILayout.Height(28f))) frameTest.Begin();
        GUI.enabled = true;
        if (frameTest.Status.Length > 0) GUILayout.Label(frameTest.Status);

        if (!changed) return;
        loader.PreviewAdjust(v);
        refreshNeeded = true;
    }

    void Save()
    {
        try { loader.SaveAdjust(); }
        catch (System.Exception e) { Debug.LogException(e); }   // 화면에는 Not saved가 그대로 남는다
    }

    // 바꾸지 않았으면 저장된 원래 값(stored)을 그대로 돌려준다 (이 모델의 제한 때문에 값이 깎여 저장되지 않게)
    // snap: 단위가 있는 값을 맞추는 함수. 같은 단위 안에서 끄는 동안은 바뀌지 않은 것으로 본다
    // late: 보이는 값이 아직 고른 값을 따라오는 중. 이때는 끌다가 보이는 값과 같은 자리에 와도 새로 고른 값이다
    static float Slider(string label, bool enabled, float shown, float min, float max, string format, float stored, ref bool changed,
        System.Func<float, float> snap = null, bool late = false)
    {
        GUILayout.Label(enabled ? $"{label}: {shown.ToString(format)}  ({min.ToString(format)} ~ {max.ToString(format)})" : $"{label}: not available");
        if (!enabled) return stored;
        bool before = GUI.changed;
        GUI.changed = false;
        float next = GUILayout.HorizontalSlider(shown, min, max, GUILayout.Height(18f));
        bool moved = GUI.changed;
        GUI.changed |= before;
        if (snap != null) next = snap(next);
        if (Mathf.Approximately(next, shown) && !(late && moved)) return stored;
        changed = true;
        return next;
    }
}
