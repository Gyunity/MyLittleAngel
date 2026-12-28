// 꼬리 뼈에 들기·말림·길이를 걸고 되돌린다. 언제 부를지와 값 보관은 DogBodyAdjuster가 맡는다.
// 회전은 "애니메이션 회전 x 조절 회전"이라 꼬리 흔들기는 조절된 자세 위에 더해진다.
using System;
using UnityEngine;

public sealed class TailPart : IDogBodyPart
{
    private Transform[] tail = Array.Empty<Transform>();
    private Vector3[] axes;        // 뼈 로컬 기준 말림 축 (기본 자세에서 몸 오른쪽)
    private float[] weights;       // 말림을 나누는 비중 (뼈 앞뒤 마디 길이 평균)
    private float[] angles;        // 뼈마다 거는 각도 (들기 포함)
    private Quaternion[] savedRot; // 덧씌우기 직전 (애니메이션) 값
    private Vector3[] savedPos;
    private TailAdjust effective = TailAdjust.None;
    private float length = 1f;
    private bool applied;

    public DogTailLimits Limits { get; private set; }
    public Vector3[] Axes => axes;
    public bool IsAdjusted { get; private set; }

    public void Bind(DogBoneMap map)
    {
        tail = map.Tail;
        int n = tail.Length;
        Limits = new DogTailLimits(n);
        axes = new Vector3[n];
        weights = new float[n];
        angles = new float[n];
        savedRot = new Quaternion[n];
        savedPos = new Vector3[n];

        var forward = map.ForwardHint != Vector3.zero ? map.ForwardHint : Vector3.forward;
        var right = map.Root.TransformDirection(Vector3.Cross(Vector3.up, forward));
        var segments = new float[Mathf.Max(0, n - 1)];
        for (int i = 0; i < segments.Length; i++)
            segments[i] = Vector3.Distance(tail[i].position, tail[i + 1].position);
        for (int i = 0; i < n; i++)
        {
            axes[i] = (Quaternion.Inverse(tail[i].rotation) * right).normalized;
            // 아주 짧은 마디(ee42 끝 9mm)에서 급하게 꺾이지 않도록 마디 길이에 비례
            if (segments.Length > 0)
                weights[i] = (segments[Mathf.Max(0, i - 1)] + segments[Mathf.Min(i, segments.Length - 1)]) * 0.5f;
        }
    }

    public void Unbind()
    {
        applied = false;
        IsAdjusted = false;
        effective = TailAdjust.None;
        tail = Array.Empty<Transform>();
        Limits = default;
    }

    public void Clamp(DogBodyAdjust v) => v.Tail = Limits.Clamp(v.Tail);

    public void Set(DogBodyAdjust v)
    {
        effective = v.Tail;
        IsAdjusted = !effective.IsNone;
        if (tail.Length > 0) AngleFunction()(effective, angles, out length);
        else length = 1f;
    }

    /// <summary>조절값(제한 안)을 뼈마다 거는 각도와 길이 배율로 바꾸는 함수.
    /// 지금 모델의 값을 붙잡아 두므로 다른 스레드에서 써도 되고 모델이 바뀌어도 섞이지 않는다</summary>
    public TailLimitSolver.GetAngles AngleFunction()
    {
        var w = weights;
        float perBone = Limits.CurlPerBone;
        return (TailAdjust v, float[] result, out float lengthScale) =>
        {
            Distribute(v.Curl, w, perBone, result);
            result[0] += v.Lift;
            lengthScale = v.Length;
        };
    }

    /// <summary>total을 비중대로 나누되 하나가 maxEach를 넘지 않게 하고, 넘친 만큼은 남은 뼈에 다시 나눈다</summary>
    public static void Distribute(float total, float[] weights, float maxEach, float[] result)
    {
        int n = result.Length;
        for (int i = 0; i < n; i++) result[i] = 0f;
        float left = Mathf.Min(total, maxEach * n);
        for (int pass = 0; pass < n && left > 1e-4f; pass++)
        {
            float sum = 0f;
            int open = 0;
            for (int i = 0; i < n; i++)
                if (result[i] < maxEach) { sum += weights[i]; open++; }
            if (open == 0) break;
            float share = left;
            for (int i = 0; i < n; i++)
            {
                if (result[i] >= maxEach) continue;
                float want = sum > 1e-9f ? share * weights[i] / sum : share / open;
                float add = Mathf.Min(want, maxEach - result[i]);
                result[i] += add;
                left -= add;
            }
        }
    }

    public void Restore()
    {
        if (!applied) return;
        applied = false;
        for (int i = 0; i < tail.Length; i++)
        {
            if (tail[i] == null) continue;
            tail[i].localRotation = savedRot[i];
            tail[i].localPosition = savedPos[i];
        }
    }

    public void Apply()
    {
        if (!IsAdjusted) return;
        for (int i = 0; i < tail.Length; i++)
        {
            var t = tail[i];
            if (t == null) continue;
            savedRot[i] = t.localRotation;
            savedPos[i] = t.localPosition;
            t.localRotation = savedRot[i] * Quaternion.AngleAxis(angles[i], axes[i]);
            // 첫 뼈는 몸에 붙은 자리라 그대로. 나머지는 앞 꼬리 뼈에서의 거리만 바꾼다
            if (i > 0) t.localPosition = savedPos[i] * length;
        }
        applied = true;
    }

    /// <summary>뼈마다 거는 각도 (점검·로그용 복사본)</summary>
    public float[] BoneAngles() => tail.Length == 0 ? Array.Empty<float>() : (float[])angles.Clone();

    public string Describe(DogBodyAdjust chosen)
    {
        var wanted = Limits.Clamp(chosen.Tail);
        return $"꼬리 뼈 {tail.Length}개, 들기 {effective.Lift:0}도, 말림 {effective.Curl:0}/{Limits.MaxCurl:0}도, 길이 x{length:0.00}" +
            (!effective.SameAs(wanted) ? $" (몸에 닿지 않게 줄임, 고른 값: 들기 {wanted.Lift:0}, 말림 {wanted.Curl:0}, 길이 x{wanted.Length:0.00})" : "") +
            (tail.Length > 0 ? $", 뼈마다 [{string.Join(", ", Array.ConvertAll(angles, a => a.ToString("0.0")))}]도 (첫 뼈는 들기 포함)" : "");
    }
}
