// 29일차: 멈췄을 때 네 발을 딛고 선 자세.
// 전에는 걷기 첫 프레임을 멈춘 자세로 썼는데, Meshy 걷기의 첫 프레임은 뒷발 하나를 앞으로 든 순간이라 (키 40cm에서 4~6cm) 다리를 벌린 채 굳어 보였다.
// GLB의 기본 자세(리깅할 때의 네 발로 선 자세)에서 다리 방향만 가져온다. 몸통·머리·꼬리는 걷기 첫 프레임 그대로라
// 크기 기준과 꼬리 안 닿음 계산이 거의 달라지지 않는다. 앞뒤·좌우 다리 길이 차이는 몸 전체를 조금 기울여 네 발을 바닥에 맞춘다.
using System.Collections.Generic;
using UnityEngine;

public partial class GlbRuntimeLoader
{
    private const float MaxStandTilt = 8f;          // 발을 맞추려고 몸을 기울이는 한도 (도)
    private const float MaxStandFootGap = 0.05f;    // 맞춘 뒤에도 발 높이 차가 전체 높이의 이 비율을 넘으면 쓰지 않음

    // 기본 자세에서 다리 뼈의 방향. 뿌리는 모델 기준, 나머지는 부모 기준
    private readonly List<(Transform bone, Quaternion rot, bool isRoot)> restLegs = new();
    private readonly List<(Transform bone, Vector3 pos, Quaternion rot)> standPose = new();   // 비어 있으면 걷기 첫 프레임을 그대로 씀

    /// <summary>멈춘 자세로 네 발을 딛고 선 자세를 쓰고 있음 (다리 뼈를 모르는 모델은 걷기 첫 프레임)</summary>
    public bool HasStandPose => standPose.Count > 0;

    // 모델을 만든 직후, 애니메이션이 뼈를 움직이기 전에 부른다
    private void CaptureRestLegs()
    {
        restLegs.Clear();
        standPose.Clear();
        if (!standOnFourFeet || BoneMap.FrontLegs.Count != 2 || BoneMap.BackLegs.Count != 2) return;
        var toModel = Quaternion.Inverse(modelRoot.rotation);
        foreach (var leg in Legs())
            foreach (var t in leg.GetComponentsInChildren<Transform>(true))   // 부모가 먼저 나온다
                restLegs.Add((t, t == leg ? toModel * t.rotation : t.localRotation, t == leg));
    }

    private Transform[] Legs() => new[] { BoneMap.FrontLegL, BoneMap.FrontLegR, BoneMap.BackLegL, BoneMap.BackLegR };

    private void ApplyRestLegs()
    {
        foreach (var (bone, rot, isRoot) in restLegs)
            if (isRoot) bone.rotation = modelRoot.rotation * rot;
            else bone.localRotation = rot;
    }

    // 걷기 첫 프레임 자세에서 부른다. 끝나면 선 자세 (쓸 수 없으면 걷기 첫 프레임 그대로)
    private void BuildStandPose()
    {
        if (restLegs.Count == 0) return;
        var body = FindWalkDrivenBodyBone();
        if (body == null || !TryFeet(out _, out float ground, out float height)) return;

        var walkPos = body.localPosition;
        var walkRot = body.localRotation;
        var before = System.Array.ConvertAll(anim.GetComponentsInChildren<Transform>(true), t => (t, t.localPosition, t.localRotation));
        var frame = MeasureFrame;
        Vector3[] feet = null;
        for (int i = 0; i < 4; i++)
        {
            ApplyRestLegs();
            if (!TryFeet(out feet, out float lowest, out _)) break;
            // 앞발 쌍과 뒷발 쌍, 왼발 쌍과 오른발 쌍의 높이를 맞춘다
            var length = (feet[0] + feet[1] - feet[2] - feet[3]) / 2f;
            var side = (feet[1] + feet[3] - feet[0] - feet[2]) / 2f;
            float pitch = Mathf.Atan2(length.y, Flat(length).magnitude) * Mathf.Rad2Deg;
            float roll = Mathf.Atan2(side.y, Flat(side).magnitude) * Mathf.Rad2Deg;
            var level = Quaternion.AngleAxis(pitch, frame.TransformDirection(Vector3.Cross(Vector3.up, Flat(length)).normalized)) *
                        Quaternion.AngleAxis(roll, frame.TransformDirection(Vector3.Cross(Vector3.up, Flat(side)).normalized));
            var pivot = BoneMap.Hips != null ? BoneMap.Hips.position : body.position;
            body.SetPositionAndRotation(pivot + level * (body.position - pivot) + frame.TransformVector(Vector3.up * (ground - lowest)),
                level * body.rotation);
        }
        ApplyRestLegs();
        bool ok = TryFeet(out feet, out float low, out _);
        if (ok) body.position += frame.TransformVector(Vector3.up * (ground - low));   // 바닥 높이는 걷기 첫 프레임과 같게

        float gap = 0f;
        if (ok) foreach (var f in feet) gap = Mathf.Max(gap, f.y - low);
        float tilt = Quaternion.Angle(walkRot, body.localRotation);
        if (!ok || gap > height * MaxStandFootGap || tilt > MaxStandTilt)
        {
            foreach (var (t, p, r) in before) t.SetLocalPositionAndRotation(p, r);
            Debug.LogWarning($"[GlbLoader] 네 발로 선 자세를 만들지 못해 걷기 첫 프레임으로 멈춥니다 (발 높이 차 {gap / height:P1}, 몸 기울기 {tilt:0.0}도)");
            return;
        }
        standPose.Add((body, body.localPosition, body.localRotation));
        foreach (var (bone, _, _) in restLegs) standPose.Add((bone, bone.localPosition, bone.localRotation));
        Debug.Log($"[GlbLoader] 네 발로 선 자세: 발 높이 차 {gap / height:P1}, 몸 기울기 {tilt:0.0}도, 몸 높이 변화 {(body.localPosition - walkPos).magnitude:0.####} ({body.name})");
    }

    // 지금 자세(걷기 첫 프레임) 위에 선 자세를 덧씌운다
    private void ApplyStandPose()
    {
        foreach (var (bone, pos, rot) in standPose) bone.SetLocalPositionAndRotation(pos, rot);
    }

    // 멈춘 자세: 걷기 첫 프레임 + 네 발로 선 다리
    private void SnapToStandPose()
    {
        SnapToWalkFirstFrame();
        ApplyStandPose();
    }

    // 몸 전체를 움직이는 뼈 중 걷기 클립이 매 프레임 값을 쓰는 가장 위의 것.
    // 클립이 쓰지 않는 뼈를 바꾸면 걷기 시작한 뒤에도 선 자세 값이 남는다
    private Transform FindWalkDrivenBodyBone()
    {
        if (BoneMap.Hips == null) return null;
        var chain = new List<Transform>();
        for (var t = BoneMap.Hips; t != null && t != anim.transform; t = t.parent) chain.Add(t);
        chain.Reverse();
        var clip = anim.GetClip(walkClip);
        foreach (var t in chain)
        {
            foreach (var leg in Legs()) if (!leg.IsChildOf(t)) return null;
            var pos = t.localPosition;
            var rot = t.localRotation;
            t.SetLocalPositionAndRotation(pos + Vector3.one, rot * Quaternion.Euler(0f, 90f, 0f));
            clip.SampleAnimation(anim.gameObject, 0f);
            bool driven = (t.localPosition - pos).sqrMagnitude < 1e-6f && Quaternion.Angle(t.localRotation, rot) < 0.1f;
            t.SetLocalPositionAndRotation(pos, rot);
            if (driven) return t;
        }
        return null;
    }

    // 다리마다 발바닥(가장 낮은 정점들의 가운데, 높이는 가장 낮은 값). MeasureFrame 로컬, 앞L 앞R 뒤L 뒤R 순.
    // ground: 네 발 중 가장 낮은 높이, height: 다리 정점들의 전체 높이 (비율 기준)
    private bool TryFeet(out Vector3[] feet, out float ground, out float height)
    {
        var legs = Legs();
        feet = new Vector3[4];
        ground = float.PositiveInfinity;
        height = 0f;
        var points = new List<Vector3>[4];
        for (int i = 0; i < 4; i++) points[i] = new List<Vector3>();
        var toFrame = MeasureFrame.worldToLocalMatrix;
        foreach (var smr in ModelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            var bones = smr.bones;
            var bind = mesh.bindposes;
            var weights = mesh.boneWeights;
            if (bones.Length == 0 || bind.Length != bones.Length || weights.Length != mesh.vertexCount) continue;
            var m = new Matrix4x4[bones.Length];
            var legOf = new int[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                legOf[b] = bones[b] == null ? -1 : System.Array.FindIndex(legs, l => bones[b].IsChildOf(l));
                if (bones[b] != null) m[b] = toFrame * bones[b].localToWorldMatrix * bind[b];
            }
            var verts = mesh.vertices;
            int count = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            for (int i = 0; i < verts.Length; i++)
            {
                int leg = legOf[weights[i].boneIndex0];   // 가장 큰 가중치의 뼈
                if (leg < 0) continue;
                var w = RenderedWeights(weights[i], count);
                points[leg].Add(m[w.boneIndex0].MultiplyPoint3x4(verts[i]) * w.weight0 + m[w.boneIndex1].MultiplyPoint3x4(verts[i]) * w.weight1 +
                                m[w.boneIndex2].MultiplyPoint3x4(verts[i]) * w.weight2 + m[w.boneIndex3].MultiplyPoint3x4(verts[i]) * w.weight3);
            }
        }
        for (int i = 0; i < 4; i++)
        {
            if (points[i].Count == 0) return false;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var p in points[i]) { min = Mathf.Min(min, p.y); max = Mathf.Max(max, p.y); }
            var sum = Vector3.zero;
            int n = 0;
            foreach (var p in points[i]) if (p.y <= min + (max - min) * 0.05f) { sum += p; n++; }
            feet[i] = new Vector3(sum.x / n, min, sum.z / n);
            ground = Mathf.Min(ground, min);
            height = Mathf.Max(height, max - min);
        }
        return height > 0f;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
