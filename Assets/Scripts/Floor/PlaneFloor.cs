// 높이 0인 평평한 바닥. 걷는 범위 밖(벽, 사진의 다른 곳)을 누르면 바닥이 아닌 것으로 본다.
using UnityEngine;

public sealed class PlaneFloor : IFloor
{
    readonly Camera cam;
    readonly IWalkArea area;

    public PlaneFloor(Camera cam, IWalkArea area)
    {
        this.cam = cam;
        this.area = area;
    }

    public bool TryGetPoint(Vector2 screenPos, out Pose pose)
    {
        pose = Pose.identity;
        var ray = cam.ScreenPointToRay(screenPos);
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance)) return false;
        pose.position = ray.GetPoint(distance);
        return area.Contains(pose.position);
    }
}
