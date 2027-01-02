// "꼬리가 어디서든 몸에 안 닿음" 한계. 자세 묶음(DogPoseSet) 하나에 하나씩 만들고, 모델이 바뀌면 버리고 새로 만든다.
// 들기·말림·길이를 줄이고 흔들기 폭도 같은 기준으로 줄인다. 계산은 TailLimitSolver가 하고, 여기서는
// 마지막 결과 다시 쓰기, 끄는 동안 확인한 모양만 보여 주기(TailDrag), 놓은 뒤 뒤에서 도는 계산, 다리를 바꾼 몸(TailLimitBody)으로 바꾸기를 맡는다. 화면과 로더를 모른다.
// 결과와 작업이 모두 이 안에 있어, 버린 뒤 늦게 끝난 계산이 새 모델에 섞이지 않는다.
// 만들 때는 계산하지 않는다. 첫 StartSolve나 Limit이 몸을 만든다 (불러올 때는 StartSolve로 뒤에서).
// 저장된 결과로 열면(FindSaved → Restore) 몸 없이 그 모양을 보여 주고, 조절 패널을 열거나 꼬리를 끌 때 뒤에서 몸을 만든다. 그때까지는 저장된 모양에 머문다.
// 계산이 실패하면 꼬리를 조절 전 모양과 가장 작은 흔들기로 보여 준다. 고른 값은 부르는 쪽(DogBodyAdjuster.Values)에 그대로 있고, 다음 StartSolve에서 다시 계산한다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class TailLimiter : IDisposable
{
    // 잰 자세들 사이에서 조금 더 가까워지는 만큼의 여유 (안전 거리 3% → 3.15%로 찾음)
    public const float SearchMargin = 1.05f;

    private readonly TailSurface surface;
    private readonly DogPoseSet poses;            // 다리 1.0의 자세. 다리를 바꾼 몸은 모두 여기서 만든다
    private readonly Func<DogTailClearance, float, TailLimitSolver> createSolver;
    private readonly float safeRatio, minWagScale, minWagAngle;
    private readonly float[] zeroAngles;
    private readonly DogTailClearance shape;      // 정점만 나눈 것. 자세는 first에서 붙인다
    private readonly TailResultCache results;     // 마지막 결과 저장. 없으면 null
    private readonly CancellationTokenSource disposed = new();
    private Task<DogTailClearance> first;         // 다리 1.0에서 지켜야 할 거리를 정한 것. 몸이 생기면 버린다
    private TailLimitBody body;                   // 지금 몸. 처음 만들기 전에는 null. 다리를 끄는 동안과 만드는 동안에는 고른 다리와 다를 수 있다
    private Task<TailLimitBody> building;         // 뒤에서 만드는 몸
    private float buildingLeg;
    private CancellationTokenSource cancelBuild;
    private Task<TailLimitSolver.Result> task;    // 슬라이더를 놓은 뒤 뒤에서 도는 정확한 계산
    private CancellationTokenSource cancel;
    private (TailAdjust tail, float leg) taskInput;
    private Outcome last;                         // 마지막으로 정확히 계산한 값과 그 결과
    private bool dragging, bodyIsNew;             // 끄는 중 / 끄는 동안 몸이 바뀌어 다시 물어봐야 함
    private float dragLeg;
    private (TailAdjust tail, float leg)? failed; // 계산에 실패한 값. 다시 놓을 때까지 다시 계산하지 않는다

    /// <summary>고른 값 하나를 정확히 계산한 결과</summary>
    public sealed class Outcome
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

    /// <summary>뼈를 읽으므로 화면 쪽에서 만든다. 거리는 재지 않는다</summary>
    /// <param name="wag">코드 idle의 꼬리 흔들기</param>
    /// <param name="wagAngle">꼬리 전체 흔들기 각도 (배율 1)</param>
    /// <param name="cache">몸 모양이 원래대로일 때만 쓴다</param>
    /// <param name="results">마지막 결과를 저장하는 곳. 몸 모양과 관계없이 쓴다</param>
    public TailLimiter(TailSurface surface, DogPoseSet poses, TailPart tail, DogTailClearance.WagRotation wag,
        float wagAngle, float minWagScale, float safeRatio, TailLimitCache cache, TailResultCache results = null)
    {
        this.surface = surface;
        this.poses = poses;
        this.results = results;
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
        createSolver = (c, leg) => new TailLimitSolver(c, angles, bones, maxCurl, settings, TailLimitBody.Key(leg) == "" ? cache : null);
        shape = new DogTailClearance(poses.TailNodes, surface.Tail, surface.Skins, tail.Axes, surface.BodyLength * safeRatio * SearchMargin, wag, surface.IsTip, surface.IsBody);
    }

    /// <summary>이 값으로 계산해 저장한 결과를 뒤에서 찾는다. 없으면 null. 쓰려면 Restore</summary>
    public Task<Outcome> FindSaved(TailAdjust wanted, float leg)
    {
        if (results is not { Exists: true }) return Task.FromResult<Outcome>(null);
        return Task.Run(() => results.Find(wanted, TailLimitBody.Key(leg)) is { } s
            ? new Outcome { Tail = wanted, Leg = leg, Result = s.result, LegTooClose = s.legTooClose } : null);
    }

    /// <summary>FindSaved로 찾은 결과를 방금 계산한 것처럼 쓴다. 쓸 수 없으면 false (StartSolve로 계산한다)</summary>
    public bool Restore(Outcome saved)
    {
        if (saved == null || !surface.Has(saved.Result.Closest) || !surface.Has(saved.Result.Blocked)) return false;
        if (saved.LegTooClose) Debug.LogWarning("[GlbLoader] TOO CLOSE (leg): 저장된 결과. 다리는 고른 대로 둡니다");
        Show(last = saved);
        return true;
    }

    /// <summary>안 닿는 값으로 줄이고 흔들기 폭도 정한다. 끝날 때까지 기다린다. 계산이 실패하면 조절 전 모양</summary>
    /// <param name="leg">다리 비율</param>
    public TailAdjust Limit(TailAdjust wanted, float leg)
    {
        CancelSolve();
        StopDrag();
        if (Reuse(wanted, leg)) return last.Result.Value;
        if (failed is { } f && f.leg == leg && f.tail.SameAs(wanted)) return Fail(wanted, leg);
        try
        {
            AdoptBuilt();
            if (body == null || body.LegRatio != leg)
            {
                CancelBuild();
                Swap(Build(Source().GetAwaiter().GetResult(), leg, -1, CancellationToken.None));
            }
            Use(wanted, leg, body.Solver.Solve(wanted));
            return last.Result.Value;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return Fail(wanted, leg);
        }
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
        // 저장된 결과로 열고 바로 끌었으면 이제 몸을 만든다. 다 되면 저장된 모양에서 시작해 확인한 모양만 따라간다
        if (body == null && failed == null && last != null && last.Leg == leg) StartBuild(leg);
        if (body == null || body.LegRatio != leg) return shown;
        body.Solver.Pause();   // 칸 채우기가 확인을 늦추지 않게
        body.Drag.Ask(wanted);
        return body.Drag.Take() ?? shown;
    }

    /// <summary>끄는 동안 새로 확인한 모양이 있음. 손이 멈춰 있어도 들어오므로 매 프레임 보고, 켜져 있으면 같은 값으로 Preview를 다시 부른다</summary>
    public bool HasNewPreview => dragging && body != null && body.LegRatio == dragLeg && (bodyIsNew || body.Drag.HasNew);

    /// <summary>끄는 동안 고른 꼬리 값을 아직 확인하는 중이라 보이는 모양이 늦음</summary>
    public bool IsChecking => dragging && (body != null && body.LegRatio == dragLeg ? bodyIsNew || body.Drag.HasNew || body.Drag.IsBusy : building != null);

    /// <summary>뒤에서 정확히 계산하기 시작한다. 다리가 바뀌었으면 몸부터 만든다. 마지막 계산과 같은 값이면 시작하지 않고 false (Limit이 그 결과를 바로 준다)</summary>
    public bool StartSolve(TailAdjust wanted, float leg)
    {
        CancelSolve();
        StopDrag();
        if (HasResultFor(wanted, leg)) return false;
        failed = null;
        AdoptBuilt();
        taskInput = (wanted, leg);
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        if (body != null && body.LegRatio == leg)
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

    /// <summary>뒤에서 몸을 만드는 중 (다리를 바꿨거나 처음)</summary>
    public bool IsBuilding => building is { IsCompleted: false };

    /// <summary>끄는 중 (Preview를 부른 뒤 놓기 전)</summary>
    public bool IsDragging => dragging;

    /// <summary>StartSolve 계산이 아직 끝나지 않았음</summary>
    public bool IsSolving => task != null;

    /// <summary>StartSolve 계산이 끝나거나 실패하거나 버려질 때 끝난다 (예외 없음). 결과는 TryFinish로 넣는다</summary>
    public Task Solving => task != null ? Task.WhenAny(task) : Task.CompletedTask;

    /// <summary>매 프레임 부른다. 뒤에서 돌던 계산이 끝났으면 결과를 넣고 true. 실패했어도 true (Limit이 조절 전 모양을 준다)</summary>
    public bool TryFinish()
    {
        bool solved = task is { IsCompleted: true };   // 먼저 본다: 계산이 끝났으면 몸도 다 만들어져 있다
        AdoptBuilt();
        if (!solved) return false;
        var done = task;
        task = null;
        if (done.Status == TaskStatus.RanToCompletion) Use(taskInput.tail, taskInput.leg, done.Result);
        else
        {
            if (done.Exception != null) Debug.LogException(done.Exception);
            Fail(taskInput.tail, taskInput.leg);
        }
        return true;
    }

    /// <summary>조절 패널이 열려 있는 동안 부른다. 끌 때 보여 줄 들기별 최대 말림을 뒤에서 미리 구해 둔다. 고른 다리의 몸이 없으면 몸부터 만든다</summary>
    public void Warm(TailAdjust now, float leg)
    {
        if (task != null || failed != null) return;   // 실패했으면 다시 놓을 때까지 쉰다 (매 프레임 되풀이하지 않게)
        if (body != null && body.LegRatio == leg) body.Solver.Warm(now);
        else StartBuild(leg);
    }

    /// <summary>뒤에서 도는 계산을 모두 그만두게 한다</summary>
    public void Dispose()
    {
        CancelSolve();
        CancelBuild();
        StopDrag();
        disposed.Cancel();
        body?.Dispose();
    }

    public string Describe(string what)
    {
        if (last == null) return $"꼬리-몸 거리를 계산하지 못해 꼬리를 조절 전 모양으로 둡니다 ({what})";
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
    private void Use(TailAdjust tail, float leg, TailLimitSolver.Result result)
    {
        failed = null;
        Show(last = new Outcome { Tail = tail, Leg = leg, Result = result, LegTooClose = body.LegTooClose });
        results?.Save(tail, TailLimitBody.Key(leg), result, body.LegTooClose);
    }

    private TailAdjust Fail(TailAdjust tail, float leg)
    {
        failed = (tail, leg);
        last = null;
        WagScale = minWagScale;
        Ratio = float.NaN;
        LegTooClose = false;
        return TailAdjust.None;
    }

    private void Show(Outcome o)
    {
        WagScale = o.Result.WagScale;
        Ratio = o.Result.Ratio;
        LegTooClose = o.LegTooClose;
        if (body != null && body.LegRatio == o.Leg) body.Drag.Reset(o.Result.Value);   // 다음에 끌 때 지금 보이는 모양에서 시작한다
    }

    private void StopDrag()
    {
        dragging = bodyIsNew = false;
        body?.Drag.Stop();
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

    // 새 몸이 물려받을 것: 정점 구분과 다리 1.0의 기준 거리. 아직 몸이 없으면 뒤에서 다리 1.0으로 만든다
    private Task<DogTailClearance> Source()
    {
        if (body != null) return Task.FromResult(body.Clearance);
        if (first is null or { IsFaulted: true }) first = Task.Run(() =>
        {
            var c = shape.WithPoses(poses, TailLimitSolver.BackgroundThreads, disposed.Token);
            c.SetFloors(zeroAngles, minWagAngle, TailLimitSolver.BackgroundThreads, disposed.Token);
            return c;
        });
        return first;
    }

    // 뒤에서도 부른다
    private TailLimitBody Build(DogTailClearance source, float leg, int threads, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var set = poses.WithLeg(leg);
        var clearance = source.PoseSet == set ? source : source.WithPoses(set, threads, token);
        token.ThrowIfCancellationRequested();
        return new TailLimitBody(leg, clearance, createSolver(clearance, leg), zeroAngles, minWagAngle, threads);
    }

    private void StartBuild(float leg)
    {
        if (building != null && buildingLeg == leg) return;
        CancelBuild();
        body?.Solver.Pause();
        buildingLeg = leg;
        cancelBuild = new CancellationTokenSource();
        var token = cancelBuild.Token;
        var source = Source();
        building = Task.Run(async () => Build(await source, leg, TailLimitSolver.BackgroundThreads, token));
    }

    // 다 만든 몸이 있으면 지금 몸과 바꾼다. 그때까지는 두 벌이 함께 있다
    private void AdoptBuilt()
    {
        if (building is not { IsCompleted: true }) return;
        var done = building;
        building = null;
        if (done.Status == TaskStatus.RanToCompletion) Swap(done.Result);
        else if (done.Exception != null && task == null)   // 계산이 기다리고 있었으면 TryFinish가 맡는다
        {
            Debug.LogException(done.Exception);
            failed ??= (TailAdjust.None, buildingLeg);
        }
    }

    private void Swap(TailLimitBody next)
    {
        body?.Dispose();
        body = next;
        first = null;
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
