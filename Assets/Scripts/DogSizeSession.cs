// 부위를 조절하는 동안 몸 전체 배율을 고정하고, 끝나면 목표 배율로 부드럽게 옮긴다.
// 얼마로 맞출지는 DogShoulderFit이, 언제 시작하고 끝낼지는 부르는 화면이 정한다 (Docs/leg-head-plan.md "어깨 높이").
// 목표는 언제나 조절값에서 새로 구한 값이라 여러 번 시작하고 끝내도 쌓이지 않는다.
using UnityEngine;

public sealed class DogSizeSession
{
    public const float SettleSeconds = 0.3f;
    private const float MaxStep = 0.05f;   // 한 프레임이 오래 걸려도 한 번에 튀지 않게

    private float from, elapsed;

    /// <summary>지금 몸에 거는 배율</summary>
    public float Scale { get; private set; } = 1f;
    /// <summary>입력한 어깨 높이에 맞는 배율</summary>
    public float Target { get; private set; } = 1f;
    /// <summary>조절 중 (배율 고정)</summary>
    public bool IsHeld { get; private set; }
    /// <summary>조절을 끝내고 목표로 옮기는 중</summary>
    public bool IsSettling { get; private set; }

    /// <summary>지금 배율로 고정한다. 이미 조절 중이면 그대로</summary>
    public void Begin()
    {
        IsHeld = true;
        IsSettling = false;
    }

    /// <summary>고정을 풀고 목표로 옮기기 시작한다. 조절 중이 아니면 아무것도 하지 않음</summary>
    public void End()
    {
        if (!IsHeld) return;
        IsHeld = false;
        Settle();
    }

    /// <summary>조절 중이면 목표만 기억하고, 옮기는 중이면 지금 배율에서 새 목표로 옮긴다. 둘 다 아니면 바로 맞춘다</summary>
    public void SetTarget(float target)
    {
        if (target == Target) return;
        Target = target;
        if (IsSettling) Settle();
        else if (!IsHeld) Scale = target;
    }

    public void Advance(float deltaTime)
    {
        if (!IsSettling) return;
        elapsed += Mathf.Min(deltaTime, MaxStep);
        if (elapsed >= SettleSeconds) FitNow();
        else Scale = Mathf.Lerp(from, Target, Mathf.SmoothStep(0f, 1f, elapsed / SettleSeconds));
    }

    /// <summary>옮기는 과정 없이 바로 맞춘다. 조절 중이면 맞춘 배율로 계속 고정한다</summary>
    public void FitNow()
    {
        Scale = Target;
        IsSettling = false;
    }

    /// <summary>새 모델. 조절 중이었으면 새 모델에서도 이어진다</summary>
    public void Clear()
    {
        Target = 1f;
        FitNow();
    }

    private void Settle()
    {
        from = Scale;
        elapsed = 0f;
        IsSettling = Scale != Target;
    }
}
