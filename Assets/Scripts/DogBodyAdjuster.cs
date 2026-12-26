// 27일차: 애니메이션이 정한 자세 위에 부위 조절(지금은 꼬리 들기·말림·길이)을 덧씌운다.
// 걷기와 코드 idle 클립이 모든 뼈의 위치·회전·크기를 매 프레임 덮어쓰므로 순서는
//   Update(되돌리기) → 애니메이션 → LateUpdate(덧씌우기).
// 되돌리기가 있어서 애니메이션이 멈춰 뼈를 다시 쓰지 않는 프레임에도 값이 쌓이지 않는다.
// 회전은 "애니메이션 회전 x 조절 회전"이라 꼬리 흔들기는 조절된 자세 위에 더해진다.
// GlbRuntimeLoader가 불러올 때 붙이고 Bind한다 (씬에 직접 붙이지 않음).
using UnityEngine;

[DefaultExecutionOrder(-50)]   // GlbRuntimeLoader.Update(idle 다시 만들기)와 DogGroundShadow.LateUpdate보다 먼저
public class DogBodyAdjuster : MonoBehaviour
{
    private Transform[] tail = System.Array.Empty<Transform>();
    private Vector3[] axes;        // 뼈 로컬 기준 말림 축 (기본 자세에서 몸 오른쪽)
    private float[] weights;       // 말림을 나누는 비중 (뼈 앞뒤 마디 길이 평균)
    private float[] angles;        // 뼈마다 거는 각도 (들기 포함)
    private Quaternion[] savedRot; // 덧씌우기 직전 (애니메이션) 값
    private Vector3[] savedPos;
    private float length = 1f;
    private bool active;           // 0이 아닌 조절이 있음
    private bool applied;

    public DogTailLimits Limits { get; private set; }
    /// <summary>고른 값 (제한 걸기 전)</summary>
    public DogBodyAdjust Values { get; private set; } = new();
    /// <summary>실제로 거는 값 (뼈 수 제한과 꼬리-몸 거리 한계를 건 뒤)</summary>
    public DogBodyAdjust Effective { get; private set; } = new();
    /// <summary>뼈 수 제한을 건 값을 받아 더 줄인 값을 돌려준다 (꼬리가 몸에 닿지 않게, GlbRuntimeLoader가 연결). 없으면 그대로</summary>
    public System.Func<DogBodyAdjust, DogBodyAdjust> Limiter { private get; set; }
    /// <summary>끄는 동안 쓰는 빠른 어림 제한 (기다리지 않음). 없으면 Limiter를 씀</summary>
    public System.Func<DogBodyAdjust, DogBodyAdjust> PreviewLimiter { private get; set; }
    /// <summary>거리 한계 때문에 고른 값보다 줄었음</summary>
    public bool IsLimited => !Effective.SameAs(Clamped(Values));
    public Vector3[] Axes => axes;
    public bool IsAdjusted => active;
    private DogBodyAdjust savedValues = new();
    /// <summary>마지막으로 저장하거나 불러온 값과 다름</summary>
    public bool HasUnsavedChanges => !Values.SameAs(savedValues);
    /// <summary>지금 값을 "저장된 값"으로 기억한다 (저장·불러오기 직후)</summary>
    public void MarkSaved() => savedValues = Values.Clone();

    /// <summary>새 모델에 연결. 애니메이션을 재생하기 전 기본 자세에서 부른다. 조절값은 0으로 시작</summary>
    public void Bind(DogBoneMap map)
    {
        Unbind();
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
        SetValues(Values);
    }

    public void Unbind()
    {
        // 이전 모델 뼈는 곧 지워지므로 되돌리지 않는다
        applied = false;
        active = false;
        tail = System.Array.Empty<Transform>();
        Limits = default;
        Limiter = null;
        PreviewLimiter = null;
        Values = new DogBodyAdjust();
        Effective = new DogBodyAdjust();
        MarkSaved();
    }

    /// <summary>조절값을 바꾼다. 다음 LateUpdate부터 보인다</summary>
    public void SetValues(DogBodyAdjust value) => Set(value, Limiter);

    /// <summary>슬라이더를 끄는 동안 쓴다: 어림 제한으로 바로 보여 준다. 놓으면 GlbRuntimeLoader.CommitAdjust가 정확한 값으로 바꾼다</summary>
    public void PreviewValues(DogBodyAdjust value) => Set(value, PreviewLimiter ?? Limiter);

    /// <summary>고른 값에 뼈 수 제한만 건 값</summary>
    public DogBodyAdjust ClampedValues => Clamped(Values);

    private void Set(DogBodyAdjust value, System.Func<DogBodyAdjust, DogBodyAdjust> limiter)
    {
        Values = value.Clone();
        var wanted = Clamped(Values);
        Effective = limiter != null ? limiter(wanted) : wanted;
        active = Effective.TailLift != 0f || Effective.TailCurl != 0f || Effective.TailLength != 1f;
        if (tail.Length > 0) GetAngles(Effective, angles, out length);
        else length = 1f;
    }

    private DogBodyAdjust Clamped(DogBodyAdjust v) =>
        new() { TailLift = Limits.Lift(v), TailCurl = Limits.Curl(v), TailLength = Limits.Length(v) };

    /// <summary>조절값(제한 안)을 뼈마다 거는 각도와 길이 배율로 바꾼다</summary>
    public void GetAngles(DogBodyAdjust v, float[] result, out float lengthScale) => AngleFunction()(v, result, out lengthScale);

    /// <summary>GetAngles와 같은 계산. 지금 모델의 값을 붙잡아 두므로 다른 스레드에서 써도 되고 모델이 바뀌어도 섞이지 않는다</summary>
    public TailLimitSolver.GetAngles AngleFunction()
    {
        var w = weights;
        float perBone = Limits.CurlPerBone;
        return (DogBodyAdjust v, float[] result, out float lengthScale) =>
        {
            Distribute(v.TailCurl, w, perBone, result);
            result[0] += v.TailLift;
            lengthScale = v.TailLength;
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

    /// <summary>덧씌우기 전 값으로 되돌린다. 덧씌우지 않았으면 아무것도 하지 않음</summary>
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

    /// <summary>지금(애니메이션) 자세 위에 덧씌운다. 이미 덧씌운 상태면 먼저 되돌린다</summary>
    public void Apply()
    {
        Restore();
        if (!active) return;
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
    public float[] BoneAngles() => tail.Length == 0 ? System.Array.Empty<float>() : (float[])angles.Clone();

    public string Describe() =>
        $"꼬리 뼈 {tail.Length}개, 들기 {Effective.TailLift:0}도, 말림 {Effective.TailCurl:0}/{Limits.MaxCurl:0}도, 길이 x{length:0.00}" +
        (IsLimited ? $" (몸에 닿지 않게 줄임, 고른 값: 들기 {Limits.Lift(Values):0}, 말림 {Limits.Curl(Values):0}, 길이 x{Limits.Length(Values):0.00})" : "") +
        (tail.Length > 0 ? $", 뼈마다 [{string.Join(", ", System.Array.ConvertAll(angles, a => a.ToString("0.0")))}]도 (첫 뼈는 들기 포함)" : "");

    private void Update() => Restore();
    private void LateUpdate() => Apply();
}
