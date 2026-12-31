// 28일차: 강아지 걷기 (목표까지 돌면서 걷고, 가까워지면 느려져 멈춤). TapToPlace(AR)와 DogWander(우리 아이 방)가 같이 쓴다.
// 컴포넌트가 아니라 주인이 매 프레임 Tick을 부른다 (터치 처리와의 순서가 예전 TapToPlace와 같도록).
using UnityEngine;

public class DogWalker
{
    // 기본 크기 기준. 강아지 키를 바꾸면 dog.SizeRatio만큼 곱해서 써서
    // 큰 강아지는 더 빨리, 작은 강아지는 더 느리게 걸음 (걷기 애니메이션과 발 미끄러짐이 맞도록).
    // 다리 비율로 달라진 보폭(dog.StrideRatio)은 이동 속도에만 곱한다
    const float MoveSpeed = 0.3f;         // m/s
    const float TurnSpeed = 360f;         // deg/s
    const float ArriveDistance = 0.02f;   // m
    const float SlowDownDistance = 0.15f; // m. 목표까지 이 거리 안에 들어오면 감속 시작
    const float MinSpeedFactor = 0.3f;    // 감속 구간 끝에서의 최소 속도 비율

    readonly Transform root;
    readonly GlbRuntimeLoader dog;
    readonly float yawOffset;

    public bool IsMoving { get; private set; }
    public Vector3 Target { get; private set; }

    public DogWalker(Transform root, GlbRuntimeLoader dog, float yawOffset = 0f)
    {
        this.root = root;
        this.dog = dog;
        this.yawOffset = yawOffset;
    }

    /// <summary>point까지 걷기 시작. 지금 높이를 유지한다 (다른 평면을 눌러도 공중으로 걸어가지 않음). 이미 그 자리면 false</summary>
    public bool WalkTo(Vector3 point)
    {
        point.y = root.position.y;
        float arrive = ArriveDistance * dog.SizeRatio;
        if ((point - root.position).sqrMagnitude <= arrive * arrive) return false;

        Target = point;
        IsMoving = true;
        // 이동 중에 새로 터치해도 걷기 애니메이션이 확실히 재생되도록 매번 호출
        dog.PlayWalk();
        return true;
    }

    /// <summary>그 자리에 멈춰 idle로</summary>
    public void Stop()
    {
        if (!IsMoving) return;
        IsMoving = false;
        dog.StopWalk();
    }

    /// <summary>애니메이션은 건드리지 않고 목표만 잊는다 (모델을 다시 불러오거나 숨길 때)</summary>
    public void Forget() => IsMoving = false;

    public void Tick()
    {
        if (!IsMoving) return;
        var position = root.position;
        var toTarget = Target - position;
        toTarget.y = 0f;

        float arrive = ArriveDistance * dog.SizeRatio;
        if (toTarget.sqrMagnitude <= arrive * arrive)
        {
            root.position = Target;
            Stop();
            return;
        }

        // 도착 직전에 서서히 감속하고, 걷기 애니메이션 속도도 같이 낮춤
        float speedFactor = Mathf.Lerp(MinSpeedFactor, 1f,
            Mathf.Clamp01(toTarget.magnitude / Mathf.Max(SlowDownDistance * dog.SizeRatio, 0.0001f)));
        // 애니메이션 재생 속도는 크기와 무관 (이동 속도가 크기에 비례하므로 보폭과 맞음)
        dog.SetWalkSpeed(speedFactor);

        var lookRotation = Quaternion.LookRotation(toTarget) * Quaternion.Euler(0f, yawOffset, 0f);
        root.SetPositionAndRotation(
            Vector3.MoveTowards(position, Target, MoveSpeed * dog.SizeRatio * dog.StrideRatio * speedFactor * Time.deltaTime),
            Quaternion.RotateTowards(root.rotation, lookRotation, TurnSpeed * Time.deltaTime));
    }
}