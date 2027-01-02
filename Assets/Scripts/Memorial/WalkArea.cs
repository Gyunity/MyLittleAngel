// 28일차: 강아지가 걸을 수 있는 바닥. 네모난 방 하나 + 원형 금지 구역(나중에 석상 등)이라 NavMesh 없이 계산한다.
using System.Collections.Generic;
using UnityEngine;

public class WalkArea : IWalkArea
{
    /// <summary>방 바닥 (x, z)</summary>
    public readonly Rect Floor;
    readonly List<(Vector2 center, float radius)> obstacles = new();

    public WalkArea(Rect floor) => Floor = floor;

    public void AddObstacle(Vector3 center, float radius) => obstacles.Add((Flat(center), radius));

    public bool Contains(Vector3 point) => Floor.Contains(Flat(point));

    /// <summary>반경 radius인 몸이 벽 안에 있도록 옮긴 점. 방이 몸보다 좁은 쪽은 가운데</summary>
    public Vector3 Clamp(Vector3 p, float radius)
    {
        p.x = ClampAxis(p.x, Floor.xMin + radius, Floor.xMax - radius);
        p.z = ClampAxis(p.z, Floor.yMin + radius, Floor.yMax - radius);
        return p;
    }

    /// <summary>from에서 to까지 곧장 걸어도 금지 구역에 닿지 않음 (벽은 Clamp가 맡음). 이미 구역 안이면 나가는 길은 허용</summary>
    public bool IsClear(Vector3 from, Vector3 to, float radius)
    {
        Vector2 a = Flat(from), b = Flat(to);
        foreach (var (center, r) in obstacles)
        {
            float keep = r + radius;
            if ((b - center).sqrMagnitude < keep * keep) return false;
            if ((a - center).sqrMagnitude < keep * keep) continue;
            var ab = b - a;
            float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(center - a, ab) / ab.sqrMagnitude) : 0f;
            if ((a + ab * t - center).sqrMagnitude < keep * keep) return false;
        }
        return true;
    }

    /// <summary>벽과 금지 구역을 피해 갈 수 있는 임의의 점. minDistance보다 가까운 곳은 고르지 않는다. 못 찾으면 false</summary>
    public bool TryPick(Vector3 from, float radius, float minDistance, out Vector3 point)
    {
        for (int i = 0; i < 20; i++)
        {
            point = Clamp(new Vector3(Random.Range(Floor.xMin, Floor.xMax), from.y, Random.Range(Floor.yMin, Floor.yMax)), radius);
            if ((point - from).sqrMagnitude >= minDistance * minDistance && IsClear(from, point, radius)) return true;
        }
        point = from;
        return false;
    }

    static float ClampAxis(float v, float min, float max) => min <= max ? Mathf.Clamp(v, min, max) : (min + max) / 2f;
    static Vector2 Flat(Vector3 p) => new(p.x, p.z);
}