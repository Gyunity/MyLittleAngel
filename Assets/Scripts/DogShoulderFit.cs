// 머리와 다리를 바꿔도 어깨 높이(cm)가 입력한 값 그대로가 되도록 몸 전체에 곱할 배율을 구한다. 크기를 거는 일은 GlbRuntimeLoader가 맡는다.
// 등선이 꺾이는 자리를 다시 찾으면 어깨가 다른 곳으로 튄다. 머리 1.0, 다리 1.0에서 찾은 정점과 둘레를 고정하고 그 자리가 움직인 만큼만 쓴다.
// 불러올 때 한 번 재 두고 슬라이더를 끄는 동안에는 곱셈만 한다 (Docs/leg-head-plan.md "어깨 높이").
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class DogShoulderFit
{
    private sealed class Skin
    {
        public Transform[] Bones;
        public Matrix4x4[] Bindposes;
        public Vector3[] Vertices;
        public BoneWeight[] Weights;
        public readonly List<int> Shoulder = new(), Legs = new();
    }

    private float height;                              // 조절하지 않은 어깨 높이. 0이면 재지 못함
    private float headRise;                            // 머리 크기가 1 커질 때 어깨가 올라가는 높이
    private readonly float[] legRise = new float[LegPart.StepCount];   // 다리 비율마다 어깨가 올라가는 높이

    public void Clear() => height = 0f;

    /// <summary>몸 전체에 곱할 배율. 머리와 다리가 모두 1이면 정확히 1</summary>
    /// <param name="v">실제로 거는 값 (부위별 제한을 건 뒤)</param>
    public float ScaleFor(DogBodyAdjust v)
    {
        if (height <= 0f || v.HeadSize == 1f && v.LegRatio == 1f) return 1f;
        return height / (height + headRise * (v.HeadSize - 1f) + legRise[LegPart.StepOf(v.LegRatio)]);
    }

    /// <summary>어깨를 잰 자세 그대로, 조절을 걸지 않은 상태에서 부른다. 끝나면 자세도 그대로다</summary>
    /// <param name="frame">높이를 재는 기준 (points, shoulder, radius, height의 좌표)</param>
    /// <param name="points">model 아래 모든 렌더러의 정점 (GetComponentsInChildren 순서)</param>
    /// <param name="isBody">머리와 꼬리가 아닌 정점인지</param>
    /// <param name="shoulder">어깨로 찾은 정점의 자리</param>
    /// <param name="radius">함께 볼 둘레</param>
    public void Measure(Transform frame, Transform model, IReadOnlyList<Vector3> points, Predicate<int> isBody,
        Vector3 shoulder, float radius, float height, HeadPart head, LegPart leg)
    {
        Clear();
        var center = shoulder;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < points.Count; i++)
        {
            float d = (points[i] - shoulder).sqrMagnitude;
            if (d < nearest && isBody(i)) (nearest, center) = (d, points[i]);
        }
        var skins = ReadSkins(model, leg, i => (points[i] - center).sqrMagnitude <= radius * radius && isBody(i));
        if (!skins.Exists(s => s.Shoulder.Count > 0)) return;

        var toFrame = frame.worldToLocalMatrix;
        float rest = Height(skins, toFrame, b => b.localToWorldMatrix);
        headRise = 0f;
        if (head.CanSize)
        {
            // 정점은 머리 크기에 비례해 움직이므로 한 값만 재면 된다
            head.Set(new DogBodyAdjust { HeadSize = HeadPart.MaxSize });
            head.Apply();
            headRise = (Height(skins, toFrame, b => b.localToWorldMatrix) - rest) / (HeadPart.MaxSize - 1f);
            head.Restore();
            head.Set(new DogBodyAdjust());
        }
        for (int i = 0; i < legRise.Length; i++)
        {
            float ratio = LegPart.RatioAt(i);
            legRise[i] = !leg.CanScale || ratio == 1f ? 0f
                : Height(skins, toFrame, b => leg.TryStretch(b, ratio, out var m) ? m : b.localToWorldMatrix) - rest;
        }
        this.height = height;
    }

    // 고정한 어깨 정점들의 평균 높이 - 다리의 가장 낮은 높이. 화면에서는 DogGroundFit이 가장 낮은 높이를 지켜 주므로 이 차이가 어깨 높이의 변화다
    private static float Height(List<Skin> skins, Matrix4x4 toFrame, Func<Transform, Matrix4x4> world)
    {
        float sum = 0f, ground = float.PositiveInfinity;
        int count = 0;
        foreach (var s in skins)
        {
            var rows = new Vector4[s.Bones.Length];
            for (int b = 0; b < rows.Length; b++) rows[b] = (toFrame * world(s.Bones[b]) * s.Bindposes[b]).GetRow(1);
            foreach (int i in s.Shoulder) sum += At(s, rows, i);
            foreach (int i in s.Legs) ground = Mathf.Min(ground, At(s, rows, i));
            count += s.Shoulder.Count;
        }
        return sum / count - (float.IsInfinity(ground) ? 0f : ground);
    }

    private static float At(Skin s, Vector4[] rows, int i)
    {
        var w = s.Weights[i];
        Vector4 v = s.Vertices[i];
        v.w = 1f;
        return Vector4.Dot(rows[w.boneIndex0], v) * w.weight0 + Vector4.Dot(rows[w.boneIndex1], v) * w.weight1 +
               Vector4.Dot(rows[w.boneIndex2], v) * w.weight2 + Vector4.Dot(rows[w.boneIndex3], v) * w.weight3;
    }

    private static List<Skin> ReadSkins(Transform model, LegPart leg, Predicate<int> isShoulder)
    {
        var skins = new List<Skin>();
        int start = 0;
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var smr = r as SkinnedMeshRenderer;
            var mesh = smr != null ? smr.sharedMesh : r.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) continue;
            int first = start;
            start += mesh.vertexCount;
            if (smr == null) continue;
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            var s = new Skin
            {
                Bones = Array.ConvertAll(smr.bones, b => b != null ? b : smr.transform), Bindposes = mesh.bindposes, Vertices = mesh.vertices,
                Weights = Array.ConvertAll(mesh.boneWeights, w => GlbRuntimeLoader.RenderedWeights(w, weightCount)),
            };
            if (s.Bones.Length == 0 || s.Bindposes.Length != s.Bones.Length || s.Weights.Length != s.Vertices.Length) continue;
            var isLeg = Array.ConvertAll(s.Bones, b => leg.TryStretch(b, 1f, out _));
            for (int i = 0; i < s.Vertices.Length; i++)
            {
                if (isShoulder(first + i)) s.Shoulder.Add(i);
                if (isLeg[s.Weights[i].boneIndex0]) s.Legs.Add(i);   // 가장 큰 가중치의 뼈
            }
            skins.Add(s);
        }
        return skins;
    }
}
