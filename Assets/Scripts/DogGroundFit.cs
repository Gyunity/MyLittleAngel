// 자세를 바꾼 뒤 모델(Model)의 높이를 옮겨, 바닥에 닿는 점의 가장 낮은 높이를 바꾸기 전과 같게 한다. 언제 부를지는 DogBodyAdjuster가 맡는다.
// 가장 낮은 발을 바닥에 붙이는 것이 아니다. 조절하기 전에도 자세마다 조금 뜨거나 묻히므로 그 모습을 그대로 지킨다 (Docs/leg-head-plan.md "발 바닥 맞춤").
// 어느 부위가 닿는지는 모른다: 선 자세는 네 다리를 넘기고, 엎드리기처럼 닿는 곳이 다른 자세는 SetContacts로 부위와 클립만 바꾼다.
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class DogGroundFit
{
    private const int PosesPerClip = 16;

    // 정점 하나: 붙은 뼈 번호(heights의 자리)와 가중치
    private struct Point
    {
        public Vector3 Position;
        public int B0, B1, B2, B3;
        public float W0, W1, W2, W3;
    }

    private Transform model;
    private Animation animation;
    private Transform[] parts = Array.Empty<Transform>();
    private string[] clips = Array.Empty<string>();
    private Point[] points;             // null이면 아직 고르지 않음
    private Transform[] bones;
    private Matrix4x4[] bindposes;
    private Vector4[] heights;          // 뼈마다 "정점 → 월드 높이" 한 줄. 매 프레임 다시 채운다
    private float before;
    private Vector3 savedPosition;
    private bool applied;

    public bool CanFit => model != null && parts.Length > 0;
    /// <summary>고른 접촉점 수. 처음 쓸 때 고르므로 그 전에는 0</summary>
    public int PointCount => points?.Length ?? 0;

    /// <summary>새 모델에 연결한다. 접촉점은 처음 필요할 때 고른다</summary>
    /// <param name="model">높이를 옮길 Transform. 강아지를 놓는 자리(DogRoot)가 아니다</param>
    public void Bind(Transform model, Animation animation, Transform[] parts, params string[] clips)
    {
        Unbind();
        this.model = model;
        this.animation = animation;
        SetContacts(parts, clips);
    }

    /// <summary>바닥에 닿는 곳을 바꾼다. 되돌린 상태에서 부른다</summary>
    /// <param name="parts">닿는 부위의 뿌리 뼈 (자손 포함). 부위마다 따로 고른다</param>
    /// <param name="clips">접촉점을 찾아볼 클립 이름</param>
    public void SetContacts(Transform[] parts, params string[] clips)
    {
        this.parts = Array.FindAll(parts, p => p != null);
        this.clips = Array.FindAll(clips, c => !string.IsNullOrEmpty(c));
        points = null;
    }

    public void Unbind()
    {
        Restore();
        model = null;
        animation = null;
        parts = Array.Empty<Transform>();
        clips = Array.Empty<string>();
        points = null;
        bones = null;
        bindposes = null;
        heights = null;
    }

    /// <summary>조절을 걸기 직전에 부른다. 지금 자세의 가장 낮은 높이를 기억한다</summary>
    public void Begin()
    {
        if (points == null) PickPoints();
        before = Lowest();
    }

    /// <summary>조절을 건 뒤에 부른다. 달라진 높이만큼 모델을 되돌린다</summary>
    public void End()
    {
        if (points.Length == 0) return;
        savedPosition = model.localPosition;
        model.position += Vector3.up * (before - Lowest());
        applied = true;
    }

    public void Restore()
    {
        if (!applied) return;
        applied = false;
        if (model != null) model.localPosition = savedPosition;
    }

    // 매 프레임 두 번 돈다. 새 메모리를 만들지 않는다
    private float Lowest()
    {
        for (int i = 0; i < bones.Length; i++) heights[i] = (bones[i].localToWorldMatrix * bindposes[i]).GetRow(1);
        float min = float.PositiveInfinity;
        for (int i = 0; i < points.Length; i++) min = Mathf.Min(min, Height(points[i], heights));
        return min;
    }

    private static float Height(in Point p, Vector4[] rows) =>
        At(rows[p.B0], p.Position) * p.W0 + At(rows[p.B1], p.Position) * p.W1 + At(rows[p.B2], p.Position) * p.W2 + At(rows[p.B3], p.Position) * p.W3;

    private static float At(in Vector4 row, in Vector3 v) => row.x * v.x + row.y * v.y + row.z * v.z + row.w;

    // 부위마다 여러 자세에서 가장 낮은 정점을 모은다. 발끝 뼈로 고르지 않는다 (8a10은 발끝 뼈에 붙은 정점이 거의 없다)
    private void PickPoints()
    {
        var allBones = new List<Transform>();
        var allBinds = new List<Matrix4x4>();
        var candidates = new List<Point>();
        var partOf = new List<int>();
        foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            var skinBones = smr.bones;
            var binds = mesh.bindposes;
            var weights = mesh.boneWeights;
            if (skinBones.Length == 0 || binds.Length != skinBones.Length || weights.Length != mesh.vertexCount) continue;
            int start = allBones.Count;
            var boneParts = Array.ConvertAll(skinBones, b => b == null ? -1 : Array.FindIndex(parts, p => b.IsChildOf(p)));
            allBones.AddRange(Array.ConvertAll(skinBones, b => b != null ? b : smr.transform));
            allBinds.AddRange(binds);
            var vertices = mesh.vertices;
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            for (int i = 0; i < vertices.Length; i++)
            {
                int part = boneParts[weights[i].boneIndex0];   // 가장 큰 가중치의 뼈
                if (part < 0) continue;
                var w = GlbRuntimeLoader.RenderedWeights(weights[i], weightCount);
                partOf.Add(part);
                candidates.Add(new Point
                {
                    Position = vertices[i], W0 = w.weight0, W1 = w.weight1, W2 = w.weight2, W3 = w.weight3,
                    B0 = start + w.boneIndex0, B1 = start + w.boneIndex1, B2 = start + w.boneIndex2, B3 = start + w.boneIndex3,
                });
            }
        }

        var rows = new Vector4[allBones.Count];
        var picked = new SortedSet<int>();
        var lowest = new float[parts.Length];
        var lowestAt = new int[parts.Length];
        ForEachPose(() =>
        {
            for (int i = 0; i < rows.Length; i++) rows[i] = (allBones[i].localToWorldMatrix * allBinds[i]).GetRow(1);
            Array.Fill(lowest, float.PositiveInfinity);
            Array.Fill(lowestAt, -1);
            for (int i = 0; i < candidates.Count; i++)
            {
                float y = Height(candidates[i], rows);
                if (y < lowest[partOf[i]]) (lowest[partOf[i]], lowestAt[partOf[i]]) = (y, i);
            }
            foreach (int i in lowestAt) if (i >= 0) picked.Add(i);
        });

        // 고른 점이 쓰는 뼈만 남긴다
        var slots = new Dictionary<int, int>();
        int Slot(int bone, float weight)
        {
            if (weight <= 0f) return 0;
            if (!slots.TryGetValue(bone, out int slot)) slots[bone] = slot = slots.Count;
            return slot;
        }
        var result = new List<Point>();
        foreach (int i in picked)
        {
            var p = candidates[i];
            (p.B0, p.B1, p.B2, p.B3) = (Slot(p.B0, p.W0), Slot(p.B1, p.W1), Slot(p.B2, p.W2), Slot(p.B3, p.W3));
            result.Add(p);
        }
        points = result.ToArray();
        bones = new Transform[slots.Count];
        bindposes = new Matrix4x4[slots.Count];
        heights = new Vector4[slots.Count];
        foreach (var (bone, slot) in slots) (bones[slot], bindposes[slot]) = (allBones[bone], allBinds[bone]);
    }

    // 지금 자세와 클립들의 자세에서 action을 부르고 지금 자세로 돌아온다
    private void ForEachPose(Action action)
    {
        action();
        if (animation == null) return;
        var all = animation.GetComponentsInChildren<Transform>(true);
        var pose = Array.ConvertAll(all, t => (t.localPosition, t.localRotation, t.localScale));
        var found = Array.FindAll(Array.ConvertAll(clips, animation.GetClip), c => c != null);
        for (int c = 0; c < found.Length; c++)
            for (int i = 0; i < PosesPerClip; i++)
            {
                Sample(found[c], i);
                action();
                if (c + 1 == found.Length) continue;
                // 다음 클립으로 넘어가는 중간 (걷다가 멈추는 중)
                var from = Array.ConvertAll(all, t => (t.localPosition, t.localRotation));
                Sample(found[c + 1], 0);
                for (int b = 0; b < all.Length; b++)
                    all[b].SetLocalPositionAndRotation(Vector3.Lerp(from[b].localPosition, all[b].localPosition, 0.5f),
                        Quaternion.Slerp(from[b].localRotation, all[b].localRotation, 0.5f));
                action();
            }
        for (int i = 0; i < all.Length; i++)
        {
            all[i].SetLocalPositionAndRotation(pose[i].localPosition, pose[i].localRotation);
            all[i].localScale = pose[i].localScale;
        }

        void Sample(AnimationClip clip, int i) => clip.SampleAnimation(animation.gameObject, clip.length * i / PosesPerClip);
    }
}
