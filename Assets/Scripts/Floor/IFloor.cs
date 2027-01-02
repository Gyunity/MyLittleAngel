using UnityEngine;

/// <summary>화면을 눌러 강아지를 부를 수 있는 바닥</summary>
public interface IFloor
{
    /// <summary>누른 화면 좌표 아래의 바닥 자리. 바닥이 아니면 false</summary>
    bool TryGetPoint(Vector2 screenPos, out Pose pose);
}
