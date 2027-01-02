using UnityEngine;

/// <summary>강아지가 걸을 수 있는 범위. 높이(y)는 보지 않고 그대로 돌려준다</summary>
public interface IWalkArea
{
    bool Contains(Vector3 point);

    /// <summary>반경 radius인 몸이 범위 안에 있도록 옮긴 점</summary>
    Vector3 Clamp(Vector3 point, float radius);

    /// <summary>from에서 to까지 곧장 걸어도 막히지 않음</summary>
    bool IsClear(Vector3 from, Vector3 to, float radius);

    /// <summary>갈 수 있는 임의의 점. minDistance보다 가까운 곳은 고르지 않는다. 못 찾으면 false</summary>
    bool TryPick(Vector3 from, float radius, float minDistance, out Vector3 point);
}
