// 머리 크기만 바꿨을 때 꼬리가 몸(머리 포함)에 더 가까워지는지 불러온 모델로 잰다 (Play 중, 강아지를 놓은 뒤).
// 고른 값과 저장 상태는 건드리지 않고 HeadPart에만 잠깐 값을 건다. 그래서 파일에 쓰지 않고 꼬리 한계도 다시 계산하지 않는다.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class DogHeadTailCheck
{
    private const string Menu = "Tools/Dog/머리 크기별 꼬리 거리";
    private const string Tag = "[DogHeadTailCheck]";
    private const int WalkPoses = 16, IdlePoses = 24;
    private const float Tolerance = 0.001f;   // 몸 길이의 0.1%보다 덜 가까워진 것은 계산 오차로 본다

    [MenuItem(Menu, true)]
    private static bool CanRun() => EditorApplication.isPlaying;

    [MenuItem(Menu)]
    private static void Run()
    {
        var loader = Object.FindAnyObjectByType<GlbRuntimeLoader>();
        if (loader == null || !loader.IsLoaded || loader.IsLoading || !loader.isActiveAndEnabled)
        {
            Debug.LogWarning($"{Tag} 강아지를 불러와 바닥에 놓은 뒤 다시 누르세요");
            return;
        }
        if (loader.IsAdjustPending)
        {
            Debug.LogWarning($"{Tag} 꼬리 한계를 계산하는 중입니다. 끝난 뒤 다시 누르세요");
            return;
        }
        try
        {
            var (ok, report) = Measure(loader);
            if (ok) Debug.Log(report);
            else Debug.LogWarning(report);
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    public static (bool ok, string report) Measure(GlbRuntimeLoader loader)
    {
        var adjuster = loader.Adjuster;
        var anim = loader.GetComponentInChildren<Animation>(true);
        if (anim == null) return (false, $"{Tag} 애니메이션이 없어 잴 수 없습니다");
        if (!adjuster.Head.CanSize) return (false, $"{Tag} 머리 뼈가 없어 잴 수 없습니다");
        var poses = Poses(anim);
        float safe = new SerializedObject(loader).FindProperty("tailClearanceSafeRatio").floatValue;
        var sizes = new[] { 1f, HeadPart.MinSize, HeadPart.MaxSize };   // 1.0이 비교 기준이라 먼저
        var gaps = new float[sizes.Length, poses.Count];

        adjuster.Restore();
        var bones = anim.GetComponentsInChildren<Transform>(true);
        var before = Array.ConvertAll(bones, t => (t.localPosition, t.localRotation, t.localScale));
        try
        {
            for (int s = 0; s < sizes.Length; s++)
            {
                var v = adjuster.Effective.Clone();   // 꼬리는 지금 보이는 값 그대로
                v.HeadSize = sizes[s];
                adjuster.Restore();
                adjuster.Head.Set(v);
                for (int i = 0; i < poses.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("머리 크기별 꼬리 거리", $"머리 {sizes[s]:0.00}, {poses[i].name}",
                        (s * poses.Count + i) / (float)gaps.Length);
                    adjuster.Restore();
                    poses[i].clip.SampleAnimation(anim.gameObject, poses[i].time);
                    adjuster.Apply();
                    gaps[s, i] = loader.MeasureTailNow();
                }
            }
        }
        finally
        {
            // 중간에 오류가 나도 재기 전 머리 크기와 자세로 돌려놓는다 (고른 값과 저장 상태는 바꾼 적이 없다)
            EditorUtility.ClearProgressBar();
            adjuster.Restore();
            adjuster.Head.Set(adjuster.Effective);
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].SetLocalPositionAndRotation(before[i].localPosition, before[i].localRotation);
                bones[i].localScale = before[i].localScale;
            }
            adjuster.Apply();
        }
        return Report(loader, poses, sizes, gaps, safe);
    }

    private static List<(string name, AnimationClip clip, float time)> Poses(Animation anim)
    {
        AnimationClip walk = null, idle = null, first = null;
        foreach (AnimationState state in anim)
        {
            if (Has(state.name, "idle")) idle ??= state.clip;
            else
            {
                first ??= state.clip;
                if (Has(state.name, "walk")) walk ??= state.clip;
            }
        }
        var poses = new List<(string, AnimationClip, float)>();
        Add("걷기", walk != null ? walk : first, WalkPoses);
        Add("idle", idle, IdlePoses);
        return poses;

        static bool Has(string name, string word) => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        void Add(string name, AnimationClip clip, int count)
        {
            if (clip == null) return;
            for (int i = 0; i < count; i++) poses.Add(($"{name} {i * 100 / count}%", clip, clip.length * i / count));
        }
    }

    private static (bool ok, string report) Report(GlbRuntimeLoader loader, List<(string name, AnimationClip clip, float time)> poses,
        float[] sizes, float[,] gaps, float safe)
    {
        bool ok = poses.Count > 0, measured = ok;
        var sb = new StringBuilder();
        for (int s = 0; s < sizes.Length; s++)
        {
            int min = 0, closer = 0;
            for (int i = 0; i < poses.Count; i++)
            {
                float gap = gaps[s, i];
                if (float.IsNaN(gap)) { measured = false; continue; }
                if (gap < gaps[s, min]) min = i;
                if (gap < safe && gap < gaps[0, i] - Tolerance) closer++;
            }
            ok &= closer == 0;
            if (poses.Count == 0) break;
            sb.AppendLine($"  머리 {sizes[s]:0.00}: 가장 가까운 거리 {Percent(gaps[s, min])} ({poses[min].name})" +
                          (s == 0 ? "" : $", 안전 거리 안에서 1.00보다 가까워진 자세 {closer}개"));
        }
        string result = !measured ? "재지 못함 (꼬리 거리를 잴 수 없는 모델)" : ok ? "통과" : "실패: 머리를 바꿀 때도 꼬리 한계를 다시 계산해야 함";
        return (ok && measured, $"{Tag} {result}\n  {loader.LoadedPath}\n  {loader.Adjuster.Describe()}\n" +
                                $"  자세 {poses.Count}개, 안전 거리 {safe * 100f:0.0}% (몸 길이 기준)\n{sb}");

        string Percent(float gap) => float.IsInfinity(gap) ? $"{safe * 200f:0.0}% 이상" : $"{gap * 100f:0.00}%";
    }
}
