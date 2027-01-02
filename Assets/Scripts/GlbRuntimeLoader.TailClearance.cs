// 꼬리 한계(TailLimiter)에 잴 자세를 모아 넘기고, 조절 패널과 DogBodyAdjuster에 이어 준다. 계산은 여기서 하지 않는다.
// 걷기·멈추기(블렌드)·흔들기 자세를 모두 넘긴다. 자세를 만드는 부분은 9주차에 DogAnimator로 옮긴다.
// 순서: 흔들기를 최소 폭(tailWagMinScale)으로 봤을 때 안 닿는 만큼 말고, 그 값에서 안 닿는 가장 큰 흔들기 폭을 쓴다.
// 조절 전부터 꼬리가 몸에 붙은 모델은 원래 거리보다 가까워지지만 않게 한다.
using System;
using System.Threading.Tasks;
using UnityEngine;

public partial class GlbRuntimeLoader
{
    private const int WalkPoses = 16, IdlePoses = 24, BlendPoses = 8;

    private TailLimiter tailLimiter;              // 잴 수 없는 모델이면 null (한계 없음, 흔들기 배율 1)
    private float autoTailWagScale => tailLimiter?.WagScale ?? 1f;   // 꼬리-몸 거리로 정한 흔들기 배율

    /// <summary>걷기·멈추기·흔들기 모든 자세의 꼬리-몸 최소 거리 / 몸 길이. 안전 거리보다 멀면 무한대, 재지 못했으면 NaN</summary>
    public float TailClearanceRatio => tailLimiter?.Ratio ?? float.NaN;
    public bool TailTooClose => TailClearanceRatio < tailClearanceSafeRatio;
    /// <summary>다리 비율 때문에 조절 0인 꼬리도 다리 1.0일 때보다 몸에 가까움. 다리는 줄이지 않고 알리기만 한다</summary>
    public bool LegTooClose => tailLimiter != null && tailLimiter.LegTooClose;
    /// <summary>조절 전 서 있는 자세의 꼬리 방향: 첫 꼬리 뼈 → 끝 뼈 (도, 0 = 뒤, 90 = 위, 음수 = 아래)</summary>
    public float TailElevation { get; private set; }
    /// <summary>이 모델의 추천 조절값 (거리 한계를 걸기 전)</summary>
    public TailAdjust RecommendedAdjust => TailAdjust.Recommended(TailElevation);

    private void MeasureTailElevation()
    {
        TailElevation = 0f;
        if (BoneMap.Tail.Length < 2) return;
        var d = MeasureFrame.InverseTransformPoint(BoneMap.TailTip.position) - MeasureFrame.InverseTransformPoint(BoneMap.Tail[0].position);
        float angle = Mathf.Atan2(d.y, -Vector3.Dot(d, BodyForward(default))) * Mathf.Rad2Deg;
        TailElevation = angle < -90f ? angle + 360f : angle;   // 등 위로 넘어가 앞·아래를 향한 꼬리도 "위로 많이 감"으로
        var rec = RecommendedAdjust;
        Debug.Log($"[GlbLoader] 꼬리 방향 {TailElevation:0}도 (0 = 뒤, 90 = 위) → 추천 들기 {rec.Lift:0}, 말림 {rec.Curl:0}");
    }

    // 불러온 직후 서 있는 자세에서 한 번 자세를 모은다. 끝나면 서 있는 자세로 돌아온다. 거리는 SolveTail이 뒤에서 잰다
    private void BuildTailClearance()
    {
        ClearTailLimit();
        if (BoneMap.Tail.Length == 0 || anim == null || walkClip == null) return;
        var walk = anim.GetClip(walkClip);
        var idle = idleClip != null ? anim.GetClip(idleClip) : null;
        if (walk == null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var root = anim.gameObject;
        walk.SampleAnimation(root, 0f);
        if (!TrySampleCore(out var rest)) return;

        var tail = BoneMap.Tail;
        var toFrame = MeasureFrame.worldToLocalMatrix;
        var surface = TailSurface.Build(ModelRoot.GetComponentsInChildren<Renderer>(true), BoneMap, toFrame, new TailSurface.Rest
        {
            Points = rest.points, TailWeights = rest.tailW, TailRoot = rest.tailRoot, FirstSegment = rest.tailFirstSegment,
            BodyLength = rest.BodyLength, Forward = BodyForward(rest),
        });
        if (surface == null) return;

        // 흔들기 계산에 쓸 서 있는 자세의 회전 (BuildProceduralIdle과 같은 값)
        var rootInv = Quaternion.Inverse(root.transform.rotation);
        ApplyStandPose();
        var parentRot = Array.ConvertAll(tail, t => rootInv * t.parent.rotation);
        var baseRot = Array.ConvertAll(tail, t => t.localRotation);
        int tailCount = tail.Length;
        if (surface.TipCount == 0 || surface.BodyCount == 0)
        {
            Debug.LogWarning($"[GlbLoader] 꼬리-몸 거리를 잴 수 없습니다 (꼬리 정점 {surface.TipCount}개, 몸 정점 {surface.BodyCount}개). 한계와 흔들기 축소를 쓰지 않습니다");
            return;
        }

        var poses = new DogPoseSet(Array.ConvertAll(surface.Skins, s => s.Bones), tail[0], Adjuster.Leg);
        AddTailPoses(poses, walk, idle, toFrame);
        tailLimiter = new TailLimiter(surface, poses, Adjuster.Tail,
            (index, time, wagAngle) => Quaternion.Inverse(parentRot[index]) * TailWag(index, time, wagAngle, tailCount) * parentRot[index] * baseRot[index],
            idleTailWagTotalAngle, tailWagMinScale, tailClearanceSafeRatio, new TailLimitCache(LoadedPath, TailLimitBasis()),
            new TailResultCache(LoadedPath, $"{TailLimitBasis()}; ignoreMap {debugIgnoreBoneMap}"));
        Debug.Log($"[GlbLoader] 꼬리-몸 거리를 잴 자세를 모음: 자세 {tailLimiter.PoseCount}개, 꼬리 정점 {surface.TipCount}개 x 몸 정점 {surface.BodyCount}개, {sw.ElapsedMilliseconds}ms");
    }

    // 불러올 때: 걸 값의 한계를 저장된 결과에서 찾고, 없으면 뒤에서 구한다. 실패해도 예외 없이 끝나고, 다음 LimitTail이 결과(실패했으면 조절 전 모양)를 준다
    private async Task SolveTail(DogBodyAdjust values)
    {
        var limiter = tailLimiter;
        if (limiter == null) return;
        var v = Adjuster.Clamp(values);
        var saved = await limiter.FindSaved(v.Tail, v.LegRatio);
        if (limiter != tailLimiter || limiter.Restore(saved)) return;   // 기다리는 동안 버려졌거나, 저장된 결과를 씀
        limiter.StartSolve(v.Tail, v.LegRatio);
        await limiter.Solving;
    }

    // 서 있기·걷기·idle과 둘 사이가 섞이는 자세. 끝나면 걷기 첫 프레임
    private void AddTailPoses(DogPoseSet poses, AnimationClip walk, AnimationClip idle, Matrix4x4 toFrame)
    {
        var root = anim.gameObject;
        bool wags = idleClip == ProceduralIdleClip;
        walk.SampleAnimation(root, 0f);
        poses.Add("서 있기", toFrame);
        for (int i = 1; i < WalkPoses; i++)
        {
            walk.SampleAnimation(root, walk.length * i / WalkPoses);
            poses.Add($"걷기 {i * 100 / WalkPoses}%", toFrame);
        }
        if (idle != null)
        {
            for (int i = 0; i < IdlePoses; i++)
            {
                float time = idle.length * i / IdlePoses;
                idle.SampleAnimation(root, time);
                poses.Add($"idle {time:0.00}초", toFrame, wags ? 1f : 0f, time);
            }
            // 멈추기: 걷기 어느 자세에서든 idle 처음으로. 걷기 시작: idle 어느 자세에서든 걷기 처음으로
            for (int i = 0; i < BlendPoses; i++)
            {
                float walkTime = walk.length * i / BlendPoses, idleTime = idle.length * (i + 0.5f) / BlendPoses;
                AddBlend(poses, walk, walkTime, idle, stopFadeTime / 3f, 1f / 3f, wags, toFrame, "멈추기");
                AddBlend(poses, walk, walkTime, idle, stopFadeTime * 2f / 3f, 2f / 3f, wags, toFrame, "멈추기");
                AddBlend(poses, walk, crossFadeTime * 0.5f, idle, idleTime, 0.5f, wags, toFrame, "걷기 시작");
            }
        }
        walk.SampleAnimation(root, 0f);
    }

    // 미리 구한 꼬리 한계가 달라질 수 있는 설정 전부. 새 설정이나 새 자세를 계산에 넣으면 여기에도 적는다
    private string TailLimitBasis() => System.FormattableString.Invariant(
        $"skin {(int)QualitySettings.skinWeights}; safe {tailClearanceSafeRatio}x{TailLimiter.SearchMargin}; wag {idleTailWagTotalAngle}x{tailWagMinScale}; ") +
        System.FormattableString.Invariant($"walk {walkClip}; idle {idleClip}; fade {crossFadeTime}/{stopFadeTime}; stand {standOnFourFeet}; motion {idleBreathAngle}/{idleHeadYawAngle}/{idleHeadPitchAngle}/{IdleLength}/{IdleSamples}; ") +
        System.FormattableString.Invariant($"poses {WalkPoses}/{IdlePoses}/{BlendPoses}; split {TailSurface.TipMinWeight}/{TailSurface.BodyMaxTailWeight}; ") +
        System.FormattableString.Invariant($"tail {Adjuster.Tail.Limits.BoneCount}/{Adjuster.Tail.Limits.CurlPerBone}/{Adjuster.Tail.Limits.MaxCurl}; lift {DogTailLimits.MinLift}/{DogTailLimits.MaxLift}/{TailLimitSolver.LiftStep}; ") +
        System.FormattableString.Invariant($"length {DogTailLimits.MaxLength}/{TailLimitSolver.LengthStep}");

    private void AddBlend(DogPoseSet poses, AnimationClip walk, float walkTime, AnimationClip idle, float idleTime,
        float idleWeight, bool wags, Matrix4x4 toFrame, string name)
    {
        var root = anim.transform;
        var bones = root.GetComponentsInChildren<Transform>(true);
        walk.SampleAnimation(root.gameObject, walkTime);
        var walkTail = wags ? poses.TailRotations() : null;
        var from = Array.ConvertAll(bones, t => (t.localPosition, t.localRotation, t.localScale));
        idle.SampleAnimation(root.gameObject, idleTime);
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == root) continue;
            bones[i].localPosition = Vector3.Lerp(from[i].localPosition, bones[i].localPosition, idleWeight);
            bones[i].localRotation = Quaternion.Slerp(from[i].localRotation, bones[i].localRotation, idleWeight);
            bones[i].localScale = Vector3.Lerp(from[i].localScale, bones[i].localScale, idleWeight);
        }
        poses.Add($"{name} (걷기 {walkTime / walk.length:P0}, idle {idleTime:0.00}초)", toFrame, wags ? idleWeight : 0f, idleTime, walkTail);
    }

    // DogBodyAdjuster.SetValues가 부른다 (Limiter). 끝날 때까지 기다린다
    private TailAdjust LimitTail(DogBodyAdjust wanted) => tailLimiter?.Limit(wanted.Tail, wanted.LegRatio) ?? wanted.Tail;

    // 끄는 동안 확인한 모양 (PreviewLimiter)
    private TailAdjust PreviewTail(DogBodyAdjust wanted) => tailLimiter?.Preview(wanted.Tail, wanted.LegRatio, Adjuster.Effective.Tail) ?? wanted.Tail;

    /// <summary>슬라이더를 끄는 동안 부른다: 기다리지 않는다. 꼬리는 안 닿는 것을 뒤에서 확인한 모양만 보여 주므로 조금 늦게 따라온다 (IsTailChecking). 놓으면 CommitAdjust를 부른다</summary>
    public void PreviewAdjust(DogBodyAdjust v) => Adjuster.PreviewValues(v);

    /// <summary>슬라이더를 놓았을 때: 꼬리 한계와 흔들기 폭을 뒤에서 정확히 계산하고, 끝나면 적용하고 그림자 범위를 고친다</summary>
    public void CommitAdjust()
    {
        // 꼬리와 다리 값이 마지막 계산과 같으면 뒤에서 계산하지 않고, SetValues → LimitTail이 그 결과를 다시 쓴다
        var v = Adjuster.ClampedValues;
        if (tailLimiter == null || !tailLimiter.StartSolve(v.Tail, v.LegRatio)) ApplyAdjust();
    }

    /// <summary>조절 패널이 열려 있는 동안 부른다. 끌 때 보여 줄 들기별 최대 말림을 뒤에서 미리 구해 둔다</summary>
    public void WarmAdjust()
    {
        if (tailLimiter == null) return;
        var v = Adjuster.ClampedValues;
        tailLimiter.Warm(v.Tail, v.LegRatio);
    }

    /// <summary>끄는 동안 고른 꼬리 모양을 아직 확인하는 중 (보이는 꼬리가 늦음). 놓은 뒤의 계산은 IsAdjustPending</summary>
    public bool IsTailChecking => tailLimiter != null && tailLimiter.IsChecking;

    /// <summary>CommitAdjust 계산이 아직 끝나지 않았음</summary>
    public bool IsAdjustPending => tailLimiter != null && tailLimiter.IsSolving;

    /// <summary>그중 몸을 만드는 중</summary>
    public bool IsTailBuilding => tailLimiter != null && tailLimiter.IsBuilding;

    /// <summary>슬라이더를 끄는 중 (PreviewAdjust 뒤, CommitAdjust 전)</summary>
    public bool IsTailDragging => tailLimiter != null && tailLimiter.IsDragging;

    // Update에서 부른다
    private void FinishAdjustIfReady()
    {
        if (tailLimiter == null) return;
        if (tailLimiter.TryFinish()) ApplyAdjust();
        else if (tailLimiter.HasNewPreview) Adjuster.PreviewValues(Adjuster.Values);
    }

    private void ApplyAdjust()
    {
        Adjuster.SetValues(Adjuster.Values);   // 방금 구한 결과를 그대로 쓴다. 뒤에서 실패했으면 꼬리는 조절 전 모양이고, 고른 값(Values)은 그대로다
        RequestAdjustRefresh();
    }

    // 모델이 바뀌거나 사라질 때 버리는 곳은 여기 하나로 둔다. 다리 비율이 바뀌면 버리지 않는다: TailLimiter가 담아 둔
    // 뼈 행렬(DogPoseSet)에 비율을 걸어 몸을 뒤에서 다시 만든다. 몸 모양을 바꾸는 새 조절도 같은 방법으로 넣는다 (Docs/leg-head-plan.md "꼬리 한계 다시 계산")
    private void ClearTailLimit()
    {
        tailLimiter?.Dispose();
        tailLimiter = null;
    }

    private void LogTailClearance(string what)
    {
        if (tailLimiter != null) Debug.Log($"[GlbLoader] {tailLimiter.Describe(what)}");
    }

    /// <summary>확인용: 지금 화면에 보이는 자세 그대로 정점을 다시 계산해 잰 꼬리-몸 거리 / 몸 길이.
    /// 한계를 찾는 계산(DogTailClearance)과 따로 계산하므로 서로 맞는지 볼 수 있다. 느리다 (수십 ms). 안전 거리의 2배보다 멀면 무한대</summary>
    public float MeasureTailNow()
    {
        if (tailLimiter == null || !TrySampleCore(out var s)) return float.NaN;
        // 크기를 맞춘 뒤의 좌표이므로 몸 길이도 지금 크기로 바꾼다
        return tailLimiter.MeasureDirect(s.points, hasBase ? transform.localScale.x / baseScale.x : 1f);
    }
}
