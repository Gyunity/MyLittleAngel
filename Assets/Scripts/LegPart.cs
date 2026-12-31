// 다리 비율을 걸고 되돌린다. 언제 부를지와 값 보관은 DogBodyAdjuster가 맡는다.
// 다음 다리 뼈까지의 간격에 배율을 곱하고, 뼈에 붙은 살은 그 방향으로만 늘린다 (굵기와 발 모양은 그대로).
// 뼈 자체를 늘리면 아래 뼈까지 일그러지므로 살만 붙는 보조 뼈를 둔다: 바깥 것이 다음 뼈 쪽으로 돌아 늘어나고 안쪽 것이 회전을 되돌린다.
// 1.0이면 보조 뼈를 쓰지 않고 스킨의 뼈 목록도 원래 배열이다 (Docs/leg-head-plan.md "보조 뼈").
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class LegPart : IDogBodyPart
{
    public const float MinRatio = 0.8f, MaxRatio = 1.2f;
    private const int StepsPerOne = 20;   // 0.05 단위

    // 보조 뼈는 모델 아래에 생기므로 이름으로 뼈를 찾는 코드에 걸리지 않게 leg, foot, paw, tail, head를 쓰지 않는다
    public const string OuterName = "Stretch_out", InnerName = "Stretch_in";

    private sealed class Segment
    {
        public Transform Bone, Next;      // 다리 뼈와 발끝 쪽 다음 뼈
        public Transform Root;            // 이 다리의 뿌리 뼈
        public Vector3 Direction;         // Bone 로컬에서 Next 쪽
        public bool IsFront;
        public Vector3 SavedPos;          // Next의 덧씌우기 직전 (애니메이션) 값
        public Transform Outer, Inner;
    }

    private sealed class Skin
    {
        public SkinnedMeshRenderer Renderer;
        public Transform[] Original, Stretched;
        public bool FixedBounds;          // 범위가 저절로 바뀌지 않는 스킨
        public Bounds OriginalBounds;
    }

    private readonly Action<GameObject> destroy;
    private readonly List<Segment> segments = new();   // 비어 있으면 조절할 수 없는 모델
    private readonly List<Skin> skins = new();         // 보조 뼈를 만들 때 채운다
    private Transform root;
    private float ratio = 1f;
    private bool applied, stretched;

    /// <param name="destroy">보조 뼈를 지우는 방법 (점검용). 없으면 Play에서는 Destroy, 아니면 DestroyImmediate</param>
    public LegPart(Action<GameObject> destroy = null) => this.destroy = destroy ?? DestroyHelper;

    public bool CanScale => segments.Count > 0;
    public bool IsAdjusted => CanScale && ratio != 1f;
    /// <summary>비율이 1에서 벗어난 만큼에 곱하는 몫. 네 발이 같은 만큼 오르내리게 짧은 쪽이 더 크게 바뀐다</summary>
    public float FrontShare { get; private set; } = 1f;
    public float BackShare { get; private set; } = 1f;

    /// <summary>0.05 단위로 맞추고 범위 안으로 자른다. 정수를 나누므로 1.0 근처는 정확히 1이 된다. 숫자가 아니면 1</summary>
    public static float Snap(float v) =>
        float.IsNaN(v) ? 1f : Mathf.Clamp(Mathf.Round(v * StepsPerOne) / StepsPerOne, MinRatio, MaxRatio);

    /// <summary>고를 수 있는 다리 비율의 수 (0.8, 0.85, ... 1.2)</summary>
    public const int StepCount = 9;
    public static int StepOf(float ratio) => Mathf.RoundToInt((ratio - MinRatio) * StepsPerOne);
    public static float RatioAt(int step) => Snap(MinRatio + (float)step / StepsPerOne);

    public void Bind(DogBoneMap map)
    {
        Unbind();
        root = map.Root;
        bool ok = AddLeg(map.FrontLegL, map.FrontToeL, true, out float frontL) & AddLeg(map.FrontLegR, map.FrontToeR, true, out float frontR) &
                  AddLeg(map.BackLegL, map.RearToeL, false, out float backL) & AddLeg(map.BackLegR, map.RearToeR, false, out float backR);
        float front = frontL + frontR, back = backL + backR;
        if (!ok || front <= 0f || back <= 0f)
        {
            segments.Clear();
            return;
        }
        FrontShare = 2f * back / (front + back);
        BackShare = 2f * front / (front + back);
    }

    // 중간 뼈는 모델마다 달라 발끝에서 뿌리까지 부모를 따라 올라가며 찾는다. height: 기본 자세의 뿌리 → 발끝 높이
    private bool AddLeg(Transform legRoot, Transform toe, bool isFront, out float height)
    {
        height = 0f;
        if (legRoot == null || toe == null || toe == legRoot || !toe.IsChildOf(legRoot)) return false;
        for (var t = toe; t != legRoot; t = t.parent)
            segments.Add(new Segment { Bone = t.parent, Next = t, Root = legRoot, Direction = t.localPosition.normalized, IsFront = isFront });
        height = root.InverseTransformPoint(legRoot.position).y - root.InverseTransformPoint(toe.position).y;
        return true;
    }

    /// <summary>스킨의 뼈 목록과 범위를 원래대로 돌리고 보조 뼈를 지운다. 같은 모델에 다시 연결해도 남지 않는다</summary>
    public void Unbind()
    {
        Restore();
        UseHelpers(false);
        foreach (var s in segments)
        {
            if (s.Outer == null) continue;
            // Destroy는 프레임 끝에 일어나므로, 같은 프레임의 뼈 검색에 걸리지 않도록 먼저 모델에서 떼어 끈다
            s.Outer.gameObject.SetActive(false);
            s.Outer.SetParent(null, false);
            destroy(s.Outer.gameObject);
        }
        segments.Clear();
        skins.Clear();
        root = null;
        ratio = FrontShare = BackShare = 1f;
    }

    private static void DestroyHelper(GameObject go)
    {
        if (Application.isPlaying) Object.Destroy(go);
        else Object.DestroyImmediate(go);
    }

    public void Clamp(DogBodyAdjust v) => v.LegRatio = CanScale ? Snap(v.LegRatio) : 1f;

    // 처음 1이 아닌 값이 됐을 때만 보조 뼈를 만든다 (불러올 때의 네 발 서기 계산과 뼈 매핑이 끝난 뒤)
    public void Set(DogBodyAdjust v)
    {
        ratio = v.LegRatio;
        UseHelpers(IsAdjusted);
    }

    public void Apply()
    {
        if (!IsAdjusted) return;
        foreach (var s in segments)
        {
            if (s.Next == null || s.Outer == null) continue;
            float scale = ScaleOf(s, ratio);
            s.SavedPos = s.Next.localPosition;
            s.Next.localPosition = s.SavedPos * scale;
            s.Outer.localScale = new Vector3(1f, scale, 1f);
        }
        applied = true;
    }

    public void Restore()
    {
        if (!applied) return;
        applied = false;
        foreach (var s in segments)
        {
            if (s.Next != null) s.Next.localPosition = s.SavedPos;
            if (s.Outer != null) s.Outer.localScale = Vector3.one;
        }
    }

    private float ScaleOf(Segment s, float ratio) => LegStretch.Scale(ratio, s.IsFront ? FrontShare : BackShare);

    /// <summary>다리 비율이 ratio일 때 bone에 붙은 살의 월드 행렬. 되돌린 자세에서 계산만 하고 뼈와 보조 뼈는 건드리지 않는다. 다리에 달린 뼈가 아니면 false</summary>
    public bool TryStretch(Transform bone, float ratio, out Matrix4x4 world)
    {
        bool found = TryLink(bone, out var link);
        world = found ? link.Apply(bone.localToWorldMatrix, link.Joint.position, link.Root.position, ratio) : default;
        return found;
    }

    /// <summary>bone이 다리 비율에 따라 움직이는 방법. 다리에 달린 뼈가 아니면 false</summary>
    public bool TryLink(Transform bone, out LegLink link)
    {
        for (var t = bone; t != null && t != root; t = t.parent)
        {
            var from = segments.Find(s => s.Bone == t);
            var any = from ?? segments.Find(s => s.Next == t);
            if (any == null) continue;
            link = new LegLink
            {
                Joint = t, Root = any.Root, Share = any.IsFront ? FrontShare : BackShare,
                Lengthens = from != null && t == bone, Direction = any.Direction,
            };
            return true;
        }
        link = default;
        return false;
    }

    public string Describe(DogBodyAdjust chosen) => CanScale
        ? $"다리 비율 x{ratio:0.00} (앞 x{LegStretch.Scale(ratio, FrontShare):0.00}, 뒤 x{LegStretch.Scale(ratio, BackShare):0.00})" : "다리 뼈 없음";

    // 켜면 다리 뼈 자리를 보조 뼈로 바꾼 배열을, 끄면 원래 배열과 범위를 넣는다. 만든 보조 뼈는 다시 켤 때 쓰려고 남겨 둔다
    private void UseHelpers(bool on)
    {
        if (on == stretched) return;
        stretched = on;
        if (on && skins.Count == 0) CreateHelpers();
        foreach (var s in skins)
        {
            if (s.Renderer == null) continue;
            s.Renderer.bones = on ? s.Stretched : s.Original;
            // glTFast 모델은 updateWhenOffscreen이 켜져 있어 Unity가 매 프레임 실제 정점으로 범위를 다시 잰다. 그때는 건드리지 않는다
            if (!s.FixedBounds) continue;
            var bounds = s.OriginalBounds;
            // 늘어난 발이 화면 가장자리에서 사라지지 않게 사방으로 전체 크기의 20%(늘어나는 최대)만큼 넓힌다
            if (on) bounds.Expand(bounds.size.magnitude * (MaxRatio - 1f) * 2f);
            s.Renderer.localBounds = bounds;
        }
    }

    private void CreateHelpers()
    {
        var inner = new Dictionary<Transform, Transform>();
        foreach (var s in segments)
        {
            s.Outer = CreateHelper(OuterName, s.Bone);
            s.Outer.localRotation = Quaternion.FromToRotation(Vector3.up, s.Direction);
            s.Inner = CreateHelper(InnerName, s.Outer);
            s.Inner.localRotation = Quaternion.Inverse(s.Outer.localRotation);
            inner[s.Bone] = s.Inner;
        }
        foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var original = smr.bones;
            if (!Array.Exists(original, b => b != null && inner.ContainsKey(b))) continue;
            skins.Add(new Skin
            {
                Renderer = smr, Original = original, FixedBounds = !smr.updateWhenOffscreen, OriginalBounds = smr.localBounds,
                Stretched = Array.ConvertAll(original, b => b != null && inner.TryGetValue(b, out var helper) ? helper : b),
            });
        }
    }

    private static Transform CreateHelper(string name, Transform parent)
    {
        var t = new GameObject(name) { layer = parent.gameObject.layer, hideFlags = parent.gameObject.hideFlags }.transform;
        t.SetParent(parent, false);
        return t;
    }
}
