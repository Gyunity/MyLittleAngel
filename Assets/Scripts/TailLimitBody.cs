// 다리 비율 하나에 맞춘 몸(DogTailClearance)과 그 몸의 꼬리 한계 계산기. 다리를 바꾸면 TailLimiter가 통째로 새로 만들어 바꾼다.
// 조절하지 않은 꼬리가 다리 때문에 더 가까워졌는지도 만들 때 한 번 본다. 다리는 줄이지 않고 알리기만 한다 (Docs/leg-head-plan.md 결정 3).
// 다른 스레드에서 만들어도 된다.
using System;
using System.Threading;
using UnityEngine;

public sealed class TailLimitBody : IDisposable
{
    public readonly float LegRatio;
    public readonly DogTailClearance Clearance;
    public readonly TailLimitSolver Solver;
    /// <summary>끄는 동안 보여 줄 모양. 이 몸에서 확인한 것만 내놓는다</summary>
    public readonly TailDrag Drag;
    /// <summary>조절 0인 꼬리도 다리 1.0일 때보다 몸에 가까움 (안전 거리 안쪽에서)</summary>
    public readonly bool LegTooClose;
    private readonly DogTailClearance.Hit closer;   // 가장 많이 가까워진 자리와 다리 1.0일 때의 거리
    private readonly float before;

    /// <param name="zeroAngles">조절 0인 뼈 각도</param>
    /// <param name="wagAngle">조절 0을 볼 때의 흔들기 (기준 거리를 잴 때와 같은 폭)</param>
    public TailLimitBody(float legRatio, DogTailClearance clearance, TailLimitSolver solver, float[] zeroAngles, float wagAngle, int threads)
    {
        LegRatio = legRatio;
        Clearance = clearance;
        Solver = solver;
        Drag = new TailDrag(solver);
        // 다리 1.0은 기준 자신이라 볼 것이 없다
        if (legRatio != 1f) LegTooClose = clearance.IsCloserThanFloor(zeroAngles, 1f, wagAngle, threads, out closer, out before);
    }

    public string DescribeLeg(float bodyLength)
    {
        string Percent(float d) => $"{d / bodyLength * 100f:0.0}%{(d >= Clearance.SafeDistance * 0.99f ? " 이상" : "")}";
        return $"다리 {LegRatio:0.00}에서 조절 0인 꼬리도 다리 1.0일 때보다 몸에 가까움: {closer.Pose}, 몸 길이의 {Percent(before)} → {Percent(closer.Distance)}. 다리는 고른 대로 둡니다";
    }

    public void Dispose() => Solver.Dispose();
}
