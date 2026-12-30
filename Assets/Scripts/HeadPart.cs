// 머리 크기를 걸고 되돌린다. 언제 부를지와 값 보관은 DogBodyAdjuster가 맡는다.
// 걷기와 idle 클립이 뼈의 크기도 매 프레임 쓰므로, 그 값을 기억해 두고 배율을 곱한다. 귀와 턱은 head 아래에 있어 함께 커진다.
using System.Collections.Generic;
using UnityEngine;

public sealed class HeadPart : IDogBodyPart
{
    public const float MinSize = 0.85f, MaxSize = 1.2f;
    /// <summary>head에 붙은 정점이 이 비율보다 적으면 head를 키워도 티가 나지 않아 목뼈를 쓴다 (Docs/leg-head-plan.md)</summary>
    public const float MinVertexShare = 0.05f;

    private Vector3 savedScale;   // 덧씌우기 직전 (애니메이션) 값
    private float size = 1f;
    private bool applied;

    /// <summary>크기를 거는 뼈. 머리 뼈가 없는 모델은 null</summary>
    public Transform Bone { get; private set; }
    public bool CanSize => Bone != null;
    public bool IsAdjusted => CanSize && size != 1f;

    public void Bind(DogBoneMap map) => Bone = PickBone(map, HeadVertexShare(map));

    public void Unbind()
    {
        applied = false;
        size = 1f;
        Bone = null;
    }

    public void Clamp(DogBodyAdjust v) =>
        v.HeadSize = !CanSize || float.IsNaN(v.HeadSize) ? 1f : Mathf.Clamp(v.HeadSize, MinSize, MaxSize);

    public void Set(DogBodyAdjust v) => size = v.HeadSize;

    public void Apply()
    {
        if (!IsAdjusted) return;
        savedScale = Bone.localScale;
        Bone.localScale = savedScale * size;
        applied = true;
    }

    public void Restore()
    {
        if (!applied) return;
        applied = false;
        if (Bone != null) Bone.localScale = savedScale;
    }

    public string Describe(DogBodyAdjust chosen) => CanSize ? $"머리 크기 x{size:0.00} ({Bone.name})" : "머리 뼈 없음";

    /// <summary>기준 뼈: head. 붙은 정점이 너무 적으면 부모(목뼈)로 한 칸만 올라간다</summary>
    /// <param name="share">head와 그 아래 뼈에 절반 이상 붙은 정점의 비율. 잴 수 없으면 NaN</param>
    public static Transform PickBone(DogBoneMap map, float share)
    {
        var head = map.Head;
        return head != null && share < MinVertexShare && CanUseParent(map, head.parent) ? head.parent : head;
    }

    // 다리·꼬리·몸통이 함께 커지는 뼈로는 올라가지 않는다. 다리 뼈를 모르는 모델은 확인할 수 없으므로 head를 쓴다
    private static bool CanUseParent(DogBoneMap map, Transform parent)
    {
        if (!map.IsKnown || parent == null || parent == map.Root) return false;
        var others = new List<Transform> { map.Chest, map.Hips };
        others.AddRange(map.FrontLegs);
        others.AddRange(map.BackLegs);
        others.AddRange(map.Toes);
        others.AddRange(map.Tail);
        return !others.Exists(t => t != null && t.IsChildOf(parent));   // 자기 자신도 포함
    }

    // 화면 품질(정점당 뼈 2개/4개)에 따라 기준 뼈가 달라지지 않게 가중치 4개를 모두 본다
    private static float HeadVertexShare(DogBoneMap map)
    {
        if (map.Head == null) return float.NaN;
        int total = 0, onHead = 0;
        foreach (var smr in map.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            var isHead = System.Array.ConvertAll(smr.bones, b => b != null && b.IsChildOf(map.Head));
            if (isHead.Length == 0) continue;
            foreach (var w in mesh.boneWeights)
            {
                float head = (isHead[w.boneIndex0] ? w.weight0 : 0f) + (isHead[w.boneIndex1] ? w.weight1 : 0f) +
                             (isHead[w.boneIndex2] ? w.weight2 : 0f) + (isHead[w.boneIndex3] ? w.weight3 : 0f);
                total++;
                if (head >= (w.weight0 + w.weight1 + w.weight2 + w.weight3) * 0.5f) onHead++;
            }
        }
        return total > 0 ? (float)onHead / total : float.NaN;
    }
}
