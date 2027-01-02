// 추억의 장소: 사진에서 고른 볼록한 바닥 안에서 걷기. 좁은 바닥에서는 안쪽으로 들이는 폭과 가장 짧게 걷는 거리를 줄인다.
using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

public sealed class PolygonWalkArea : IWalkArea
{
    const float Tolerance = 1e-4f;     // 가장자리를 밖으로 보지 않는 여유 (m)
    const float ShortestWalk = 0.1f;   // 이만큼도 걸을 수 없으면 제자리에 있는다 (m)

    readonly List<Vector2> floor;      // 시계 반대 방향 (x, z)
    readonly float maxInset;
    List<Vector2> inner;               // innerInset만큼 안쪽. 강아지 크기가 바뀔 때만 새로 만든다
    float innerInset = -1f;

    /// <param name="corners">볼록한 바닥의 꼭짓점 (도는 방향은 상관없음). 넓이가 없으면 예외</param>
    public PolygonWalkArea(IEnumerable<Vector3> corners)
    {
        floor = new List<Vector2>();
        foreach (var c in corners)
        {
            var p = Flat(c);
            if (floor.Count == 0 || (p - floor[^1]).magnitude > Tolerance) floor.Add(p);
        }
        while (floor.Count > 1 && (floor[0] - floor[^1]).magnitude <= Tolerance) floor.RemoveAt(floor.Count - 1);

        float area = 0f;
        for (int i = 1; i + 1 < floor.Count; i++) area += Cross(floor[i] - floor[0], floor[i + 1] - floor[0]);
        if (!(Mathf.Abs(area) > Tolerance * Tolerance)) throw new ArgumentException("넓이가 없는 바닥");
        if (area < 0f) floor.Reverse();

        // 양쪽에서 들이는 폭을 합쳐 바닥 폭의 절반까지만. 더 들이면 걸을 곳이 점이나 선만 남는다
        float min = 0f, max = Mathf.Sqrt(Mathf.Abs(area));
        for (int i = 0; i < 30; i++)
        {
            float middle = (min + max) / 2f;
            if (Inset(middle).Count > 0) min = middle;
            else max = middle;
        }
        maxInset = min / 2f;
    }

    public bool Contains(Vector3 point) => IsInside(floor, Flat(point));

    public Vector3 Clamp(Vector3 point, float radius)
    {
        var area = Inner(radius);
        var p = Flat(point);
        if (IsInside(area, p)) return point;
        var best = area[0];
        for (int i = 0; i < area.Count; i++)
        {
            Vector2 a = area[i], ab = area[(i + 1) % area.Count] - a;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            var near = a + ab * t;
            if ((near - p).sqrMagnitude < (best - p).sqrMagnitude) best = near;
        }
        return new Vector3(best.x, point.y, best.y);
    }

    // 볼록하고 금지 구역이 없어 안쪽끼리는 늘 곧장 갈 수 있다
    public bool IsClear(Vector3 from, Vector3 to, float radius) => true;

    public bool TryPick(Vector3 from, float radius, float minDistance, out Vector3 point)
    {
        point = from;
        var area = Inner(radius);
        var start = Flat(from);
        var farthest = area[0];
        foreach (var p in area)
            if ((p - start).sqrMagnitude > (farthest - start).sqrMagnitude) farthest = p;
        float room = (farthest - start).magnitude;
        if (room < ShortestWalk) return false;

        float least = Mathf.Min(minDistance, room / 2f);
        var target = farthest;   // 운이 나빠 못 고르면 가장 먼 곳으로
        for (int i = 0; i < 20; i++)
        {
            var p = RandomPoint(area);
            if ((p - start).magnitude < least) continue;
            target = p;
            break;
        }
        point = new Vector3(target.x, from.y, target.y);
        return true;
    }

    /// <summary>볼록 다각형에서 dot(normal, p) >= offset인 쪽만 남긴다</summary>
    public static List<Vector2> Clip(List<Vector2> polygon, Vector2 normal, float offset)
    {
        var result = new List<Vector2>();
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            float da = Vector2.Dot(normal, a) - offset, db = Vector2.Dot(normal, b) - offset;
            if (da >= 0f) result.Add(a);
            if (da >= 0f != db >= 0f) result.Add(Vector2.Lerp(a, b, da / (da - db)));
        }
        return result;
    }

    List<Vector2> Inner(float radius)
    {
        float inset = Mathf.Clamp(radius, 0f, maxInset);
        if (inset == innerInset) return inner;
        innerInset = inset;
        return inner = Inset(inset);
    }

    List<Vector2> Inset(float distance)
    {
        var result = floor;
        for (int i = 0; i < floor.Count && result.Count > 0; i++)
        {
            var inward = Inward(floor, i);
            result = Clip(result, inward, Vector2.Dot(inward, floor[i]) + distance);
        }
        return result;
    }

    static bool IsInside(List<Vector2> polygon, Vector2 p)
    {
        for (int i = 0; i < polygon.Count; i++)
            if (Vector2.Dot(Inward(polygon, i), p - polygon[i]) < -Tolerance) return false;
        return true;
    }

    // 꼭짓점 0에서 나눈 삼각형을 넓이만큼의 확률로 고른다
    static Vector2 RandomPoint(List<Vector2> area)
    {
        float total = 0f;
        for (int i = 1; i + 1 < area.Count; i++) total += Cross(area[i] - area[0], area[i + 1] - area[0]);
        float pick = Random.value * total;
        int k = 1;
        for (; k + 2 < area.Count; k++)
        {
            float part = Cross(area[k] - area[0], area[k + 1] - area[0]);
            if (pick < part) break;
            pick -= part;
        }
        float s = Mathf.Sqrt(Random.value), t = Random.value;
        return area[0] * (1f - s) + area[k] * (s * (1f - t)) + area[k + 1] * (s * t);
    }

    static Vector2 Inward(List<Vector2> polygon, int i)
    {
        var edge = polygon[(i + 1) % polygon.Count] - polygon[i];
        return new Vector2(-edge.y, edge.x).normalized;
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    static Vector2 Flat(Vector3 p) => new(p.x, p.z);
}
