// 5일차: 모델의 뼈 이름을 역할(가슴, 머리, 꼬리, 다리 뿌리, 발끝)로 매핑한다.
// Meshy quadruped 리그와 SampleDog(dog_quad15k_transfer 포함)를 자동으로 구분하고,
// 둘 다 아니면 이름 키워드 대체 방식을 쓰도록 빈 역할을 남긴다.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public enum DogRigProfile { MeshyQuadruped, SampleDog, Unknown }

public class DogBoneMap
{
    private const string Tag = "[DogBoneMap]";

    public DogRigProfile Profile { get; private set; } = DogRigProfile.Unknown;
    public Transform Root { get; private set; }
    public Transform Hips { get; private set; }
    public Transform Chest { get; private set; }
    public Transform Head { get; private set; }
    /// <summary>뿌리 → 끝 순서</summary>
    public Transform[] Tail { get; private set; } = Array.Empty<Transform>();
    public Transform FrontLegL { get; private set; }
    public Transform FrontLegR { get; private set; }
    public Transform BackLegL { get; private set; }
    public Transform BackLegR { get; private set; }
    public Transform FrontToeL { get; private set; }
    public Transform FrontToeR { get; private set; }
    public Transform RearToeL { get; private set; }
    public Transform RearToeR { get; private set; }

    /// <summary>앞다리 뿌리 (어깨 기준 본). 찾은 것만</summary>
    public List<Transform> FrontLegs => NonNull(FrontLegL, FrontLegR);
    /// <summary>뒷다리 뿌리. 찾은 것만</summary>
    public List<Transform> BackLegs => NonNull(BackLegL, BackLegR);
    /// <summary>발끝 4개. 찾은 것만</summary>
    public List<Transform> Toes => NonNull(FrontToeL, FrontToeR, RearToeL, RearToeR);
    public Transform TailTip => Tail.Length > 0 ? Tail[Tail.Length - 1] : null;

    /// <summary>모델 로컬 기준 hips → chest 방향 (수평). 둘 중 하나가 없으면 zero</summary>
    public Vector3 ForwardHint { get; private set; }

    public bool IsKnown => Profile != DogRigProfile.Unknown;

    private readonly Dictionary<string, Transform> byName = new(StringComparer.OrdinalIgnoreCase);

    public static DogBoneMap Build(Transform modelRoot)
    {
        var map = new DogBoneMap { Root = modelRoot };
        foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
            if (t != modelRoot && !map.byName.ContainsKey(t.name)) map.byName[t.name] = t;

        if (map.Has("clavicle.L", "clavicle.R", "rearUpr.L", "rearUpr.R"))
        {
            map.Profile = DogRigProfile.MeshyQuadruped;
            map.FrontLegL = map.Get("clavicle.L"); map.FrontLegR = map.Get("clavicle.R");
            map.BackLegL = map.Get("rearUpr.L"); map.BackLegR = map.Get("rearUpr.R");
            map.FrontToeL = map.Get("frontToe.L"); map.FrontToeR = map.Get("frontToe.R");
            map.RearToeL = map.Get("rearToe.L"); map.RearToeR = map.Get("rearToe.R");
        }
        else if (map.Has("frontleg", "backleg"))
        {
            map.Profile = DogRigProfile.SampleDog;
            map.FrontLegL = map.Get("frontleg"); map.FrontLegR = map.Get("R_frontleg");
            map.BackLegL = map.Get("backleg"); map.BackLegR = map.Get("R_backleg");
            map.FrontToeL = map.Get("frontleg2"); map.FrontToeR = map.Get("R_frontleg2");
            map.RearToeL = map.Get("backleg2"); map.RearToeR = map.Get("R_backleg2");
        }
        // Unknown: 다리/발 역할은 비워 둔다. 쓰는 쪽에서 지금의 키워드 대체 방식을 쓴다

        // 가슴, 머리, 엉덩이, 꼬리는 세 프로필 모두 같은 이름이다 (Unknown은 있으면 쓴다)
        map.Hips = map.Get("hips");
        map.Chest = map.Get("chest");
        map.Head = map.Get("head");
        map.Tail = map.FindTailChain();

        if (map.Hips != null && map.Chest != null)
        {
            var d = modelRoot.InverseTransformDirection(map.Chest.position - map.Hips.position);
            d.y = 0f;
            map.ForwardHint = d.sqrMagnitude > 1e-10f ? d.normalized : Vector3.zero;
        }

        map.Warn();
        return map;
    }

    /// <summary>머리나 꼬리(Tail[0]) 자신 또는 그 자손이면 true. 어깨 측정에서 뺄 정점 판정용</summary>
    public bool IsHeadOrTail(Transform bone)
    {
        var tailRoot = Tail.Length > 0 ? Tail[0] : null;
        for (var t = bone; t != null && t != Root; t = t.parent)
            if (t == Head || (tailRoot != null && t == tailRoot)) return true;
        return false;
    }

    /// <summary>꼬리 뿌리(Tail[0]) 자신 또는 그 자손 (꼬리 정점 가중치용)</summary>
    public bool IsTail(Transform bone) => Tail.Length > 0 && IsSelfOrDescendant(bone, Tail[0]);

    /// <summary>
    /// 꼬리 끝 쪽으로 보는 마디 수: 마지막 2개 (꼬리가 2마디 이하면 마지막 1개).
    /// 꼬리 끝이 등에 붙은 모델은 끝 부분 메시가 등과 붙어 있어서 끝 뼈 하나만 보면 붙은 부분이 빠진다
    /// </summary>
    public int TailTipSegmentCount => Tail.Length >= 3 ? 2 : Mathf.Min(1, Tail.Length);
    /// <summary>꼬리 끝 쪽 첫 마디 (이 뼈와 그 자손이 꼬리 끝 쪽)</summary>
    public Transform TailTipStart => Tail.Length > 0 ? Tail[Tail.Length - TailTipSegmentCount] : null;

    /// <summary>꼬리 끝 쪽 마디(TailTipStart) 자신 또는 그 자손 (꼬리 끝 정점 판정용)</summary>
    public bool IsTailTip(Transform bone) => TailTipStart != null && IsSelfOrDescendant(bone, TailTipStart);

    private bool IsSelfOrDescendant(Transform bone, Transform ancestor)
    {
        for (var t = bone; t != null && t != Root; t = t.parent)
            if (t == ancestor) return true;
        return false;
    }

    /// <summary>꼬리 마디 순번 (뿌리 0). 꼬리가 아니면 -1</summary>
    public int TailIndex(Transform bone) => Array.IndexOf(Tail, bone);

    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append($"{Tag} 프로필 {Profile}: hips={N(Hips)}, chest={N(Chest)}, head={N(Head)}, ");
        sb.Append($"꼬리 {Tail.Length}개 [{string.Join("→", Array.ConvertAll(Tail, N))}], ");
        sb.Append($"앞다리 {N(FrontLegL)}/{N(FrontLegR)}, 뒷다리 {N(BackLegL)}/{N(BackLegR)}, ");
        sb.Append($"앞발끝 {N(FrontToeL)}/{N(FrontToeR)}, 뒷발끝 {N(RearToeL)}/{N(RearToeR)}, ");
        sb.Append(ForwardHint == Vector3.zero ? "앞 방향 (알 수 없음)" : $"앞 방향 {ForwardHint.ToString("0.00")}");
        return sb.ToString();
    }

    private void Warn()
    {
        if (Profile == DogRigProfile.Unknown)
        {
            Debug.LogWarning($"{Tag} 알 수 없는 리그입니다 (clavicle.L/R+rearUpr.L/R, frontleg+backleg 모두 없음). " +
                             "어깨 기준과 발은 이름 키워드 대체 방식을 씁니다");
        }
        else
        {
            WarnMissing("FrontLegL", FrontLegL); WarnMissing("FrontLegR", FrontLegR);
            WarnMissing("BackLegL", BackLegL); WarnMissing("BackLegR", BackLegR);
            WarnMissing("FrontToeL", FrontToeL); WarnMissing("FrontToeR", FrontToeR);
            WarnMissing("RearToeL", RearToeL); WarnMissing("RearToeR", RearToeR);
        }
        WarnMissing("Hips", Hips); WarnMissing("Chest", Chest); WarnMissing("Head", Head);
        if (Tail.Length < 2 || Tail.Length > 6)
            Debug.LogWarning($"{Tag} 꼬리 뼈가 {Tail.Length}개입니다 (보통 2~6개). 꼬리 흔들기가 이상할 수 있습니다");
        if (ForwardHint != Vector3.zero && Vector3.Angle(ForwardHint, Vector3.forward) > 30f)
            Debug.LogWarning($"{Tag} 앞 방향(hips→chest)이 +Z가 아닙니다: {ForwardHint.ToString("0.00")}. TapToPlace yawOffset을 확인하세요");
    }

    private void WarnMissing(string role, Transform t)
    {
        if (t == null) Debug.LogWarning($"{Tag} {Profile}: {role} 역할의 뼈를 찾지 못했습니다");
    }

    // hips 아래에서 찾고, 없으면 모델 전체에서 찾는다 (12/22 v3i2 시험 포메처럼 꼬리가 hips가 아니라 root에 붙은 뼈대)
    private Transform[] FindTailChain()
    {
        var chain = Hips != null ? FindTailChain(Hips) : Array.Empty<Transform>();
        return chain.Length > 0 ? chain : FindTailChain(Root);
    }

    // searchRoot 아래에서 이름이 tail로 시작하는 첫 뼈부터, tail로 시작하는 자식을 따라간다
    private static Transform[] FindTailChain(Transform searchRoot)
    {
        Transform start = null;
        foreach (var t in searchRoot.GetComponentsInChildren<Transform>(true))
        {
            if (!IsTailName(t) || (t.parent != null && IsTailName(t.parent))) continue;
            start = t;
            break;
        }
        var chain = new List<Transform>();
        for (var t = start; t != null;)
        {
            chain.Add(t);
            Transform next = null;
            foreach (Transform c in t)
                if (IsTailName(c)) { next = c; break; }
            t = next;
        }
        return chain.ToArray();
    }

    private static bool IsTailName(Transform t) => t.name.StartsWith("tail", StringComparison.OrdinalIgnoreCase);

    private bool Has(params string[] names)
    {
        foreach (var n in names) if (!byName.ContainsKey(n)) return false;
        return true;
    }

    private Transform Get(string name) => byName.TryGetValue(name, out var t) ? t : null;

    private static List<Transform> NonNull(params Transform[] ts)
    {
        var list = new List<Transform>(ts.Length);
        foreach (var t in ts) if (t != null) list.Add(t);
        return list;
    }

    private static string N(Transform t) => t != null ? t.name : "-";
}
