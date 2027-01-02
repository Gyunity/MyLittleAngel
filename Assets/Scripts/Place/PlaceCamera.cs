// 추억의 장소: 사진을 찍은 카메라. 사진 좌표 ↔ 바닥 좌표를 바꾸고, 강아지를 세운 크기에서 기울기와 높이를 거꾸로 찾는다.
// 사진 좌표는 0~1, 왼쪽 위가 원점 (액자 자르기와 같음). 바닥은 높이 0이고 카메라는 (0, Height, 0)에서 +z를 본다. 좌우 기울어짐은 0으로 본다.
using System.Collections.Generic;
using UnityEngine;

public readonly struct PlaceCamera
{
    /// <summary>사진 긴 변의 화각 (35mm 환산 28mm)</summary>
    public const float DefaultFov = 63f;
    /// <summary>강아지가 걷는 가장 먼 거리 (m)</summary>
    public const float MaxDistance = 8f;

    const float StandingHeight = 1.4f;      // 앞쪽만 맞췄을 때의 카메라 높이 (서서 찍은 사진)
    const float FrontOnlyMaxLook = 35f;     // 앞쪽만으로는 각도를 알 수 없어, 앞발을 이보다 더 내려다본다고 보지 않고 높이를 낮춘다
    const float MaxLook = 50f;              // 이보다 더 내려다보면 크기와 각도가 하나로 정해지지 않는다
    const float MinLook = 0.05f;
    const float MinSize = 0.005f;

    public readonly float Fov, Aspect, Pitch, Height;

    /// <param name="fov">긴 변의 화각 (도)</param>
    /// <param name="aspect">사진 가로 / 세로</param>
    /// <param name="pitch">아래로 내려다보는 각도 (도)</param>
    /// <param name="height">바닥에서 카메라까지 (m)</param>
    public PlaceCamera(float fov, float aspect, float pitch, float height)
    {
        Fov = fov;
        Aspect = aspect;
        Pitch = pitch;
        Height = height;
    }

    public Vector3 Position => new(0f, Height, 0f);
    public Quaternion Rotation => Quaternion.Euler(Pitch, 0f, 0f);
    /// <summary>Unity 카메라에 넣는 세로 화각 (사진만 꽉 차게 보일 때)</summary>
    public float VerticalFov => 2f * Mathf.Atan(0.5f / Focal(Fov, Aspect)) * Mathf.Rad2Deg;

    // ---------- 사진 ↔ 바닥 ----------

    /// <summary>사진의 점이 가리키는 바닥. 지평선이나 그 위면 false</summary>
    public bool TryGetFloor(Vector2 photo, out Vector3 floor)
    {
        floor = default;
        float focal = Focal(Fov, Aspect), angle = Below(photo.y, focal), look = Pitch * Mathf.Deg2Rad + angle;
        if (look <= 0f) return false;
        float depth = Height * Mathf.Cos(angle) / Mathf.Sin(look);
        floor = new Vector3((photo.x - 0.5f) * Aspect / focal * depth, 0f, Height / Mathf.Tan(look));
        return true;
    }

    /// <summary>공간의 점이 보이는 사진 좌표 (사진 밖이면 0~1을 벗어남). 카메라 뒤면 false</summary>
    public bool TryGetPhoto(Vector3 world, out Vector2 photo)
    {
        photo = default;
        float sin = Mathf.Sin(Pitch * Mathf.Deg2Rad), cos = Mathf.Cos(Pitch * Mathf.Deg2Rad), y = world.y - Height;
        float depth = world.z * cos - y * sin;
        if (depth <= 1e-4f) return false;
        float focal = Focal(Fov, Aspect);
        photo = new Vector2(0.5f + world.x / depth * focal / Aspect, 0.5f - (y * cos + world.z * sin) / depth * focal);
        return true;
    }

    /// <summary>사진에서 고른 볼록한 바닥을 실제 바닥으로 옮긴다. 지평선 위와 maxDistance보다 먼 곳은 잘라 낸다.
    /// 남는 곳이 없으면 빈 목록</summary>
    public List<Vector3> FloorPolygon(IEnumerable<Vector2> corners, float maxDistance = MaxDistance)
    {
        // 기울어짐이 없어 같은 거리의 바닥은 사진에서 가로줄이다
        float farthest = 0.5f - Focal(Fov, Aspect) * Mathf.Tan(Pitch * Mathf.Deg2Rad - Mathf.Atan2(Height, maxDistance));
        var result = new List<Vector3>();
        foreach (var p in PolygonWalkArea.Clip(new List<Vector2>(corners), Vector2.up, farthest))
            if (TryGetFloor(p, out var floor)) result.Add(floor);
        if (result.Count < 3) result.Clear();
        return result;
    }

    // ---------- 강아지 크기 ----------

    /// <summary>발이 사진 높이 footY에 오도록 세운 강아지의 크기 (사진 높이에 대한 비율). 지평선 위면 0</summary>
    /// <param name="dogHeight">강아지 전체 높이 (m)</param>
    public float DogSize(float footY, float dogHeight)
    {
        float focal = Focal(Fov, Aspect), pitch = Pitch * Mathf.Deg2Rad, angle = Below(footY, focal), look = pitch + angle;
        if (look <= 0f) return 0f;
        // 카메라 높이를 1로 본 계산
        float dog = dogHeight / Height, foot = Mathf.Cos(angle) / Mathf.Sin(look), top = foot - dog * Mathf.Sin(pitch);
        return top <= 0f ? float.PositiveInfinity : focal * dog / (Mathf.Tan(look) * foot * top);
    }

    /// <summary>앞쪽 크기만으로 정한 카메라. 뒤쪽까지 맞추기 전의 첫값</summary>
    public static PlaceCamera FitFront(float fov, float aspect, float dogHeight, float footY, float size)
    {
        float focal = Focal(fov, aspect), angle = Below(footY, focal);
        float pitch = Solve(MinLook * Mathf.Deg2Rad - angle, FrontOnlyMaxLook * Mathf.Deg2Rad - angle,
            p => HeightFor(p, footY, size, dogHeight, focal) < StandingHeight);
        return At(pitch, fov, aspect, dogHeight, footY, size);
    }

    /// <summary>앞쪽 크기를 지키면서 뒤쪽 크기도 맞춘 카메라. 맞출 수 없는 크기면 가장 가까운 것.
    /// 뒤쪽이 앞쪽보다 멀지(사진에서 위에 있지) 않으면 앞쪽만 맞춘다</summary>
    public static PlaceCamera FitBoth(float fov, float aspect, float dogHeight, float frontY, float frontSize, float backY, float backSize)
    {
        if (backY >= frontY) return FitFront(fov, aspect, dogHeight, frontY, frontSize);
        float focal = Focal(fov, aspect);
        float pitch = Solve(MinLook * Mathf.Deg2Rad - Below(backY, focal), MaxLook * Mathf.Deg2Rad - Below(frontY, focal),
            p => At(p, fov, aspect, dogHeight, frontY, frontSize).DogSize(backY, dogHeight) < backSize);
        return At(pitch, fov, aspect, dogHeight, frontY, frontSize);
    }

    static PlaceCamera At(float pitch, float fov, float aspect, float dogHeight, float footY, float size) =>
        new(fov, aspect, pitch * Mathf.Rad2Deg, HeightFor(pitch, footY, size, dogHeight, Focal(fov, aspect)));

    // 이 기울기에서 강아지가 size로 보이는 카메라 높이 (DogSize를 높이에 대해 푼 것)
    static float HeightFor(float pitch, float footY, float size, float dogHeight, float focal)
    {
        float angle = Below(footY, focal), look = pitch + angle, cos = Mathf.Cos(angle);
        return dogHeight * Mathf.Sin(look) *
               (Mathf.Cos(look) * focal / (Mathf.Clamp(size, MinSize, 1f) * cos * cos) + Mathf.Sin(pitch) / cos);
    }

    // 기울기가 커질수록 커지는 값이 목표를 넘는 곳. 끝까지 모자라면 max
    static float Solve(float min, float max, System.Func<float, bool> isBelow)
    {
        if (min >= max || isBelow(max)) return max;
        for (int i = 0; i < 40; i++)
        {
            float middle = (min + max) / 2f;
            if (isBelow(middle)) min = middle;
            else max = middle;
        }
        return max;
    }

    // 초점거리 (사진 높이 = 1)
    static float Focal(float fov, float aspect) => 0.5f * Mathf.Max(1f, aspect) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);

    // 사진 가운데에서 아래로 벗어난 각도
    static float Below(float y, float focal) => Mathf.Atan((y - 0.5f) / focal);
}
