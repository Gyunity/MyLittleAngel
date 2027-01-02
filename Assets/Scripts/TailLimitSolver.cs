// 29일차: 꼬리 조절값 → 안 닿는 값·흔들기 폭 찾기. GlbRuntimeLoader.TailClearance.cs에 있던 계산을 그대로 옮긴 것이라 결과가 같다.
// 뼈나 컴포넌트를 읽지 않으므로 뒤에서(다른 스레드) 돌릴 수 있다. 폰에서는 한 번에 수백 ms가 걸려 슬라이더를 끄는 동안 부르면 화면이 멈춘다.
//   Solve: 정확한 계산. 불러올 때(바로)와 슬라이더를 놓았을 때(뒤에서)
//   TryEstimate: 끄는 동안의 어림값. 들기 5도·길이 0.1 간격으로 미리 구한 최대 말림을 쓴다. 확인한 값이 아니라 TailDrag가 IsSafe로 확인하고 보여 준다
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class TailLimitSolver : IDisposable
{
    /// <summary>조절값(제한 안) → 뼈마다 각도와 길이 배율. 뒤에서 불러도 되는 함수여야 한다</summary>
    public delegate void GetAngles(TailAdjust v, float[] result, out float length);

    public sealed class Result
    {
        public TailAdjust Value;               // 안 닿게 줄인 값
        public float WagScale = 1f;            // 이 값에서 안 닿는 가장 큰 흔들기 배율
        public float Ratio;                    // 모든 자세의 꼬리-몸 최소 거리 / 몸 길이
        public DogTailClearance.Hit Closest;   // 가장 가까운 쌍
        public DogTailClearance.Hit Blocked;   // 더 못 말게 막는 쌍 (줄이지 않았으면 Pose가 null)
    }

    public struct Settings
    {
        public float WagAngle;        // 꼬리 전체 흔들기 각도 (배율 1)
        public float MinWagScale;
        public float SafeRatio;
        public float BodyLength;
    }

    private const int SearchSteps = 8;   // 말림 135도를 약 0.5도까지 좁힘
    public const float LiftStep = 5f, LengthStep = 0.1f;
    private const double SaveEverySeconds = 5;

    private readonly DogTailClearance clearance;
    private readonly GetAngles getAngles;
    private readonly int boneCount;
    private readonly float maxCurl;
    private readonly Settings settings;
    private readonly CancellationTokenSource disposed = new();

    // (들기 칸, 길이 칸) → 그 자리에서 끝까지 말았을 때의 결과
    private readonly Dictionary<(int lift, int length), TailAdjust> cells = new();
    private List<(int lift, int length)> wantedCells = new();   // 지금 슬라이더 자리를 둘러싼 칸 (가장 먼저 채움)
    private readonly TailLimitCache cache;
    private readonly Task loadCache;           // 저장된 칸을 읽는 중 (끝날 때까지 새로 구하지 않음)
    private Task fill;
    private CancellationTokenSource cancelFill;
    private volatile bool holdFill;            // 정확한 계산이 기다리지 않게 칸 채우기를 멈춤

    public TailLimitSolver(DogTailClearance clearance, GetAngles getAngles, int boneCount, float maxCurl, Settings settings, TailLimitCache cache = null)
    {
        this.clearance = clearance;
        this.getAngles = getAngles;
        this.boneCount = boneCount;
        this.maxCurl = maxCurl;
        this.settings = settings;
        this.cache = cache;
        if (cache == null) return;
        loadCache = Task.Run(() =>
        {
            var saved = cache.Load();
            lock (cells)
                foreach (var (key, v) in saved) cells[key] = v;
        });
    }

    /// <summary>뒤에서 도는 계산을 그만두게 한다 (모델을 바꿀 때)</summary>
    public void Dispose() => disposed.Cancel();

    /// <summary>안 닿는 값으로 줄이고 흔들기 폭도 정한다. 같은 입력이면 언제나 같은 결과</summary>
    /// <param name="threads">함께 쓸 스레드 수. -1이면 제한 없음</param>
    public Result Solve(TailAdjust wanted, int threads = -1, CancellationToken cancel = default)
    {
        var run = new Run(this, threads, cancel);
        var v = run.Limit(wanted);
        var result = new Result { Value = v, Blocked = v.SameAs(wanted) ? default : run.Blocked };
        run.Wag(v, result);
        return result;
    }

    /// <summary>뒤에서 Solve. 그동안 어림값 칸 채우기는 쉰다</summary>
    public Task<Result> SolveAsync(TailAdjust wanted, CancellationToken cancel)
    {
        holdFill = true;
        return Task.Run(() =>
        {
            using var link = CancellationTokenSource.CreateLinkedTokenSource(cancel, disposed.Token);
            return Solve(wanted, BackgroundThreads, link.Token);
        });
    }

    // 화면 그리기와 다투지 않게 줄여 쓴다. 폰은 AR 추적도 함께 돌아 고정한 수를 쓴다 (3-3에서 폰으로 재서 정한다)
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
    private static int DefaultThreads => 2;
    private static int FillThreads => 1;
#else
    private static int DefaultThreads => Mathf.Max(1, Environment.ProcessorCount / 2);
    private static int FillThreads => Mathf.Max(1, Environment.ProcessorCount / 4);
#endif

#pragma warning disable UAC0009   // DogTiming.cs 참고
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>폰에서 스레드 수를 바꿔 재 보는 시험용 (DogTiming). 0이면 기본. AR과 방을 오가도 남고 앱을 켤 때 기본으로 돌아간다. 결과 값은 스레드 수와 관계없이 같다</summary>
    public static int TestThreads { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetTestThreads() => TestThreads = 0;

    public static int BackgroundThreads => TestThreads > 0 ? TestThreads : DefaultThreads;
#else
    public static int BackgroundThreads => DefaultThreads;
#endif
#pragma warning restore UAC0009

    /// <summary>칸 채우기를 쉰다. 구하던 칸은 버리고, 다음 Warm에서 이어 간다</summary>
    public void Pause()
    {
        if (holdFill) return;
        holdFill = true;
        lock (cells) cancelFill?.Cancel();
    }

    /// <summary>가장 작은 흔들기 폭에서 모든 자세가 거리를 지키는지. 뒤에서 부른다</summary>
    public bool IsSafe(TailAdjust v) => new Run(this, BackgroundThreads, disposed.Token).IsSafe(v, settings.MinWagScale);

    /// <summary>Solve와 같은 방법으로 안 닿게 줄인 값. 흔들기 폭은 구하지 않는다. 뒤에서 부른다</summary>
    public TailAdjust Limit(TailAdjust wanted, CancellationToken cancel)
    {
        using var link = CancellationTokenSource.CreateLinkedTokenSource(cancel, disposed.Token);
        return new Run(this, BackgroundThreads, link.Token).Limit(wanted);
    }

    /// <summary>조절 패널이 열려 있는 동안 부른다: 지금 길이에서 들기별 최대 말림을 뒤에서 미리 채운다 (이미 돌고 있거나 다 찼으면 아무것도 안 함)</summary>
    public void Warm(TailAdjust now)
    {
        holdFill = false;
        lock (cells) StartFill(Around(now));
    }

    /// <summary>미리 구한 칸으로 어림한 한계. 둘러싼 칸을 모두 알 때만 준다. 칸 사이는 확인한 적이 없으므로 IsSafe로 확인하고 쓴다</summary>
    public bool TryEstimate(TailAdjust wanted, out TailAdjust value)
    {
        value = wanted;
        lock (cells)
        {
            foreach (var key in Around(wanted))
            {
                if (!cells.TryGetValue(key, out var c)) return false;
                // 말림이 없어도 닿아 들기까지 줄인 칸이면 그 칸의 값을 그대로 쓴다
                bool straightTouches = c.Lift != key.lift * LiftStep;
                if (straightTouches && (value.Curl > 0f || Mathf.Abs(c.Lift) < Mathf.Abs(value.Lift))) value = c;
                else if (!straightTouches && c.Curl < value.Curl) value = value.WithCurl(c.Curl);
            }
        }
        return true;
    }

    // 값을 둘러싼 칸들 (가까운 것부터)
    private static List<(int lift, int length)> Around(TailAdjust v)
    {
        float a = v.Lift / LiftStep, b = v.Length / LengthStep;
        var keys = new List<(int, int)>();
        foreach (int i in Sides(a))
            foreach (int k in Sides(b)) keys.Add((i, k));
        return keys;
    }

    private static int[] Sides(float x)
    {
        int near = Mathf.RoundToInt(x);
        if (Mathf.Abs(x - near) < 0.01f) return new[] { near };
        return new[] { near, near > x ? near - 1 : near + 1 };
    }

    // lock(cells) 안에서 부른다. 한 번에 하나만 돌고, 도는 중에는 자리만 새로 알려 준다
    private void StartFill(List<(int lift, int length)> keys)
    {
        wantedCells = keys;
        if (loadCache is { IsCompleted: false }) return;   // 다음 프레임에 다시 불린다
        if ((fill != null && !fill.IsCompleted) || disposed.IsCancellationRequested || NextCell() == null) return;
        cancelFill = CancellationTokenSource.CreateLinkedTokenSource(disposed.Token);
        var token = cancelFill.Token;
        fill = Task.Run(() =>
        {
            var unsaved = System.Diagnostics.Stopwatch.StartNew();
            bool added = false;
            try
            {
                while (!holdFill)
                {
                    (int lift, int length)? key;
                    lock (cells) key = NextCell();
                    if (key == null) break;
                    var run = new Run(this, FillThreads, token);
                    var v = run.Limit(new TailAdjust(key.Value.lift * LiftStep, maxCurl, key.Value.length * LengthStep));
                    lock (cells) cells[key.Value] = v;
                    added = true;
                    if (unsaved.Elapsed.TotalSeconds < SaveEverySeconds) continue;
                    SaveCells();   // 폰에서는 오래 걸리므로 중간에 앱이 꺼져도 남게
                    added = false;
                    unsaved.Restart();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Debug.LogException(e); }
            if (added) SaveCells();
        });
    }

    private void SaveCells()
    {
        if (cache == null) return;
        Dictionary<(int lift, int length), TailAdjust> copy;
        lock (cells) copy = new(cells);
        cache.Save(copy);
    }

    // lock(cells) 안에서 부른다. 슬라이더 자리를 둘러싼 칸 → 같은 길이에서 들기가 가까운 칸 순. 다 찼으면 null
    private (int lift, int length)? NextCell()
    {
        foreach (var key in wantedCells) if (!cells.ContainsKey(key)) return key;
        var at = wantedCells[0];
        int min = Mathf.RoundToInt(DogTailLimits.MinLift / LiftStep), max = Mathf.RoundToInt(DogTailLimits.MaxLift / LiftStep);
        for (int d = 1; d <= max - min; d++)
            foreach (int lift in new[] { at.lift - d, at.lift + d })
                if (lift >= min && lift <= max && !cells.ContainsKey((lift, at.length))) return (lift, at.length);
        return null;
    }

    // 계산 한 번 (각도 배열을 따로 써서 동시에 돌아도 섞이지 않음)
    private sealed class Run
    {
        private readonly TailLimitSolver o;
        private readonly float[] angles;
        private readonly int threads;
        private readonly CancellationToken cancel;
        public DogTailClearance.Hit Blocked;

        public Run(TailLimitSolver owner, int threads, CancellationToken cancel)
        {
            o = owner;
            this.threads = threads;
            this.cancel = cancel;
            angles = new float[owner.boneCount];
        }

        public bool IsSafe(TailAdjust v, float wagScale)
        {
            cancel.ThrowIfCancellationRequested();
            o.getAngles(v, angles, out float length);
            if (o.clearance.IsSafe(angles, length, o.settings.WagAngle * wagScale, threads, out var hit)) return true;
            Blocked = hit;
            return false;
        }

        public TailAdjust Limit(TailAdjust wanted)
        {
            float minWag = o.settings.MinWagScale;
            if (IsSafe(wanted, minWag)) return wanted;
            // 들기와 길이는 고른 대로 두고 말림부터 줄인다
            var straight = wanted.WithCurl(0f);
            if (IsSafe(straight, minWag)) return straight.WithCurl(Largest(wanted.Curl, c => straight.WithCurl(c)));
            // 말림이 없어도 닿으면 들기와 길이도 조절 전 쪽으로 되돌린다
            TailAdjust Scaled(float k) => new(straight.Lift * k, 0f, Mathf.Lerp(1f, straight.Length, k));
            return Scaled(Largest(1f, Scaled));
        }

        // 0(안전하다고 보는 값)에서 max 사이에서 안 닿는 가장 큰 값. 돌려주는 값은 항상 직접 확인한 값이다
        private float Largest(float max, Func<float, TailAdjust> make)
        {
            float lo = 0f, hi = max;
            for (int i = 0; i < SearchSteps; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (IsSafe(make(mid), o.settings.MinWagScale)) lo = mid; else hi = mid;
            }
            return lo;
        }

        // 이 값에서 안 닿는 가장 큰 흔들기 배율과, 그때 모든 자세에서 가장 가까운 거리
        public void Wag(TailAdjust v, Result result)
        {
            float min = o.settings.MinWagScale, safe = o.settings.SafeRatio, scale = 1f;
            var blocked = Blocked;   // 말림을 막은 자리만 남긴다
            if (!IsSafe(v, 1f))
            {
                float lo = min, hi = 1f;
                for (int i = 0; i < 5; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (IsSafe(v, mid)) lo = mid; else hi = mid;
                }
                scale = lo;
            }
            Blocked = blocked;
            float ratio = MinRatio(v, scale, result);
            // 원래 몸에 붙은 꼬리는 흔들어도 더 가까워지지 않는 것으로 나올 수 있어, 거리로 정하던 예전 배율도 함께 건다
            if (ratio < safe)
            {
                scale = Mathf.Min(scale, Mathf.Lerp(min, 1f, ratio / safe));
                ratio = MinRatio(v, scale, result);
            }
            result.WagScale = scale;
            result.Ratio = ratio;
        }

        private float MinRatio(TailAdjust v, float wagScale, Result result)
        {
            cancel.ThrowIfCancellationRequested();
            o.getAngles(v, angles, out float length);
            result.Closest = o.clearance.Closest(angles, length, o.settings.WagAngle * wagScale, threads);
            return result.Closest.Distance / o.settings.BodyLength;
        }
    }
}
