// 28일차: 방 안을 스스로 돌아다니는 강아지. 3~8초 쉬고(idle) → 임의의 점까지 걷고 → 멈추기를 반복한다.
// 걷는 영역은 몸 반경(꼬리 포함)만큼 벽에서 떨어진 안쪽. 목표를 그 안에서만 고르고, 매 프레임 위치도 그 안으로 제한한다.
using UnityEngine;

public class DogWander : MonoBehaviour
{
    [SerializeField] float restMin = 3f;
    [SerializeField] float restMax = 8f;
    [Tooltip("이보다 가까운 곳은 다음 목표로 고르지 않음 (m)")]
    [SerializeField] float minWalk = 0.5f;
    const float WallMargin = 0.05f;

    Transform root;
    GlbRuntimeLoader dog;
    IWalkArea area;
    DogWalker walker;
    float rest;

    /// <summary>강아지 원점에서 몸(꼬리 포함) 끝까지의 수평 거리 + 여유. 어느 쪽으로 돌아도 벽에 닿지 않는 거리</summary>
    public float Radius { get; private set; }
    public bool IsWalking => walker != null && walker.IsMoving;
    /// <summary>스스로 돌아다니지 않음 (꾸미는 동안). 부르면 온다. 모델을 다시 불러와도(End/Begin) 유지된다</summary>
    public bool Paused { get; set; }

    /// <summary>강아지를 불러온 뒤에 부른다. 다시 불러온 뒤에도 다시 부른다</summary>
    public void Begin(Transform dogRoot, GlbRuntimeLoader loader, IWalkArea walkArea)
    {
        End();
        root = dogRoot;
        dog = loader;
        area = walkArea;
        walker = new DogWalker(root, dog);
        dog.SizeChanged += OnSizeChanged;
        OnSizeChanged();
        rest = Random.Range(restMin, restMax);
    }

    /// <summary>모델이 바뀌는 동안 움직이지 않게</summary>
    public void End()
    {
        if (dog != null) dog.SizeChanged -= OnSizeChanged;
        walker = null;
    }

    void OnDestroy() => End();

    /// <summary>누른 바닥으로 부른다. 벽 쪽을 누르면 갈 수 있는 가장 가까운 곳까지. 금지 구역에 막히면 그대로 있음</summary>
    public void Call(Vector3 point)
    {
        if (walker == null) return;
        point = area.Clamp(point, Radius);
        if (area.IsClear(root.position, point, Radius)) walker.WalkTo(point);
    }

    // 키나 꼬리 모양이 바뀌면 몸 반경도 바뀐다
    void OnSizeChanged()
    {
        var b = dog.LocalBounds;
        float max = 0f;
        for (int i = 0; i < 8; i++)
        {
            var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
            var p = root.InverseTransformPoint(dog.transform.TransformPoint(corner));
            max = Mathf.Max(max, new Vector2(p.x, p.z).magnitude);
        }
        Radius = max + WallMargin;
        // 걷는 중이면 새 반경으로도 닿을 수 있는 목표로 바꾼다 (안 그러면 벽 앞에서 제자리걸음)
        if (walker.IsMoving && !walker.WalkTo(area.Clamp(walker.Target, Radius))) walker.Stop();
    }

    void Update()
    {
        if (walker == null) return;
        bool wasWalking = walker.IsMoving;
        walker.Tick();
        root.position = area.Clamp(root.position, Radius);
        if (walker.IsMoving) return;
        if (wasWalking) rest = Random.Range(restMin, restMax);
        if (Paused) return;

        rest -= Time.deltaTime;
        if (rest > 0f) return;
        if (area.TryPick(root.position, Radius, minWalk, out var point)) walker.WalkTo(point);
        else rest = restMin;
    }
}