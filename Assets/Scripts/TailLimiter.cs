// "꼬리가 어디서든 몸에 안 닿음" 한계. 자세 묶음(DogPoseSet) 하나에 하나씩 만들고, 모델이 바뀌면 버리고 새로 만든다.
// 들기·말림·길이를 줄이고 흔들기 폭도 같은 기준으로 줄인다. 계산은 TailLimitSolver가 하고, 여기서는
// 마지막 결과 다시 쓰기, 끄는 동안 확인한 모양만 보여 주기(TailDrag), 놓은 뒤 뒤에서 도는 계산, 다리를 바꾼 몸(TailLimitBody)으로 바꾸기를 맡는다. 화면과 로더를 모른다.
// 결과와 작업이 모두 이 안에 있어, 버린 뒤 늦게 끝난 계산이 새 모델에 섞이지 않는다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>꼬리 정점과 몸 정점 구분. 조절 전 서 있는 자세에서 한 번 정한다</summary>
public sealed class TailSurface
{
    // 꼬리 끝 정점 / 몸 정점 판정 기준.
    // 꼬리 끝이 등에 붙은 모델(Meshy)은 붙은 부분의 메시가 하나로 이어져 있고 그 띠의 정점은 꼬리와 몸 가중치가 섞여 있다.
    // 예전 기준(끝 뼈 0.5 이상 vs 꼬리 0.01 미만)은 이 띠를 양쪽에서 모두 빼서 붙어 있어도 3.6cm로 나왔다 (12/10 Play).
    // 지금 기준: 꼬리 가중치 0.5 이상 vs 0.5 미만 = 각 정점을 더 많이 따르는 쪽으로 나눔.
    // GLB 바인드 포즈 분석: Meshy 0.4% (붙음), SampleDog 11.2% (떨어짐)
    public const float TipMinWeight = 0.5f;
    public const float BodyMaxTailWeight = 0.5f;

    /// <summary>조절 전 서 있는 자세. 좌표는 측정 기준(DogRoot) 로컬이고, 정점은 renderers 순서</summary>
    public struct Rest
    {
        public List<Vector3> Points;
        public List<float> TailWeights;
        public Vector3 TailRoot, Forward;
        public float FirstSegment;     // 꼬리 첫 마디 길이
        public float BodyLength;
    }

    public DogTailClearance.Skin[] Skins { get; private set; }
    public Transform[] Tail { get; private set; }
    /// <summary>조절 전 몸 길이 (비율의 기준)</summary>
    public float BodyLength { get; private set; }
    public int TipCount { get; private set; }
    public int BodyCount { get; private set; }
    private int[] starts;              // 스킨별 첫 정점의 순번
    private bool[] isTip, isBody;
    private Rest rest;

    private TailSurface() { }

    public bool IsTip(int skin, int index) => isTip[starts[skin] + index];
    public bool IsBody(int skin, int index) => isBody[starts[skin] + index];

    /// <summary>뼈가 rest와 같은 자세일 때 부른다. 정점 수가 rest와 다르면 null</summary>
    public static TailSurface Build(Renderer[] renderers, DogBoneMap map, Matrix4x4 toFrame, Rest rest)
    {
        var tail = map.Tail;
        var skins = new List<DogTailClearance.Skin>();
        var starts = new List<int>();
        int count = 0;
        foreach (var r in renderers)
        {
            var mesh = GlbRuntimeLoader.GetSourceMesh(r);
            if (mesh == null || !mesh.isReadable) continue;
            int start = count;
            count += mesh.vertexCount;
            if (r is not SkinnedMeshRenderer smr || smr.bones.Length == 0 ||
                mesh.bindposes.Length != smr.bones.Length || mesh.boneWeights.Length != mesh.vertexCount) continue;
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            skins.Add(new DogTailClearance.Skin
            {
                Vertices = mesh.vertices, Bones = smr.bones, Bindposes = mesh.bindposes,
                Weights = Array.ConvertAll(mesh.boneWeights, w => GlbRuntimeLoader.RenderedWeights(w, weightCount)),
            });
            starts.Add(start);
        }
        if (count != rest.Points.Count) { Debug.LogWarning($"[GlbLoader] 꼬리 한계: 정점 수가 달라 재지 않습니다 ({count}/{rest.Points.Count})"); return null; }

        // 꼬리: 첫 마디를 뺀 나머지(첫 마디는 몸에 붙은 자리). 몸: 뿌리 둘레와 뿌리보다 뒤쪽을 뺀 나머지.
        // 꼬리가 닿을 수 없을 만큼 먼 정점(머리, 앞다리)도 뺀다
        var s = new TailSurface
        {
            Skins = skins.ToArray(), Tail = tail, starts = starts.ToArray(), rest = rest, BodyLength = Mathf.Max(rest.BodyLength, 1e-6f),
            isTip = new bool[count], isBody = new bool[count],
        };
        float chain = 0f, tipRadius = 0f;
        for (int i = 1; i < tail.Length; i++)
            chain += toFrame.MultiplyVector(tail[i].position - tail[i - 1].position).magnitude;
        var last = toFrame.MultiplyPoint3x4(map.TailTip.position);
        for (int k = 0; k < s.Skins.Length; k++)
        {
            var movable = Array.ConvertAll(s.Skins[k].Bones, b => b != null && map.IsTail(b) && (tail.Length == 1 || b != tail[0]) ? 1f : 0f);
            for (int i = 0; i < s.Skins[k].Vertices.Length; i++)
            {
                var w = s.Skins[k].Weights[i];
                int id = starts[k] + i;
                s.isTip[id] = movable[w.boneIndex0] * w.weight0 + movable[w.boneIndex1] * w.weight1 +
                              movable[w.boneIndex2] * w.weight2 + movable[w.boneIndex3] * w.weight3 >= TipMinWeight;
                if (s.isTip[id]) tipRadius = Mathf.Max(tipRadius, (rest.Points[id] - last).magnitude);
            }
        }
        float reach = chain * DogTailLimits.MaxLength + tipRadius + s.BodyLength * 0.15f;
        for (int id = 0; id < count; id++)
        {
            if (s.isTip[id] || rest.TailWeights[id] >= BodyMaxTailWeight) continue;
            var fromRoot = rest.Points[id] - rest.TailRoot;
            float d = fromRoot.magnitude;
            s.isBody[id] = d > rest.FirstSegment && d < reach && Vector3.Dot(fromRoot, rest.Forward) >= 0f;
        }
        for (int k = 0; k < s.Skins.Length; k++)
            for (int i = 0; i < s.Skins[k].Vertices.Length; i++)
                if (s.IsTip(k, i)) s.TipCount++;
                else if (s.IsBody(k, i)) s.BodyCount++;
        return s;
    }

    /// <summary>로그용 자리: 조절 전 서 있는 자세에서 꼬리 뿌리 기준 (몸 길이 대비 %)</summary>
    public string Where(DogTailClearance.Hit h)
    {
        string At((int skin, int index) v)
        {
            var d = (rest.Points[starts[v.skin] + v.index] - rest.TailRoot) / BodyLength * 100f;
            return $"뿌리에서 {d.magnitude:0}% (앞 {Vector3.Dot(d, rest.Forward):+0;-0;0}, 위 {d.y:+0;-0;0})";
        }
        return $"{h.Pose}, 꼬리 {At(h.Tail)} - 몸 {At(h.Body)}";
    }

    /// <summary>확인용: 정점 자리(rest와 같은 순서)를 직접 받아 잰 꼬리-몸 거리 / 몸 길이. 안전 거리의 2배보다 멀면 무한대, 재지 못하면 NaN.
    /// 한계 계산(DogTailClearance)을 검사하는 값이므로 그쪽 계산을 가져다 쓰지 않는다</summary>
    /// <param name="scale">rest를 잰 뒤 몸이 커진 배율</param>
    public float MeasureDirect(List<Vector3> points, float scale, float safeRatio)
    {
        if (points.Count != isTip.Length) return float.NaN;
        var tips = new List<Vector3>();
        var body = new List<Vector3>();
        for (int i = 0; i < points.Count; i++)
        {
            if (isTip[i]) tips.Add(points[i]);
            else if (isBody[i]) body.Add(points[i]);
        }
        float length = BodyLength * scale;
        float dist = NearestDistance(tips, body, length * safeRatio, 3, out bool beyond);
        return beyond ? float.PositiveInfinity : dist / length;
    }

    // a의 점과 b의 점 사이 최소 거리. b를 cell 크기 격자에 넣고 a의 각 점 주변을 고리 모양으로 넓혀 가며 찾는다 (정확한 값).
    // maxRings 고리 안에 없으면 beyond = true이고 (maxRings - 1) x cell을 돌려준다 (실제 거리는 그 이상)
    private static float NearestDistance(List<Vector3> a, List<Vector3> b, float cell, int maxRings, out bool beyond)
    {
        var grid = new Dictionary<Vector3Int, List<Vector3>>();
        Vector3Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
        foreach (var p in b)
        {
            var k = Key(p);
            if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<Vector3>();
            list.Add(p);
        }

        float bestSq = float.MaxValue;
        foreach (var p in a)
        {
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
                    foreach (var q in list) bestSq = Mathf.Min(bestSq, (p - q).sqrMagnitude);
                }
            }
        }
        // 고리 maxRings까지 다 봤으므로 (maxRings - 1) x cell 안의 점은 모두 확인됨. 그 안에 없으면 그 이상
        float limit = (maxRings - 1) * cell;
        beyond = bestSq > limit * limit;
        return beyond ? limit : Mathf.Sqrt(bestSq);
    }
}

public sealed class TailLimiter : IDisposable
{
    // 잰 자세들 사이에서 조금 더 가까워지는 만큼의 여유 (안전 거리 3% → 3.15%로 찾음)
    public const float SearchMargin = 1.05f;

    private readonly TailSurface surface;
    private readonly DogPoseSet poses;            // 다리 1.0의 자세. 다리를 바꾼 몸은 모두 여기서 만든다
    private readonly Func<DogTailClearance, float, TailLimitSolver> createSolver;
    private readonly float safeRatio, minWagScale, minWagAngle;
    private readonly float[] zeroAngles;
    private TailLimitBody body;                   // 지금 몸. 다리를 끄는 동안과 만드는 동안에는 고른 다리와 다를 수 있다
    private Task<TailLimitBody> building;         // 뒤에서 만드는 몸
    private float buildingLeg;
    private CancellationTokenSource cancelBuild;
    private Task<TailLimitSolver.Result> task;    // 슬라이더를 놓은 뒤 뒤에서 도는 정확한 계산
    private CancellationTokenSource cancel;
    private (TailAdjust tail, float leg) taskInput;
    private Outcome last;                         // 마지막으로 정확히 계산한 값과 그 결과
    private bool dragging, bodyIsNew;             // 끄는 중 / 끄는 동안 몸이 바뀌어 다시 물어봐야 함
    private float dragLeg;

    private sealed class Outcome
    {
        public TailAdjust Tail;
        public float Leg;
        public TailLimitSolver.Result Result;
        public bool LegTooClose;
    }

    /// <summary>지금 값에서 안 닿는 흔들기 배율. 끄는 동안에는 가장 작은 배율</summary>
    public float WagScale { get; private set; } = 1f;
    /// <summary>모든 자세의 꼬리-몸 최소 거리 / 몸 길이. 안전 거리보다 멀면 무한대</summary>
    public float Ratio { get; private set; } = float.NaN;
    /// <summary>다리 비율 때문에 조절 0인 꼬리도 다리 1.0일 때보다 몸에 가까움</summary>
    public bool LegTooClose { get; private set; }
    public int PoseCount { get; }

    /// <summary>만들면서 조절 전 거리까지 잰다 (수백 ms)</summary>
    /// <param name="wag">코드 idle의 꼬리 흔들기</param>
    /// <param name="wagAngle">꼬리 전체 흔들기 각도 (배율 1)</param>
    /// <param name="cache">다리 1.0에서만 쓴다</param>
    public TailLimiter(TailSurface surface, DogPoseSet poses, TailPart tail, DogTailClearance.WagRotation wag,
        float wagAngle, float minWagScale, float safeRatio, TailLimitCache cache)
    {
        this.surface = surface;
        this.poses = poses;
        this.safeRatio = safeRatio;
        this.minWagScale = minWagScale;
        minWagAngle = wagAngle * minWagScale;
        PoseCount = poses.Poses.Count;
        int bones = tail.Limits.BoneCount;
        float maxCurl = tail.Limits.MaxCurl;
        zeroAngles = new float[bones];
        var angles = tail.AngleFunction();
        var settings = new TailLimitSolver.Settings
        {
            WagAngle = wagAngle, MinWagScale = minWagScale, SafeRatio = safeRatio, BodyLength = surface.BodyLength,
        };
        createSolver = (c, leg) => new TailLimitSolver(c, angles, bones, maxCurl, settings, leg == 1f ? cache : null);
        var clearance = new DogTailClearance(poses, surface.Tail, surface.Skins, tail.Axes, surface.BodyLength * safeRatio * SearchMargin, wag, surface.IsTip, surface.IsBody);
        clearance.SetFloors(zeroAngles, minWagAngle);
        body = new TailLimitBody(1f, clearance, createSolver(clearance, 1f), zeroAngles, minWagAngle, -1);
        Limit(TailAdjust.None, 1f);
    }

    /// <summary>안 닿는 값으로 줄이고 흔들기 폭도 정한다. 끝날 때까지 기다린다</summary>
    /// <param name="leg">다리 비율</param>
    public TailAdjust Limit(TailAdjust wanted, float leg)
    {
        CancelSolve();
        StopDrag();
        if (Reuse(wanted, leg)) return last.Result.Value;
        AdoptBuilt();
        if (body.LegRatio != leg)
        {
            CancelBuild();
            Swap(Build(body, leg, -1, CancellationToken.None));
        }
        Use(wanted, leg, body.Solver.Solve(wanted));
        return last.Result.Value;
    }

    /// <summary>끄는 동안 보여 줄 값. 기다리지 않고, 안 닿는 것을 확인한 마지막 모양을 준다. 고른 값은 뒤에서 확인하며 HasNewPreview가 켜지면 다시 부른다.
    /// 흔들기는 한계를 찾을 때와 같은 가장 작은 폭으로 줄여 둔다 (idle을 다시 만드는 일도 처음 한 번뿐). 고른 다리의 몸이 아직 없으면 보이는 모양을 그대로 둔다</summary>
    /// <param name="shown">지금 보이는 값</param>
    public TailAdjust Preview(TailAdjust wanted, float leg, TailAdjust shown)
    {
        CancelSolve();
        AdoptBuilt();
        if (building != null && buildingLeg != leg) CancelBuild();   // 꼬리만 끌면 몸은 계속 만든다
        StopDragIfOther(leg);
        if (Reuse(wanted, leg))
        {
            StopDrag();
            return last.Result.Value;
        }
        WagScale = minWagScale;
        dragging = true;
        dragLeg = leg;
        bodyIsNew = false;
        if (body.LegRatio != leg) return shown;
        body.Solver.Pause();   // 칸 채우기가 확인을 늦추지 않게
        body.Drag.Ask(wanted);
        return body.Drag.Take() ?? shown;
    }

    /// <summary>끄는 동안 새로 확인한 모양이 있음. 손이 멈춰 있어도 들어오므로 매 프레임 보고, 켜져 있으면 같은 값으로 Preview를 다시 부른다</summary>
    public bool HasNewPreview => dragging && body.LegRatio == dragLeg && (bodyIsNew || body.Drag.HasNew);

    /// <summary>끄는 동안 고른 꼬리 값을 아직 확인하는 중이라 보이는 모양이 늦음</summary>
    public bool IsChecking => dragging && (body.LegRatio == dragLeg ? bodyIsNew || body.Drag.HasNew || body.Drag.IsBusy : building != null);

    /// <summary>뒤에서 정확히 계산하기 시작한다. 다리가 바뀌었으면 몸부터 만든다. 마지막 계산과 같은 값이면 시작하지 않고 false (Limit이 그 결과를 바로 준다)</summary>
    public bool StartSolve(TailAdjust wanted, float leg)
    {
        CancelSolve();
        StopDrag();
        if (HasResultFor(wanted, leg)) return false;
        AdoptBuilt();
        taskInput = (wanted, leg);
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        if (body.LegRatio == leg)
        {
            CancelBuild();
            task = body.Solver.SolveAsync(wanted, token);
            return true;
        }
        StartBuild(leg);
        var built = building;
        task = Task.Run(async () => await (await built).Solver.SolveAsync(wanted, token));
        return true;
    }

    /// <summary>StartSolve 계산이 아직 끝나지 않았음</summary>
    public bool IsSolving => task != null;

    /// <summary>매 프레임 부른다. 뒤에서 돌던 계산이 끝났으면 결과를 넣고 true. 실패했으면 결과 없이 true (Limit이 다시 계산한다)</summary>
    public bool TryFinish()
    {
        bool solved = task is { IsCompleted: true };   // 먼저 본다: 계산이 끝났으면 몸도 다 만들어져 있다
        AdoptBuilt();
        if (!solved) return false;
        var done = task;
        task = null;
        if (done.Status == TaskStatus.RanToCompletion) Use(taskInput.tail, taskInput.leg, done.Result);
        else if (done.Exception != null) Debug.LogException(done.Exception);
        return true;
    }

    /// <summary>조절 패널이 열려 있는 동안 부른다. 끌 때 보여 줄 들기별 최대 말림을 뒤에서 미리 구해 둔다. 고른 다리의 몸이 없으면 몸부터 만든다</summary>
    public void Warm(TailAdjust now, float leg)
    {
        if (task != null) return;
        if (body.LegRatio == leg) body.Solver.Warm(now);
        else StartBuild(leg);
    }

    /// <summary>뒤에서 도는 계산을 모두 그만두게 한다</summary>
    public void Dispose()
    {
        CancelSolve();
        CancelBuild();
        StopDrag();
        body.Dispose();
    }

    public string Describe(string what)
    {
        string gap = float.IsInfinity(Ratio) ? $"{safeRatio * 100f:0.0}% 이상" : $"{Ratio * 100f:0.0}% ({surface.Where(last.Result.Closest)})";
        return $"꼬리-몸 최소 거리 ({what}, 모든 자세): 몸 길이의 {gap}, 안전 {safeRatio * 100f:0.0}%, 흔들기 폭 x{WagScale:0.00}" +
               (last.Result.Blocked.Pose != null ? $"\n  한계를 정한 자리: {surface.Where(last.Result.Blocked)}" : "");
    }

    /// <summary>확인용. 이 클래스의 한계 계산과 따로 잰다 (TailSurface.MeasureDirect)</summary>
    public float MeasureDirect(List<Vector3> points, float scale) => surface.MeasureDirect(points, scale, safeRatio);

    private bool HasResultFor(TailAdjust wanted, float leg) => last != null && last.Leg == leg && last.Tail.SameAs(wanted);

    // 꼬리와 다리 값이 마지막 계산과 같으면 (머리만 바꿨거나 끌었다가 되돌림) 그 결과를 흔들기 폭과 거리까지 모두 다시 쓴다
    private bool Reuse(TailAdjust wanted, float leg)
    {
        if (!HasResultFor(wanted, leg)) return false;
        Show(last);
        return true;
    }

    // 지금 몸이 이 다리의 몸일 때만 부른다
    private void Use(TailAdjust tail, float leg, TailLimitSolver.Result result) =>
        Show(last = new Outcome { Tail = tail, Leg = leg, Result = result, LegTooClose = body.LegTooClose });

    private void Show(Outcome o)
    {
        WagScale = o.Result.WagScale;
        Ratio = o.Result.Ratio;
        LegTooClose = o.LegTooClose;
        if (body.LegRatio == o.Leg) body.Drag.Reset(o.Result.Value);   // 다음에 끌 때 지금 보이는 모양에서 시작한다
    }

    private void StopDrag()
    {
        dragging = bodyIsNew = false;
        body.Drag.Stop();
    }

    private void StopDragIfOther(float leg)
    {
        if (dragging && dragLeg != leg) StopDrag();
    }

    private void CancelSolve()
    {
        if (task == null) return;
        cancel.Cancel();
        task = null;
    }

    // ---------- 다리를 바꾼 몸 ----------

    // 뒤에서도 부른다. from에서는 바뀌지 않는 것(정점 구분, 다리 1.0의 기준 거리)만 가져온다
    private TailLimitBody Build(TailLimitBody from, float leg, int threads, CancellationToken token)
    {
        var clearance = from.Clearance.WithPoses(poses.WithLeg(leg), threads, token);
        token.ThrowIfCancellationRequested();
        return new TailLimitBody(leg, clearance, createSolver(clearance, leg), zeroAngles, minWagAngle, threads);
    }

    private void StartBuild(float leg)
    {
        if (building != null && buildingLeg == leg) return;
        CancelBuild();
        body.Solver.Pause();
        buildingLeg = leg;
        cancelBuild = new CancellationTokenSource();
        var token = cancelBuild.Token;
        var from = body;
        building = Task.Run(() => Build(from, leg, TailLimitSolver.BackgroundThreads, token));
    }

    // 다 만든 몸이 있으면 지금 몸과 바꾼다. 그때까지는 두 벌이 함께 있다
    private void AdoptBuilt()
    {
        if (building is not { IsCompleted: true }) return;
        var done = building;
        building = null;
        if (done.Status == TaskStatus.RanToCompletion) Swap(done.Result);
        else if (done.Exception != null && task == null) Debug.LogException(done.Exception);   // 계산이 기다리고 있었으면 TryFinish가 적는다
    }

    private void Swap(TailLimitBody next)
    {
        body.Dispose();
        body = next;
        bodyIsNew = dragging;
        if (last != null && last.Leg == next.LegRatio) next.Drag.Reset(last.Result.Value);
        if (next.LegTooClose) Debug.LogWarning($"[GlbLoader] TOO CLOSE (leg): {next.DescribeLeg(surface.BodyLength)}");
    }

    private void CancelBuild()
    {
        if (building == null) return;
        cancelBuild.Cancel();
        building = null;
    }
}
