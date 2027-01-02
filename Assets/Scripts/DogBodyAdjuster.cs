// 27일차: 애니메이션이 정한 자세 위에 부위 조절을 덧씌운다. 여기서는 값 보관과 순서만 맡고, 뼈에 거는 일은 부위 클래스(TailPart, HeadPart, LegPart)가 한다.
// 걷기와 코드 idle 클립이 모든 뼈의 위치·회전·크기를 매 프레임 덮어쓰므로 순서는
//   Update(되돌리기) → 애니메이션 → LateUpdate(덧씌우기).
// 되돌리기가 있어서 애니메이션이 멈춰 뼈를 다시 쓰지 않는 프레임에도 값이 쌓이지 않는다.
// GlbRuntimeLoader가 불러올 때 붙이고 Bind한다 (씬에 직접 붙이지 않음).
using System;
using UnityEngine;

/// <summary>조절할 수 있는 부위 하나. 새 부위는 이것을 구현해 DogBodyAdjuster.Parts에 등록한다</summary>
public interface IDogBodyPart
{
    /// <summary>새 모델의 뼈에 연결. 애니메이션을 재생하기 전 기본 자세에서 부른다</summary>
    void Bind(DogBoneMap map);
    /// <summary>연결을 끊는다. 이전 모델 뼈는 곧 지워지므로 되돌리지 않아도 된다. 모델에 붙인 것이 있으면 치운다</summary>
    void Unbind();
    /// <summary>v에서 자기 부위의 값만 이 모델의 제한 안으로 바꾼다</summary>
    void Clamp(DogBodyAdjust v);
    /// <summary>실제로 걸 값 (제한 안)</summary>
    void Set(DogBodyAdjust v);
    bool IsAdjusted { get; }
    /// <summary>지금 자세 위에 덧씌운다. 되돌린 상태에서만 부른다</summary>
    void Apply();
    /// <summary>덧씌우기 전 값으로 되돌린다. 덧씌우지 않았으면 아무것도 하지 않음</summary>
    void Restore();
    string Describe(DogBodyAdjust chosen);
}

[DefaultExecutionOrder(-50)]   // GlbRuntimeLoader.Update(idle 다시 만들기)와 DogGroundShadow.LateUpdate보다 먼저
public class DogBodyAdjuster : MonoBehaviour
{
    public TailPart Tail { get; } = new();
    public HeadPart Head { get; } = new();
    public LegPart Leg { get; } = new();
    /// <summary>다리를 바꾼 만큼 모델 높이를 되돌린다. GlbRuntimeLoader가 애니메이션을 준비한 뒤 연결한다</summary>
    public DogGroundFit Ground { get; } = new();
    /// <summary>머리와 다리를 바꿔도 어깨 높이를 지키는 배율. GlbRuntimeLoader가 어깨를 잰 자세에서 재 둔다</summary>
    public DogShoulderFit Shoulder { get; } = new();
    private readonly DogSizeSession size = new();
    /// <summary>지금 몸 전체에 곱하는 배율. 머리와 다리가 1이면 1. 조절 중에는 시작할 때 값 그대로다</summary>
    public float ShoulderScale { get; private set; } = 1f;
    /// <summary>BeginAdjust와 EndAdjust 사이</summary>
    public bool IsAdjusting => size.IsHeld;
    /// <summary>조절을 끝낸 뒤 입력한 어깨 높이로 옮기는 중</summary>
    public bool IsSettling => size.IsSettling;
    /// <summary>ShoulderScale이 바뀜 (조절을 끝낸 뒤 옮기는 동안에는 매 프레임)</summary>
    public event Action ShoulderScaleChanged;
    /// <summary>같은 어깨 높이의 조절하지 않은 강아지와 비교한 보폭. 발은 다리 길이에 비례해 움직이고 몸 전체 배율이 함께 걸린다</summary>
    public float StrideRatio => ShoulderScale * Effective.LegRatio;
    private IDogBodyPart[] parts;
    // 덧씌우는 순서. 되돌리기는 반대 순서
    private IDogBodyPart[] Parts => parts ??= new IDogBodyPart[] { Tail, Head, Leg };

    /// <summary>고른 값 (제한 걸기 전)</summary>
    public DogBodyAdjust Values { get; private set; } = new();
    /// <summary>실제로 거는 값 (부위별 제한과 꼬리-몸 거리 한계를 건 뒤)</summary>
    public DogBodyAdjust Effective { get; private set; } = new();
    /// <summary>부위별 제한을 건 값 전체를 받아 더 줄인 꼬리 값을 돌려준다 (꼬리가 몸에 닿지 않게, GlbRuntimeLoader가 연결). 없으면 그대로</summary>
    public Func<DogBodyAdjust, TailAdjust> Limiter { private get; set; }
    /// <summary>끄는 동안 쓰는 빠른 어림 제한 (기다리지 않음). 없으면 Limiter를 씀</summary>
    public Func<DogBodyAdjust, TailAdjust> PreviewLimiter { private get; set; }
    /// <summary>거리 한계 때문에 꼬리가 고른 값보다 줄었음</summary>
    public bool IsLimited => !Effective.Tail.SameAs(Tail.Limits.Clamp(Values.Tail));
    public bool IsAdjusted => Array.Exists(Parts, p => p.IsAdjusted);
    private DogBodyAdjust savedValues = new();
    /// <summary>마지막으로 저장하거나 불러온 값과 다름</summary>
    public bool HasUnsavedChanges => !Values.SameAs(savedValues);
    /// <summary>"저장된 값"을 기억한다 (저장·불러오기 직후). 주지 않으면 지금 값</summary>
    public void MarkSaved(DogBodyAdjust saved = null) => savedValues = (saved ?? Values).Clone();

    /// <summary>새 모델에 연결. 애니메이션을 재생하기 전 기본 자세에서 부른다. 조절값은 0으로 시작</summary>
    public void Bind(DogBoneMap map)
    {
        Unbind();
        foreach (var p in Parts) p.Bind(map);
        SetValues(Values);
    }

    public void Unbind()
    {
        Ground.Unbind();
        Shoulder.Clear();
        size.Clear();
        ShoulderScale = 1f;
        foreach (var p in Parts) p.Unbind();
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

    /// <summary>고른 값에 부위별 제한만 건 값</summary>
    public DogBodyAdjust ClampedValues => Clamp(Values);

    /// <summary>value에 부위별 제한만 건 값. 지금 값은 바꾸지 않는다</summary>
    public DogBodyAdjust Clamp(DogBodyAdjust value)
    {
        // 새로 만들지 않고 전체를 복사한 뒤 부위마다 자기 값만 바꾼다 (다른 부위의 값이 사라지지 않게)
        var v = value.Clone();
        foreach (var p in Parts) p.Clamp(v);
        return v;
    }

    private void Set(DogBodyAdjust value, Func<DogBodyAdjust, TailAdjust> tailLimiter)
    {
        Values = value.Clone();
        var v = ClampedValues;
        if (tailLimiter != null) v.Tail = tailLimiter(v);
        Effective = v;
        foreach (var p in Parts) p.Set(v);
        size.SetTarget(Shoulder.ScaleFor(v));
        ApplySize();
    }

    /// <summary>꾸미기 화면을 열 때 부른다. EndAdjust까지 만진 부위만 바뀌고 몸 크기는 그대로다. 두 번 불러도 된다</summary>
    public void BeginAdjust() => size.Begin();

    /// <summary>꾸미기 화면을 닫을 때 부른다. 입력한 어깨 높이로 부드럽게 맞춘다. 강아지가 꺼져 있으면 켜질 때 맞는 크기로 나온다</summary>
    public void EndAdjust() => size.End();

    /// <summary>옮기는 과정 없이 지금 값에 맞는 크기로 바로 바꾼다 (불러온 직후, 일시정지 중)</summary>
    public void FitNow()
    {
        size.FitNow();
        ApplySize();
    }

    /// <summary>조절을 끝낸 뒤 크기를 한 프레임만큼 옮긴다. 되돌린 상태에서 부른다: 크기를 바꾼 뒤에 Apply가 발 높이를 재야 발이 뜨지 않는다</summary>
    public void Advance(float deltaTime)
    {
        size.Advance(deltaTime);
        ApplySize();
    }

    private void ApplySize()
    {
        if (size.Scale == ShoulderScale) return;
        ShoulderScale = size.Scale;
        ShoulderScaleChanged?.Invoke();
    }

    /// <summary>덧씌우기 전 값으로 되돌린다. 덧씌우지 않았으면 아무것도 하지 않음</summary>
    public void Restore()
    {
        Ground.Restore();
        for (int i = Parts.Length - 1; i >= 0; i--) Parts[i].Restore();
    }

    /// <summary>지금(애니메이션) 자세 위에 덧씌운다. 이미 덧씌운 상태면 먼저 되돌린다</summary>
    public void Apply()
    {
        Restore();
        bool fit = Leg.IsAdjusted && Ground.CanFit;   // 다리가 1.0이면 재지도 옮기지도 않는다
        if (fit) Ground.Begin();
        foreach (var p in Parts) p.Apply();
        if (fit) Ground.End();
    }

    public string Describe() => string.Join(" / ", Array.ConvertAll(Parts, p => p.Describe(Values)));

    private void OnEnable()
    {
        if (size.IsSettling) FitNow();
    }

    private void Update()
    {
        Restore();
        Advance(Time.deltaTime);
    }

    private void LateUpdate() => Apply();
}
