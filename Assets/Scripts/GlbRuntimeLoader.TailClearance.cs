// 27일차: "꼬리가 어디서든 몸에 안 닿음" 한계 (안전 거리 = 몸 길이 x tailClearanceSafeRatio).
// 걷기·멈추기(블렌드)·흔들기 자세를 모두 재서 들기·말림·길이를 줄이고, 흔들기 폭도 같은 기준으로 줄인다.
// 순서: 흔들기를 최소 폭(tailWagMinScale)으로 봤을 때 안 닿는 만큼 말고, 그 값에서 안 닿는 가장 큰 흔들기 폭을 쓴다.
// 조절 전부터 꼬리가 몸에 붙은 모델은 원래 거리보다 가까워지지만 않게 한다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public partial class GlbRuntimeLoader
{
    private const int WalkPoses = 16, IdlePoses = 24, BlendPoses = 8;
    // 잰 자세들 사이에서 조금 더 가까워지는 만큼의 여유 (안전 거리 3% → 3.15%로 찾음)
    private const float SearchMargin = 1.05f;

    private DogTailClearance tailClearance;
    private TailLimitSolver tailSolver;
    private Task<TailLimitSolver.Result> adjustTask;   // 슬라이더를 놓은 뒤 뒤에서 도는 정확한 계산
    private CancellationTokenSource adjustCancel;
    private TailAdjust adjustInput;
    private float tailBodyLength;                 // 조절 전 서 있는 자세의 몸 길이 (비율의 기준)
    private bool[] tailIsTip, tailIsBody;         // 정점 구분 (CollectVertices 순서, 확인용 다시 재기에 씀)
    private float[] tailAngles;
    private TailAdjust? limitInput;               // 마지막으로 정확히 계산한 꼬리 값과 그 결과. 버리는 곳은 ClearTailLimit 하나
    private TailLimitSolver.Result limitResult;
    private DogTailClearance.Hit tailClosest, tailBlocked;   // 지금 값에서 가장 가까운 쌍, 더 못 말게 막는 쌍
    private Vector3[] tailRestPoints;             // 조절 전 서 있는 자세의 정점 (로그의 자리 표시용)
    private int[] tailSkinStart;
    private Vector3 tailRestRoot, tailRestForward;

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

    // 불러온 직후 서 있는 자세에서 한 번. 끝나면 서 있는 자세로 돌아온다
    private void BuildTailClearance()
    {
        ClearTailLimit();
        tailBlocked = default;
        autoTailWagScale = 1f;
        TailClearanceRatio = float.NaN;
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
        var skins = new List<DogTailClearance.Skin>();
        var starts = new List<int>();             // skin별 첫 정점의 CollectVertices 순번
        int count = 0;
        foreach (var r in ModelRoot.GetComponentsInChildren<Renderer>(true))
        {
            var mesh = GetSourceMesh(r);
            if (mesh == null || !mesh.isReadable) continue;
            int start = count;
            count += mesh.vertexCount;
            if (r is not SkinnedMeshRenderer smr || smr.bones.Length == 0 ||
                mesh.bindposes.Length != smr.bones.Length || mesh.boneWeights.Length != mesh.vertexCount) continue;
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            skins.Add(new DogTailClearance.Skin
            {
                Vertices = mesh.vertices, Bones = smr.bones, Bindposes = mesh.bindposes,
                Weights = Array.ConvertAll(mesh.boneWeights, w => RenderedWeights(w, weightCount)),
            });
            starts.Add(start);
        }
        if (count != rest.points.Count) { Debug.LogWarning($"[GlbLoader] 꼬리 한계: 정점 수가 달라 재지 않습니다 ({count}/{rest.points.Count})"); return; }

        // 꼬리: 첫 마디를 뺀 나머지(첫 마디는 몸에 붙은 자리). 몸: 뿌리 둘레와 뿌리보다 뒤쪽을 뺀 나머지.
        // 꼬리가 닿을 수 없을 만큼 먼 정점(머리, 앞다리)도 뺀다
        tailBodyLength = Mathf.Max(rest.BodyLength, 1e-6f);
        var fwd = BodyForward(rest);
        float rootSkip = rest.tailFirstSegment, chain = 0f, tipRadius = 0f;
        for (int i = 1; i < tail.Length; i++)
            chain += toFrame.MultiplyVector(tail[i].position - tail[i - 1].position).magnitude;
        var last = toFrame.MultiplyPoint3x4(BoneMap.TailTip.position);
        tailRestPoints = rest.points.ToArray();
        tailSkinStart = starts.ToArray();
        tailRestRoot = rest.tailRoot;
        tailRestForward = fwd;
        tailIsTip = new bool[count];
        tailIsBody = new bool[count];
        for (int s = 0; s < skins.Count; s++)
        {
            var movable = Array.ConvertAll(skins[s].Bones, b => b != null && BoneMap.IsTail(b) && (tail.Length == 1 || b != tail[0]) ? 1f : 0f);
            for (int i = 0; i < skins[s].Vertices.Length; i++)
            {
                var w = skins[s].Weights[i];
                int id = starts[s] + i;
                tailIsTip[id] = movable[w.boneIndex0] * w.weight0 + movable[w.boneIndex1] * w.weight1 +
                                movable[w.boneIndex2] * w.weight2 + movable[w.boneIndex3] * w.weight3 >= TailTipMinWeight;
                if (tailIsTip[id]) tipRadius = Mathf.Max(tipRadius, (rest.points[id] - last).magnitude);
            }
        }
        float reach = chain * DogTailLimits.MaxLength + tipRadius + tailBodyLength * 0.15f;
        for (int id = 0; id < count; id++)
        {
            if (tailIsTip[id] || rest.tailW[id] >= BodyMaxTailWeight) continue;
            var fromRoot = rest.points[id] - rest.tailRoot;
            float d = fromRoot.magnitude;
            tailIsBody[id] = d > rootSkip && d < reach && Vector3.Dot(fromRoot, fwd) >= 0f;
        }

        // 흔들기 계산에 쓸 서 있는 자세의 회전 (BuildProceduralIdle과 같은 값)
        var rootInv = Quaternion.Inverse(root.transform.rotation);
        ApplyStandPose();
        var parentRot = Array.ConvertAll(tail, t => rootInv * t.parent.rotation);
        var baseRot = Array.ConvertAll(tail, t => t.localRotation);
        int tailCount = tail.Length;
        tailAngles = new float[tail.Length];
        var built = new DogTailClearance(tail, skins.ToArray(), Adjuster.Tail.Axes,
            tailBodyLength * tailClearanceSafeRatio * SearchMargin,
            (index, time, wagAngle) => Quaternion.Inverse(parentRot[index]) * TailWag(index, time, wagAngle, tailCount) * parentRot[index] * baseRot[index],
            (s, i) => tailIsTip[starts[s] + i], (s, i) => tailIsBody[starts[s] + i]);
        if (built.TipCount == 0 || built.BodyCount == 0)
        {
            Debug.LogWarning($"[GlbLoader] 꼬리-몸 거리를 잴 수 없습니다 (꼬리 정점 {built.TipCount}개, 몸 정점 {built.BodyCount}개). 한계와 흔들기 축소를 쓰지 않습니다");
            return;
        }

        bool wags = idleClip == ProceduralIdleClip;
        walk.SampleAnimation(root, 0f);
        built.AddPose("서 있기", toFrame);
        for (int i = 1; i < WalkPoses; i++)
        {
            walk.SampleAnimation(root, walk.length * i / WalkPoses);
            built.AddPose($"걷기 {i * 100 / WalkPoses}%", toFrame);
        }
        if (idle != null)
        {
            for (int i = 0; i < IdlePoses; i++)
            {
                float time = idle.length * i / IdlePoses;
                idle.SampleAnimation(root, time);
                built.AddPose($"idle {time:0.00}초", toFrame, wags ? 1f : 0f, time);
            }
            // 멈추기: 걷기 어느 자세에서든 idle 처음으로. 걷기 시작: idle 어느 자세에서든 걷기 처음으로
            for (int i = 0; i < BlendPoses; i++)
            {
                float walkTime = walk.length * i / BlendPoses, idleTime = idle.length * (i + 0.5f) / BlendPoses;
                AddBlend(built, walk, walkTime, idle, stopFadeTime / 3f, 1f / 3f, wags, toFrame, "멈추기");
                AddBlend(built, walk, walkTime, idle, stopFadeTime * 2f / 3f, 2f / 3f, wags, toFrame, "멈추기");
                AddBlend(built, walk, crossFadeTime * 0.5f, idle, idleTime, 0.5f, wags, toFrame, "걷기 시작");
            }
        }
        walk.SampleAnimation(root, 0f);

        built.SetFloors(tailAngles, idleTailWagTotalAngle * tailWagMinScale);
        tailClearance = built;
        tailSolver = new TailLimitSolver(built, Adjuster.Tail.AngleFunction(), tail.Length, Adjuster.Tail.Limits.MaxCurl, new TailLimitSolver.Settings
        {
            WagAngle = idleTailWagTotalAngle, MinWagScale = tailWagMinScale, SafeRatio = tailClearanceSafeRatio, BodyLength = tailBodyLength,
        }, new TailLimitCache(LoadedPath, TailLimitBasis()));
        LimitTail(TailAdjust.None);
        Debug.Log($"[GlbLoader] 꼬리-몸 거리 준비: 자세 {built.PoseCount}개, 꼬리 정점 {built.TipCount}개 x 몸 정점 {built.BodyCount}개, {sw.ElapsedMilliseconds}ms");
        LogTailClearance("조절 전");
    }

    // 미리 구한 꼬리 한계가 달라질 수 있는 설정 전부. 새 설정이나 새 자세를 계산에 넣으면 여기에도 적는다
    private string TailLimitBasis() => System.FormattableString.Invariant(
        $"skin {(int)QualitySettings.skinWeights}; safe {tailClearanceSafeRatio}x{SearchMargin}; wag {idleTailWagTotalAngle}x{tailWagMinScale}; ") +
        System.FormattableString.Invariant($"walk {walkClip}; idle {idleClip}; fade {crossFadeTime}/{stopFadeTime}; stand {standOnFourFeet}; motion {idleBreathAngle}/{idleHeadYawAngle}/{idleHeadPitchAngle}/{IdleLength}/{IdleSamples}; ") +
        System.FormattableString.Invariant($"poses {WalkPoses}/{IdlePoses}/{BlendPoses}; split {TailTipMinWeight}/{BodyMaxTailWeight}; ") +
        System.FormattableString.Invariant($"tail {Adjuster.Tail.Limits.BoneCount}/{Adjuster.Tail.Limits.CurlPerBone}/{Adjuster.Tail.Limits.MaxCurl}; lift {DogTailLimits.MinLift}/{DogTailLimits.MaxLift}/{TailLimitSolver.LiftStep}; ") +
        System.FormattableString.Invariant($"length {DogTailLimits.MaxLength}/{TailLimitSolver.LengthStep}");

    private void AddBlend(DogTailClearance built, AnimationClip walk, float walkTime, AnimationClip idle, float idleTime,
        float idleWeight, bool wags, Matrix4x4 toFrame, string name)
    {
        var root = anim.transform;
        var bones = root.GetComponentsInChildren<Transform>(true);
        walk.SampleAnimation(root.gameObject, walkTime);
        var walkTail = wags ? built.TailRotations() : null;
        var from = Array.ConvertAll(bones, t => (t.localPosition, t.localRotation, t.localScale));
        idle.SampleAnimation(root.gameObject, idleTime);
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == root) continue;
            bones[i].localPosition = Vector3.Lerp(from[i].localPosition, bones[i].localPosition, idleWeight);
            bones[i].localRotation = Quaternion.Slerp(from[i].localRotation, bones[i].localRotation, idleWeight);
            bones[i].localScale = Vector3.Lerp(from[i].localScale, bones[i].localScale, idleWeight);
        }
        built.AddPose($"{name} (걷기 {walkTime / walk.length:P0}, idle {idleTime:0.00}초)", toFrame, wags ? idleWeight : 0f, idleTime, walkTail);
    }

    /// <summary>DogBodyAdjuster.SetValues가 부른다. 안 닿는 값으로 줄이고 흔들기 폭도 정한다 (뼈는 건드리지 않음). 끝날 때까지 기다린다</summary>
    private TailAdjust LimitTail(TailAdjust wanted)
    {
        if (tailSolver == null) return wanted;
        CancelAdjustTask();
        if (!ReuseLimit(wanted)) UseLimit(wanted, tailSolver.Solve(wanted));
        return limitResult.Value;
    }

    private bool HasLimitFor(TailAdjust wanted) => limitInput is { } last && last.SameAs(wanted);

    // 꼬리 값이 마지막 계산과 같으면 (다른 부위만 바꿨거나 끌었다가 되돌림) 그 결과를 흔들기 폭과 거리까지 모두 다시 쓴다
    private bool ReuseLimit(TailAdjust wanted)
    {
        if (!HasLimitFor(wanted)) return false;
        UseLimit(wanted, limitResult);
        return true;
    }

    private void UseLimit(TailAdjust input, TailLimitSolver.Result result)
    {
        limitInput = input;
        limitResult = result;
        tailClosest = result.Closest;
        tailBlocked = result.Blocked;
        autoTailWagScale = result.WagScale;
        TailClearanceRatio = result.Ratio;
    }

    // 끄는 동안의 어림값. 흔들기는 한계를 찾을 때와 같은 가장 작은 폭으로 줄여 둔다 (idle을 다시 만드는 일도 처음 한 번뿐)
    private TailAdjust PreviewTail(TailAdjust wanted)
    {
        if (tailSolver == null) return wanted;
        CancelAdjustTask();
        if (ReuseLimit(wanted)) return limitResult.Value;
        autoTailWagScale = tailWagMinScale;
        return tailSolver.Preview(wanted, Adjuster.Effective.Tail);
    }

    /// <summary>슬라이더를 끄는 동안 부른다: 바로 보여 주기만 하고 무거운 계산은 하지 않는다. 놓으면 CommitAdjust를 부른다</summary>
    public void PreviewAdjust(DogBodyAdjust v) => Adjuster.PreviewValues(v);

    /// <summary>슬라이더를 놓았을 때: 꼬리 한계와 흔들기 폭을 뒤에서 정확히 계산하고, 끝나면 적용하고 그림자 범위를 고친다</summary>
    public void CommitAdjust()
    {
        CancelAdjustTask();
        adjustInput = Adjuster.ClampedValues.Tail;
        // 꼬리 값이 마지막 계산과 같으면 SetValues → LimitTail이 그 결과를 다시 쓰므로 뒤에서 계산하지 않는다
        if (tailSolver == null || HasLimitFor(adjustInput)) { Adjuster.SetValues(Adjuster.Values); RequestAdjustRefresh(); return; }
        adjustCancel = new CancellationTokenSource();
        adjustTask = tailSolver.SolveAsync(adjustInput, adjustCancel.Token);
    }

    /// <summary>조절 패널이 열려 있는 동안 부른다. 끌 때 보여 줄 들기별 최대 말림을 뒤에서 미리 구해 둔다</summary>
    public void WarmAdjust()
    {
        if (tailSolver != null && adjustTask == null) tailSolver.Warm(Adjuster.ClampedValues.Tail);
    }

    /// <summary>CommitAdjust 계산이 아직 끝나지 않았음</summary>
    public bool IsAdjustPending => adjustTask != null;

    // Update에서 부른다
    private void FinishAdjustIfReady()
    {
        if (adjustTask == null || !adjustTask.IsCompleted) return;
        var task = adjustTask;
        adjustTask = null;
        if (task.Status == TaskStatus.RanToCompletion) UseLimit(adjustInput, task.Result);
        else if (task.Exception != null) Debug.LogException(task.Exception);
        Adjuster.SetValues(Adjuster.Values);   // 위에서 넣은 결과를 그대로 쓴다. 뒤에서 실패했으면 여기서 다시 계산한다
        RequestAdjustRefresh();
    }

    private void CancelAdjustTask()
    {
        if (adjustTask == null) return;
        adjustCancel.Cancel();
        adjustTask = null;
    }

    // 저장해 둔 한계(limitInput, limitResult)는 몸 모양이 그대로일 때만 맞다. 버리는 곳은 여기 하나로 둔다.
    // 다리 비율처럼 몸 모양을 바꾸는 조절이 생기면 BuildTailClearance를 다시 불러 여기를 지나게 한다
    private void ClearTailLimit()
    {
        CancelAdjustTask();
        tailSolver?.Dispose();
        tailSolver = null;
        tailClearance = null;
        limitInput = null;
        limitResult = null;
    }
    private void LogTailClearance(string what)
    {
        if (tailClearance == null) return;
        string gap = float.IsInfinity(TailClearanceRatio) ? $"{tailClearanceSafeRatio * 100f:0.0}% 이상"
            : $"{TailClearanceRatio * 100f:0.0}% ({Where(tailClosest)})";
        Debug.Log($"[GlbLoader] 꼬리-몸 최소 거리 ({what}, 모든 자세): 몸 길이의 {gap}, 안전 {tailClearanceSafeRatio * 100f:0.0}%, 흔들기 폭 x{autoTailWagScale:0.00}" +
                  (tailBlocked.Pose != null ? $"\n  한계를 정한 자리: {Where(tailBlocked)}" : ""));
    }

    // 자리는 조절 전 서 있는 자세에서 꼬리 뿌리 기준 (몸 길이 대비 %)
    private string Where(DogTailClearance.Hit h)
    {
        string At((int skin, int index) v)
        {
            var d = (tailRestPoints[tailSkinStart[v.skin] + v.index] - tailRestRoot) / tailBodyLength * 100f;
            return $"뿌리에서 {d.magnitude:0}% (앞 {Vector3.Dot(d, tailRestForward):+0;-0;0}, 위 {d.y:+0;-0;0})";
        }
        return $"{h.Pose}, 꼬리 {At(h.Tail)} - 몸 {At(h.Body)}";
    }

    /// <summary>확인용: 지금 화면에 보이는 자세 그대로 정점을 다시 계산해 잰 꼬리-몸 거리 / 몸 길이.
    /// 한계를 찾는 계산(DogTailClearance)과 따로 계산하므로 서로 맞는지 볼 수 있다. 느리다 (수십 ms). 안전 거리의 2배보다 멀면 무한대</summary>
    public float MeasureTailNow()
    {
        if (tailClearance == null || !TrySampleCore(out var s) || s.points.Count != tailIsTip.Length) return float.NaN;
        var tips = new List<Vector3>();
        var body = new List<Vector3>();
        for (int i = 0; i < s.points.Count; i++)
        {
            if (tailIsTip[i]) tips.Add(s.points[i]);
            else if (tailIsBody[i]) body.Add(s.points[i]);
        }
        // 크기를 맞춘 뒤의 좌표이므로 몸 길이도 지금 크기로 바꾼다
        float length = tailBodyLength * (hasBase ? transform.localScale.x / baseScale.x : 1f);
        float dist = NearestDistance(tips, body, length * tailClearanceSafeRatio, 3, out bool beyond, out _, out _);
        return beyond ? float.PositiveInfinity : dist / length;
    }
}
