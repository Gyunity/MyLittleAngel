// 꼬리 조절값만 담는 타입과 꼬리 제한. 꼬리 계산(TailLimitSolver, TailLimitCache)에는 이 값만 넘긴다.
// 다른 부위의 값이 섞이면 컴파일되지 않고, 복사본이라 뒤에서 도는 계산과도 섞이지 않는다.
using UnityEngine;

/// <summary>꼬리 조절값. 조절 없음은 default(길이 0)가 아니라 None(길이 1)</summary>
public readonly struct TailAdjust
{
    /// <summary>들기 (도, + = 위)</summary>
    public readonly float Lift;
    /// <summary>말림 합계 (도, + = 위·앞으로)</summary>
    public readonly float Curl;
    /// <summary>뼈 간격 배율 (1 = 원래)</summary>
    public readonly float Length;

    public TailAdjust(float lift, float curl, float length)
    {
        Lift = lift;
        Curl = curl;
        Length = length;
    }

    public static TailAdjust None => new(0f, 0f, 1f);

    public bool IsNone => Lift == 0f && Curl == 0f && Length == 1f;

    public TailAdjust WithCurl(float curl) => new(Lift, curl, Length);

    // ==가 아니라 Equals: 파일에 NaN이 있어도 자기 자신과 같다고 봐야 "저장 안 됨"과 계산이 되풀이되지 않는다
    public bool SameAs(TailAdjust o) => Lift.Equals(o.Lift) && Curl.Equals(o.Curl) && Length.Equals(o.Length);

    /// <summary>말린 꼬리 추천값. 곧은 꼬리는 들기 40·말림 123 (12/24 포메 6c5c에서 고름)이고, 이미 위로 올라간 꼬리일수록
    /// 비율대로 줄여 60도부터는 원래 모양 그대로 둔다. 몸에 닿는 만큼은 거리 한계가 더 줄인다</summary>
    /// <param name="tailElevation">조절 전 꼬리 방향 (도, 0 = 뒤, 90 = 위, 음수 = 아래)</param>
    public static TailAdjust Recommended(float tailElevation)
    {
        float k = 1f - Mathf.Clamp01(tailElevation / 60f);
        return new(Mathf.Round(40f * k), Mathf.Round(123f * k), 1f);
    }
}

/// <summary>꼬리 뼈 수로 정하는 꼬리 조절 제한</summary>
public readonly struct DogTailLimits
{
    public const float MinLift = -20f, MaxLift = 60f;
    public const float MaxCurlTotal = 135f;
    public const float MinLength = 0.7f, MaxLength = 1.3f;

    public readonly int BoneCount;
    /// <summary>뼈 하나에 걸 수 있는 최대 말림 (도)</summary>
    public readonly float CurlPerBone;

    public DogTailLimits(int boneCount)
    {
        BoneCount = boneCount;
        CurlPerBone = boneCount >= 3 ? 45f : boneCount == 2 ? 30f : 0f;
    }

    public bool CanLift => BoneCount >= 1;
    public bool CanCurl => BoneCount >= 2;
    public bool CanLength => BoneCount >= 2;   // 뼈 사이 간격이 있어야 함
    public float MaxCurl => Mathf.Min(MaxCurlTotal, CurlPerBone * BoneCount);

    public float Lift(TailAdjust a) => CanLift ? Clamp(a.Lift, MinLift, MaxLift, 0f) : 0f;
    public float Curl(TailAdjust a) => CanCurl ? Clamp(a.Curl, 0f, MaxCurl, 0f) : 0f;
    public float Length(TailAdjust a) => CanLength ? Clamp(a.Length, MinLength, MaxLength, 1f) : 1f;
    public TailAdjust Clamp(TailAdjust a) => new(Lift(a), Curl(a), Length(a));

    // 파일에 NaN이 들어 있어도 뼈가 깨지지 않게 기본값으로
    static float Clamp(float v, float min, float max, float fallback) =>
        float.IsNaN(v) ? fallback : Mathf.Clamp(v, min, max);
}
