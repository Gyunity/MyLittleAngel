// 추억의 장소: 사진에 맞추는 중인 값. 지금은 첫값뿐이라 바닥과 강아지 크기가 사진과 어긋날 수 있다.
using UnityEngine;

public sealed class PlaceDraft
{
    // 서서 조금 내려다본 사진으로 보고 시작한다
    const float DefaultPitch = 12f, DefaultHeight = 1.4f;

    /// <summary>강아지가 걸을 바닥의 네 모서리 (사진 좌표: 0~1, 왼쪽 위 원점)</summary>
    public readonly Vector2[] Corners = { new(0.15f, 0.95f), new(0.85f, 0.95f), new(0.70f, 0.65f), new(0.30f, 0.65f) };

    /// <summary>처음에 강아지가 서는 자리 (사진 좌표)</summary>
    public readonly Vector2 Start = new(0.5f, 0.82f);

    public PlaceCamera Camera { get; }

    /// <param name="aspect">사진 가로 / 세로</param>
    public PlaceDraft(float aspect) => Camera = new PlaceCamera(PlaceCamera.DefaultFov, aspect, DefaultPitch, DefaultHeight);
}
