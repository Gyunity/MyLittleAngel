// 꼬리 한계를 재는 데 쓰는 꼬리 정점과 몸 정점을 고른다. 모델마다 한 번 만들고 TailLimiter가 쓴다.
// 만들 때만 뼈와 메시를 읽으므로 화면 쪽에서 만들고, 만든 뒤에는 값만 있다.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>꼬리 정점과 몸 정점 구분. 조절 전 서 있는 자세에서 한 번 정한다</summary>
public sealed class TailSurface
{
    // 꼬리 끝 정점 / 몸 정점 판정 기준.
    // 꼬리 끝이 등에 붙은 모델(Meshy)은 붙은 부분의 메시가 하나로 이어져 있고 그 띠의 정점은 꼬리와 몸 가중치가 섞여 있다.
    // 예전 기준(끝 뼈 0.5 이상 vs 꼬리 0.01 미만)은 이 띠를 양쪽에서 모두 빼서 붙어 있어도 3.6cm로 나왔다 (12/10 Play).
    // 지금 기준: 꼬리 가중치 0.5 이상 vs 0.5 미만 = 각 정점을 더 많이 따르는 쪽으로 나눔.
    // GLB 바인드 포즈 분석: Meshy 0.4% (붙음), SampleDog 11.2% (떨어짐)
    public const float TipMinWeight = 0.5f;
    public const float BodyMaxTailWeight = 0.5f;

    /// <summary>조절 전 서 있는 자세. 좌표는 측정 기준(DogRoot) 로컬이고, 정점은 renderers 순서</summary>
    public struct Rest
    {
        public List<Vector3> Points;
        public List<float> TailWeights;
        public Vector3 TailRoot, Forward;
        public float FirstSegment;     // 꼬리 첫 마디 길이
        public float BodyLength;
    }

    public DogTailClearance.Skin[] Skins { get; private set; }
    public Transform[] Tail { get; private set; }
    /// <summary>조절 전 몸 길이 (비율의 기준)</summary>
    public float BodyLength { get; private set; }
    public int TipCount { get; private set; }
    public int BodyCount { get; private set; }
    private int[] starts;              // 스킨별 첫 정점의 순번
    private bool[] isTip, isBody;
    private Rest rest;

    private TailSurface() { }

    public bool IsTip(int skin, int index) => isTip[starts[skin] + index];
    public bool IsBody(int skin, int index) => isBody[starts[skin] + index];

    /// <summary>이 모델에 있는 정점을 가리키는지 (저장된 결과를 쓰기 전에)</summary>
    public bool Has(DogTailClearance.Hit h)
    {
        bool In((int skin, int index) v) => v.skin >= 0 && v.skin < Skins.Length && v.index >= 0 && v.index < Skins[v.skin].Vertices.Length;
        return In(h.Tail) && In(h.Body);
    }

    /// <summary>뼈가 rest와 같은 자세일 때 부른다. 정점 수가 rest와 다르면 null</summary>
    public static TailSurface Build(Renderer[] renderers, DogBoneMap map, Matrix4x4 toFrame, Rest rest)
    {
        var tail = map.Tail;
        var skins = new List<DogTailClearance.Skin>();
        var starts = new List<int>();
        int count = 0;
        foreach (var r in renderers)
        {
            var mesh = GlbRuntimeLoader.GetSourceMesh(r);
            if (mesh == null || !mesh.isReadable) continue;
            int start = count;
            count += mesh.vertexCount;
            if (r is not SkinnedMeshRenderer smr || smr.bones.Length == 0 ||
                mesh.bindposes.Length != smr.bones.Length || mesh.boneWeights.Length != mesh.vertexCount) continue;
            int weightCount = smr.quality == SkinQuality.Auto ? (int)QualitySettings.skinWeights : (int)smr.quality;
            skins.Add(new DogTailClearance.Skin
            {
                Vertices = mesh.vertices, Bones = smr.bones, Bindposes = mesh.bindposes,
                Weights = Array.ConvertAll(mesh.boneWeights, w => GlbRuntimeLoader.RenderedWeights(w, weightCount)),
            });
            starts.Add(start);
        }
        if (count != rest.Points.Count) { Debug.LogWarning($"[GlbLoader] 꼬리 한계: 정점 수가 달라 재지 않습니다 ({count}/{rest.Points.Count})"); return null; }

        // 꼬리: 첫 마디를 뺀 나머지(첫 마디는 몸에 붙은 자리). 몸: 뿌리 둘레와 뿌리보다 뒤쪽을 뺀 나머지.
        // 꼬리가 닿을 수 없을 만큼 먼 정점(머리, 앞다리)도 뺀다
        var s = new TailSurface
        {
            Skins = skins.ToArray(), Tail = tail, starts = starts.ToArray(), rest = rest, BodyLength = Mathf.Max(rest.BodyLength, 1e-6f),
            isTip = new bool[count], isBody = new bool[count],
        };
        float chain = 0f, tipRadius = 0f;
        for (int i = 1; i < tail.Length; i++)
            chain += toFrame.MultiplyVector(tail[i].position - tail[i - 1].position).magnitude;
        var last = toFrame.MultiplyPoint3x4(map.TailTip.position);
        for (int k = 0; k < s.Skins.Length; k++)
        {
            var movable = Array.ConvertAll(s.Skins[k].Bones, b => b != null && map.IsTail(b) && (tail.Length == 1 || b != tail[0]) ? 1f : 0f);
            for (int i = 0; i < s.Skins[k].Vertices.Length; i++)
            {
                var w = s.Skins[k].Weights[i];
                int id = starts[k] + i;
                s.isTip[id] = movable[w.boneIndex0] * w.weight0 + movable[w.boneIndex1] * w.weight1 +
                              movable[w.boneIndex2] * w.weight2 + movable[w.boneIndex3] * w.weight3 >= TipMinWeight;
                if (s.isTip[id]) tipRadius = Mathf.Max(tipRadius, (rest.Points[id] - last).magnitude);
            }
        }
        float reach = chain * DogTailLimits.MaxLength + tipRadius + s.BodyLength * 0.15f;
        for (int id = 0; id < count; id++)
        {
            if (s.isTip[id] || rest.TailWeights[id] >= BodyMaxTailWeight) continue;
            var fromRoot = rest.Points[id] - rest.TailRoot;
            float d = fromRoot.magnitude;
            s.isBody[id] = d > rest.FirstSegment && d < reach && Vector3.Dot(fromRoot, rest.Forward) >= 0f;
        }
        for (int k = 0; k < s.Skins.Length; k++)
            for (int i = 0; i < s.Skins[k].Vertices.Length; i++)
                if (s.IsTip(k, i)) s.TipCount++;
                else if (s.IsBody(k, i)) s.BodyCount++;
        return s;
    }

    /// <summary>로그용 자리: 조절 전 서 있는 자세에서 꼬리 뿌리 기준 (몸 길이 대비 %)</summary>
    public string Where(DogTailClearance.Hit h)
    {
        string At((int skin, int index) v)
        {
            var d = (rest.Points[starts[v.skin] + v.index] - rest.TailRoot) / BodyLength * 100f;
            return $"뿌리에서 {d.magnitude:0}% (앞 {Vector3.Dot(d, rest.Forward):+0;-0;0}, 위 {d.y:+0;-0;0})";
        }
        return $"{h.Pose}, 꼬리 {At(h.Tail)} - 몸 {At(h.Body)}";
    }

    /// <summary>확인용: 정점 자리(rest와 같은 순서)를 직접 받아 잰 꼬리-몸 거리 / 몸 길이. 안전 거리의 2배보다 멀면 무한대, 재지 못하면 NaN.
    /// 한계 계산(DogTailClearance)을 검사하는 값이므로 그쪽 계산을 가져다 쓰지 않는다</summary>
    /// <param name="scale">rest를 잰 뒤 몸이 커진 배율</param>
    public float MeasureDirect(List<Vector3> points, float scale, float safeRatio)
    {
        if (points.Count != isTip.Length) return float.NaN;
        var tips = new List<Vector3>();
        var body = new List<Vector3>();
        for (int i = 0; i < points.Count; i++)
        {
            if (isTip[i]) tips.Add(points[i]);
            else if (isBody[i]) body.Add(points[i]);
        }
        float length = BodyLength * scale;
        float dist = NearestDistance(tips, body, length * safeRatio, 3, out bool beyond);
        return beyond ? float.PositiveInfinity : dist / length;
    }

    // a의 점과 b의 점 사이 최소 거리. b를 cell 크기 격자에 넣고 a의 각 점 주변을 고리 모양으로 넓혀 가며 찾는다 (정확한 값).
    // maxRings 고리 안에 없으면 beyond = true이고 (maxRings - 1) x cell을 돌려준다 (실제 거리는 그 이상)
    private static float NearestDistance(List<Vector3> a, List<Vector3> b, float cell, int maxRings, out bool beyond)
    {
        var grid = new Dictionary<Vector3Int, List<Vector3>>();
        Vector3Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
        foreach (var p in b)
        {
            var k = Key(p);
            if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<Vector3>();
            list.Add(p);
        }

        float bestSq = float.MaxValue;
        foreach (var p in a)
        {
            var c = Key(p);
            for (int r = 0; r <= maxRings; r++)
            {
                // r번째 고리의 점은 적어도 (r - 1) x cell 떨어져 있다. 이미 찾은 값보다 멀면 더 볼 필요 없음
                float lower = Mathf.Max(0, r - 1) * cell;
                if (lower * lower >= bestSq) break;
                for (int x = -r; x <= r; x++)
                for (int y = -r; y <= r; y++)
                for (int z = -r; z <= r; z++)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z))) != r) continue; // 고리 테두리만
                    if (!grid.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                    foreach (var q in list) bestSq = Mathf.Min(bestSq, (p - q).sqrMagnitude);
                }
            }
        }
        // 고리 maxRings까지 다 봤으므로 (maxRings - 1) x cell 안의 점은 모두 확인됨. 그 안에 없으면 그 이상
        float limit = (maxRings - 1) * cell;
        beyond = bestSq > limit * limit;
        return beyond ? limit : Mathf.Sqrt(bestSq);
    }
}
