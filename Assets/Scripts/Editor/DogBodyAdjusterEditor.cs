// 27일차: Play 중 Dog 오브젝트의 Inspector에서 부위 조절 (씬 뷰로 돌려 보며 확인용). 화면의 Adjust 패널과 같은 값을 쓴다.
using System;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(DogBodyAdjuster))]
public class DogBodyAdjusterEditor : Editor
{
    private bool refreshNeeded;
    private bool started;   // 여기서 조절을 시작했음. Adjust 패널이 시작했으면 끝내는 것도 패널에 맡긴다

    // Adjust 패널에서 바꾼 값과 거리도 바로 보이게
    public override bool RequiresConstantRepaint() => Application.isPlaying;

    // 다른 오브젝트를 고르면 조절을 끝낸다
    private void OnDisable()
    {
        if (target != null) EndAdjust((DogBodyAdjuster)target);
    }

    private void EndAdjust(DogBodyAdjuster adjuster)
    {
        if (!started) return;
        started = false;
        adjuster.EndAdjust();
        if (!EditorApplication.isPaused) return;
        // 일시정지 중에는 Update가 돌지 않으므로 바로 맞춘다
        adjuster.Restore();
        adjuster.FitNow();
        adjuster.Apply();
    }

    public override void OnInspectorGUI()
    {
        var adjuster = (DogBodyAdjuster)target;
        if (!Application.isPlaying || !adjuster.TryGetComponent<GlbRuntimeLoader>(out var loader) || !loader.IsLoaded)
        {
            EditorGUILayout.HelpBox("Play 중 강아지를 불러오면 조절할 수 있습니다", MessageType.Info);
            return;
        }

        started &= adjuster.IsAdjusting;
        var limits = adjuster.Tail.Limits;
        var v = adjuster.Values.Clone();
        bool changed = false;
        EditorGUILayout.LabelField("꼬리 뼈", $"{limits.BoneCount}개");
        v.TailLift = Slider("꼬리 들기 (도)", limits.CanLift, adjuster.Effective.TailLift, DogTailLimits.MinLift, DogTailLimits.MaxLift, v.TailLift, ref changed);
        v.TailCurl = Slider("꼬리 말림 합계 (도)", limits.CanCurl, adjuster.Effective.TailCurl, 0f, limits.MaxCurl, v.TailCurl, ref changed);
        v.TailLength = Slider("꼬리 길이 (배)", limits.CanLength, adjuster.Effective.TailLength, DogTailLimits.MinLength, DogTailLimits.MaxLength, v.TailLength, ref changed);

        float clearance = loader.TailClearanceRatio;
        EditorGUILayout.LabelField("꼬리-몸 거리 (모든 자세)", loader.IsAdjustPending ? "계산 중" : float.IsNaN(clearance) ? "재지 못함"
            : float.IsInfinity(clearance) ? "충분함" : $"몸 길이의 {clearance * 100f:0.0}%{(loader.LegTooClose ? " (다리 비율 때문에 가까움)" : loader.TailTooClose ? " (너무 가까움)" : "")}");
        if (adjuster.IsLimited)
            EditorGUILayout.HelpBox($"몸에 닿지 않게 줄였습니다. 고른 값: 들기 {limits.Lift(v.Tail):0}, 말림 {limits.Curl(v.Tail):0}, 길이 {limits.Length(v.Tail):0.00}", MessageType.Info);
        v.HeadSize = Slider("머리 크기 (배)", adjuster.Head.CanSize, adjuster.Effective.HeadSize, HeadPart.MinSize, HeadPart.MaxSize, v.HeadSize, ref changed);
        v.LegRatio = Slider("다리 비율 (배)", adjuster.Leg.CanScale, adjuster.Effective.LegRatio, LegPart.MinRatio, LegPart.MaxRatio, v.LegRatio, ref changed, LegPart.Snap);
        if (!loader.isActiveAndEnabled)
            EditorGUILayout.HelpBox("강아지가 꺼져 있습니다. Game 화면에서 바닥을 클릭해 놓으세요", MessageType.Info);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Reset")) { v = new DogBodyAdjust(); changed = true; }
            var rec = loader.RecommendedAdjust;
            if (GUILayout.Button($"추천 (들기 {rec.Lift:0}, 말림 {rec.Curl:0})")) { v.Tail = rec; changed = true; }
            if (GUILayout.Button("Save"))
            {
                try { loader.SaveAdjust(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
        using (new EditorGUI.DisabledScope(!started))
            if (GUILayout.Button(adjuster.IsAdjusting && !started ? "Adjust 패널에서 조절 중 (패널을 닫으면 끝남)" : "조절 끝내기 (어깨 높이 맞추기)")) EndAdjust(adjuster);
        EditorGUILayout.LabelField("저장 상태", adjuster.HasUnsavedChanges ? "저장 안 됨" : "저장됨");

        if (changed)
        {
            refreshNeeded = true;
            if (!adjuster.IsAdjusting)
            {
                adjuster.BeginAdjust();
                started = true;
            }
            // 일시정지 중에는 Update와 LateUpdate가 돌지 않으므로 바로 계산해서 직접 덧씌운다
            if (EditorApplication.isPaused) { adjuster.SetValues(v); adjuster.Apply(); }
            else loader.PreviewAdjust(v);
            SceneView.RepaintAll();
        }
        // 거리 재기는 무거우므로 슬라이더를 놓았을 때 한 번만
        if (refreshNeeded && GUIUtility.hotControl == 0)
        {
            refreshNeeded = false;
            loader.CommitAdjust();
        }
    }

    // 바꾸지 않았으면 원래 값을 돌려준다 (이 모델의 제한 때문에 깎인 값이 저장되지 않게)
    private static float Slider(string label, bool enabled, float shown, float min, float max, float stored, ref bool changed,
        Func<float, float> snap = null)
    {
        using (new EditorGUI.DisabledScope(!enabled))
        {
            EditorGUI.BeginChangeCheck();
            float next = EditorGUILayout.Slider(label, shown, min, enabled ? max : min + 1f);
            if (!EditorGUI.EndChangeCheck()) return stored;
            if (snap != null) next = snap(next);
            if (snap != null && next == shown) return stored;
            changed = true;
            return next;
        }
    }
}
