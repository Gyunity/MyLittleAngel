// 슬라이더를 끄는 동안 보여 줄 꼬리 모양을 뒤에서 확인한다. 몸(TailLimitBody)마다 하나씩 두고, 그 몸에서 안 닿는 것을 확인한 모양만 내놓는다.
// 늘 가장 최근에 고른 값만 본다: 고른 값 → 안 되면 미리 구한 칸으로 어림한 값이나 지금 모양과의 중간 → 손이 멈춰 있으면 놓을 때와 같은 한계.
// "한계보다 덜 말면 안전하다"는 맞지 않는 모델이 있어(352a) 어림값도 확인하기 전에는 쓰지 않는다.
// 확인한 모양 사이를 부드럽게 잇지 않는다: 그 중간 모양은 확인한 것이 아니다.
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class TailDrag
{
    private readonly TailLimitSolver solver;
    private readonly object gate = new();        // 아래 값은 모두 이것을 잡고 읽고 쓴다
    private TailAdjust wanted;
    private int asked, answered;                 // Ask 번호와, 끝까지 확인한 번호
    private TailAdjust? safe;                    // 마지막으로 확인한 모양. 이 몸에서 확인한 것이 없으면 null
    private bool active, working, isNew;
    private CancellationTokenSource settling;    // 손이 멈춘 동안의 한계 찾기. 다시 끌면 그만둔다

    public TailDrag(TailLimitSolver solver) => this.solver = solver;

    /// <summary>고른 값을 아직 확인하는 중</summary>
    public bool IsBusy { get { lock (gate) return active && working; } }
    /// <summary>Take로 가져가지 않은 새 모양이 있음</summary>
    public bool HasNew { get { lock (gate) return active && isNew; } }

    /// <summary>보여 줄 모양을 뒤에서 찾게 한다. 기다리지 않는다. 같은 값이면 아무것도 하지 않는다</summary>
    public void Ask(TailAdjust value)
    {
        lock (gate)
        {
            if (active && value.SameAs(wanted)) return;
            wanted = value;
            asked++;
            active = true;
            settling?.Cancel();
            if (working) return;
            working = true;
            Task.Run(Work);
        }
    }

    /// <summary>마지막으로 확인한 모양. 아직 없으면 null</summary>
    public TailAdjust? Take()
    {
        lock (gate)
        {
            isNew = false;
            return safe;
        }
    }

    /// <summary>끌기를 끝낸다. 늦게 끝난 확인은 버린다</summary>
    public void Stop()
    {
        lock (gate)
        {
            active = isNew = false;
            settling?.Cancel();
        }
    }

    /// <summary>끌기를 끝내고, 이 몸에서 정확히 계산한 모양에서 다시 시작한다</summary>
    public void Reset(TailAdjust solved)
    {
        lock (gate)
        {
            Stop();
            safe = solved;
        }
    }

    private void Work()
    {
        try { while (Next()) { } }
        catch (Exception e)
        {
            // 모델이나 몸을 바꿔 버려졌으면 조용히 끝낸다. 실패했으면 확인한 모양에 머물고, 놓을 때 정확히 계산한다
            if (e is not OperationCanceledException) Debug.LogException(e);
            lock (gate) active = working = false;
        }
    }

    private bool Next()
    {
        TailAdjust value;
        TailAdjust? from;
        int number;
        CancellationToken moved;
        lock (gate)
        {
            if (!active || answered == asked) return working = false;
            (value, from, number) = (wanted, safe, asked);
            settling = new CancellationTokenSource();
            moved = settling.Token;
        }
        // 지금 보이는 모양을 이 몸에서 확인한 적이 없으면(다리를 막 바꿈) 중간값을 믿을 수 없다. 계속 끌어도 한계를 끝까지 구한다
        if (from is not { } at) Publish(solver.Limit(value, default));
        else if (solver.IsSafe(value)) Publish(value);
        else
        {
            var middle = new TailAdjust(Mathf.Lerp(at.Lift, value.Lift, 0.5f), Mathf.Lerp(at.Curl, value.Curl, 0.5f), Mathf.Lerp(at.Length, value.Length, 0.5f));
            if (!(solver.TryEstimate(value, out var estimate) && PublishIfSafe(estimate))) PublishIfSafe(middle);
            try { Publish(solver.Limit(value, moved)); }
            catch (OperationCanceledException) when (moved.IsCancellationRequested) { return true; }
        }
        lock (gate) answered = number;
        return true;
    }

    private bool PublishIfSafe(TailAdjust value)
    {
        if (!solver.IsSafe(value)) return false;
        Publish(value);
        return true;
    }

    private void Publish(TailAdjust value)
    {
        lock (gate)
        {
            if (!active || (safe is { } now && now.SameAs(value))) return;
            safe = value;
            isNew = true;
        }
    }
}
