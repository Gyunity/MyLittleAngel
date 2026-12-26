// 28일차: 방 카메라. 한 손가락 드래그 = 돌려 보기, 두 손가락 = 확대, 두 번 누르기 = 처음 시점, 짧게 누르기 = Tapped(강아지 부르기).
// 에디터는 마우스 왼쪽 드래그와 휠. 앞쪽이 트인 방이라 좌우 각도만 제한하면 뒷벽 뒤로 가지 않는다 (옆벽은 바깥에서 보이지 않음).
using System;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Camera))]
public class OrbitCamera : MonoBehaviour
{
    [SerializeField] float homeYaw = 0f, homePitch = 16f, homeDistance = 2.7f;
    [SerializeField] float maxYaw = 70f, minPitch = 10f, maxPitch = 60f;
    [SerializeField] float minDistance = 0.8f, maxDistance = 4f;
    [Tooltip("화면 짧은 변을 끝까지 끌었을 때 도는 각도")]
    [SerializeField] float degreesPerScreen = 140f;
    [SerializeField] float smoothTime = 0.12f;

    const float TapMoveRatio = 0.02f;       // 짧은 변의 이 비율보다 덜 움직이면 누르기
    const float TapSeconds = 0.4f, DoubleTapSeconds = 0.35f, DoubleTapRatio = 0.08f;

    Transform follow;
    float lookHeight, bodyRadius;
    float yaw, pitch, distance;             // 목표 값
    float curYaw, curPitch, curDistance;    // 화면에 쓰는 값 (부드럽게 따라감)
    float yawVel, pitchVel, distanceVel;
    Vector3 pivot, pivotVel;
    Vector3 followPos, followVel;           // 강아지 위치와 걷는 속도 (카메라가 뒤처지지 않게)

    int fingers;
    bool blocked, dragging, multi;
    Vector2 pressPos, lastPos;
    float pressTime, pinch;
    float lastTapTime = -10f;
    Vector2 lastTapPos;

    /// <summary>짧게 누름 (화면 좌표, 왼쪽 아래 원점)</summary>
    public event Action<Vector2> Tapped;
    /// <summary>이 자리에서 시작한 터치는 무시 (버튼, 디버그 패널)</summary>
    public Func<Vector2, bool> IsBlocked;

    public float Yaw => yaw;
    public float Pitch => pitch;
    public float Distance => distance;

    void Awake()
    {
        lookHeight = 0.45f;
        ResetView();
        Snap();
    }

    /// <summary>따라 볼 강아지. 크기에 맞춰 보는 높이와 가장 가까운 거리를 정한다</summary>
    public void Follow(Transform target, float bodyHeight, float radius)
    {
        follow = target;
        followPos = target.position;
        followVel = Vector3.zero;
        lookHeight = Mathf.Max(0.3f, bodyHeight * 0.7f);
        bodyRadius = radius;
        SetDistance(distance);
    }

    public void ResetView()
    {
        yaw = homeYaw;
        pitch = homePitch;
        SetDistance(homeDistance);
    }

    void SetDistance(float value) => distance = Mathf.Clamp(value, Mathf.Max(minDistance, bodyRadius + 0.4f), maxDistance);

    void Update()
    {
        ReadPointers();
        var mouse = Mouse.current;
        if (mouse != null)
        {
            float wheel = mouse.scroll.ReadValue().y;
            if (wheel != 0f && !Blocked(mouse.position.ReadValue())) SetDistance(distance * (wheel > 0f ? 0.9f : 1f / 0.9f));
        }
    }

    const float PivotSmooth = 0.35f;

    // 언제나 강아지 몸 가운데(DogRoot)를 본다. 부드럽게 따라가면 걷는 동안 속도 x 시간만큼 뒤처져
    // 강아지가 걷는 쪽으로 쏠려 보이므로, 그만큼 앞을 목표로 삼는다
    Vector3 WantedPivot()
    {
        var p = follow != null ? follow.position + followVel * PivotSmooth : Vector3.zero;
        return new Vector3(p.x, lookHeight, p.z);
    }

    void TrackFollow()
    {
        if (follow == null || Time.deltaTime <= 0f) return;
        var moved = (follow.position - followPos) / Time.deltaTime;
        followPos = follow.position;
        followVel = Vector3.Lerp(followVel, moved, 1f - Mathf.Exp(-Time.deltaTime / 0.1f));
    }

    void LateUpdate()
    {
        curYaw = Mathf.SmoothDamp(curYaw, yaw, ref yawVel, smoothTime);
        curPitch = Mathf.SmoothDamp(curPitch, pitch, ref pitchVel, smoothTime);
        curDistance = Mathf.SmoothDamp(curDistance, distance, ref distanceVel, smoothTime);
        TrackFollow();
        pivot = Vector3.SmoothDamp(pivot, WantedPivot(), ref pivotVel, PivotSmooth);
        Place();
    }

    void Snap()
    {
        curYaw = yaw;
        curPitch = pitch;
        curDistance = distance;
        pivot = WantedPivot();
        Place();
    }

    void Place()
    {
        var rotation = Quaternion.Euler(curPitch, curYaw, 0f);
        transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * curDistance, rotation);
    }

    void ReadPointers()
    {
        int count = 0;
        Vector2 a = default, b = default;
        var screen = Touchscreen.current;
        if (screen != null)
            foreach (var t in screen.touches)
            {
                if (!t.press.isPressed) continue;
                if (count == 0) a = t.position.ReadValue();
                else if (count == 1) b = t.position.ReadValue();
                count++;
            }
        var mouse = Mouse.current;
        if (count == 0 && mouse != null && mouse.leftButton.isPressed)
        {
            a = mouse.position.ReadValue();
            count = 1;
        }
        count = Mathf.Min(count, 2);
        float shortSide = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));

        if (count != fingers)
        {
            if (fingers == 0)
            {
                blocked = Blocked(a);
                dragging = false;
                multi = false;
                pressPos = a;
                pressTime = Time.unscaledTime;
            }
            if (count == 0 && !blocked && !dragging && !multi && Time.unscaledTime - pressTime <= TapSeconds) Tap(pressPos, shortSide);
            if (count == 2) { multi = true; pinch = Vector2.Distance(a, b); }
            fingers = count;
            lastPos = a;   // 손가락 수가 바뀐 프레임에는 튀지 않게 기준만 다시 잡는다
            return;
        }
        if (count == 0 || blocked) return;

        if (count == 2)
        {
            float d = Vector2.Distance(a, b);
            if (d > 1f && pinch > 1f) SetDistance(distance * pinch / d);
            pinch = d;
            return;
        }

        if (!dragging && !multi && (a - pressPos).magnitude < shortSide * TapMoveRatio) return;
        if (!dragging) { dragging = true; lastPos = a; return; }
        var move = (a - lastPos) / shortSide * degreesPerScreen;
        lastPos = a;
        yaw = Mathf.Clamp(yaw + move.x, -maxYaw, maxYaw);
        pitch = Mathf.Clamp(pitch - move.y, minPitch, maxPitch);
    }

    void Tap(Vector2 pos, float shortSide)
    {
        if (Time.unscaledTime - lastTapTime <= DoubleTapSeconds && (pos - lastTapPos).magnitude <= shortSide * DoubleTapRatio)
        {
            lastTapTime = -10f;
            ResetView();
            return;
        }
        lastTapTime = Time.unscaledTime;
        lastTapPos = pos;
        Tapped?.Invoke(pos);
    }

    bool Blocked(Vector2 pos) => IsBlocked != null && IsBlocked(pos);
}