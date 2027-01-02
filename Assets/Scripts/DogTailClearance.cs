// 27일차: 꼬리가 걷기·멈추기·흔들기 중 어디서든 몸에 닿지 않는 조절값을 찾는다.
// 불러올 때 여러 자세(걷기, idle, 둘 사이 블렌드)의 몸 정점을 한 번 계산해 두고, 조절값마다 꼬리 정점만 다시 계산해 거리를 잰다.
// 뼈를 실제로 움직이지 않으므로 걷는 중이나 슬라이더를 끄는 중에도 쓸 수 있다. 좌표는 모두 측정 기준(DogRoot) 로컬.
// 자세는 DogPoseSet에 담긴 뼈 행렬로 받는다. 만드는 쪽은 TailLimiter
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public class DogTailClearance
{
    /// <summary>스킨 정점 하나. 뼈 번호는 Skin.Bones 안 번호</summary>
    public struct Skin
    {
        public Vector3[] Vertices;
        public BoneWeight[] Weights;   // 화면에 실제로 쓰는 가중치 (합 1)
        public Transform[] Bones;      // 꼬리 뼈를 가려내는 데만 쓴다. 자리는 DogPoseSet에서 읽는다
        public Matrix4x4[] Bindposes;
    }

    /// <summary>코드 idle의 꼬리 흔들기를 다시 계산하기 위한 값 (뼈 순번, 시각, 흔들기 전체 각도 → 로컬 회전)</summary>
    public delegate Quaternion WagRotation(int tailIndex, float time, float wagAngle);

    /// <summary>가장 가까운 쌍</summary>
    public struct Hit
    {
        public string Pose;
        public float Distance;                 // 안전 거리 이상이면 무한대
        public (int skin, int index) Tail, Body;
    }

    // 자세들을 여러 스레드로 나눠 재므로 스레드마다 따로 쓰는 계산 공간
    private sealed class Scratch
    {
        public Matrix4x4[] NodeWorld;
        public Matrix4x4[][] TailMatrix;
        public Vector3[] TipPoints;
        public PointHash TipHash;
    }

    private sealed class Pose
    {
        public string Name;
        public float IdleWeight, IdleTime;    // 코드 idle이 섞인 비중. 0이면 흔들기와 관계없음
        public Matrix4x4 TailParent;          // 꼬리 첫 뼈의 부모 → 기준 좌표
        public Vector3[] LocalPos, LocalScale;
        public Quaternion[] LocalRot;         // idle이 섞였으면 걷기 쪽 회전
        public Vector3[] TipFixed, MixedFixed;
        public PointHash Body;                // 꼬리 조절로 움직이지 않는 몸 정점
        public float Floor;                   // 이 자세에서 지켜야 할 거리
    }

    // nodes: 꼬리 첫 뼈와 자손 전체 (DogPoseSet.TailNodes)
    private readonly int[] nodeParent;        // nodes 안 부모 번호 (첫 뼈는 -1)
    private readonly int[] nodeTailIndex;     // Tail 안 순번, 아니면 -1
    private readonly Skin[] skins;
    private readonly int[][] boneNode;        // skin별 뼈 → nodes 번호 (꼬리가 아니면 -1)
    private readonly Vector3[] axes;
    private readonly WagRotation wag;
    private readonly List<(int skin, int index)> tips, body, mixed;
    private readonly List<Pose> poses;
    private readonly ThreadLocal<Scratch> scratch;
    private float[] floors;                      // SetFloors로 정한 자세별 거리 (만든 순서)
    private readonly object poseOrder = new();   // IsSafe가 자세 순서를 바꾸므로 여러 곳에서 동시에 불러도 한 번에 하나씩


    /// <summary>지켜야 할 거리 (기준 좌표 단위)</summary>
    public float SafeDistance { get; }
    /// <summary>잰 자세 묶음. 정점만 나눈 것(공개 생성자)이면 null</summary>
    public DogPoseSet PoseSet { get; }
    public int PoseCount => poses.Count;
    public int TipCount => tips.Count;
    public int BodyCount => body.Count + mixed.Count;

    /// <summary>정점과 뼈를 나누기만 한다. 뼈를 읽으므로 화면 쪽에서 만든다. 재려면 WithPoses로 자세를 준다</summary>
    /// <param name="nodes">꼬리 첫 뼈와 자손 전체 (DogPoseSet.TailNodes)</param>
    /// <param name="isTip">잴 꼬리 정점 (skin, 정점 번호)</param>
    /// <param name="isBody">잴 몸 정점</param>
    public DogTailClearance(Transform[] nodes, Transform[] tail, Skin[] skins, Vector3[] axes, float safeDistance, WagRotation wag,
        Func<int, int, bool> isTip, Func<int, int, bool> isBody)
    {
        this.skins = skins;
        this.axes = axes;
        this.wag = wag;
        SafeDistance = safeDistance;
        tips = new();
        body = new();
        mixed = new();
        nodeParent = Array.ConvertAll(nodes, t => t == nodes[0] ? -1 : Array.IndexOf(nodes, t.parent));
        nodeTailIndex = Array.ConvertAll(nodes, t => Array.IndexOf(tail, t));
        boneNode = Array.ConvertAll(skins, s => Array.ConvertAll(s.Bones, b => Array.IndexOf(nodes, b)));
        for (int s = 0; s < skins.Length; s++)
            for (int i = 0; i < skins[s].Vertices.Length; i++)
            {
                if (isTip(s, i)) tips.Add((s, i));
                else if (isBody(s, i)) (UsesTail(s, skins[s].Weights[i]) ? mixed : body).Add((s, i));
            }
    }

    private DogTailClearance(DogTailClearance source, DogPoseSet poseSet, int threads, CancellationToken cancel)
    {
        (skins, axes, wag, SafeDistance, floors) = (source.skins, source.axes, source.wag, source.SafeDistance, source.floors);
        (nodeParent, nodeTailIndex, boneNode) = (source.nodeParent, source.nodeTailIndex, source.boneNode);
        (tips, body, mixed) = (source.tips, source.body, source.mixed);
        PoseSet = poseSet;
        scratch = new ThreadLocal<Scratch>(CreateScratch);
        poses = CreatePoses(poseSet, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancel });
        if (floors == null) return;   // 첫 자세들. SetFloors로 정한다
        for (int i = 0; i < poses.Count; i++) poses[i].Floor = floors[i];
    }

    /// <summary>이 자세들을 재는 것을 만든다 (부위 조절 전 자세, 스킨 순서는 skins와 같다). 몸 모양만 바뀐 같은 자세들(DogPoseSet.WithLeg)이면 지켜야 할 거리는 SetFloors로 정한 것을 그대로 쓴다. 다른 스레드에서 불러도 된다</summary>
    public DogTailClearance WithPoses(DogPoseSet poseSet, int threads, CancellationToken cancel) => new(this, poseSet, threads, cancel);

    private Scratch CreateScratch()
    {
        var points = new Vector3[tips.Count];
        return new Scratch
        {
            NodeWorld = new Matrix4x4[nodeParent.Length], TailMatrix = Array.ConvertAll(boneNode, b => new Matrix4x4[b.Length]),
            TipPoints = points, TipHash = new PointHash(points, SafeDistance),
        };
    }

    // 자세끼리 관계가 없어 나눠 만든다. 순서는 poseSet과 같다
    private List<Pose> CreatePoses(DogPoseSet poseSet, ParallelOptions options)
    {
        var made = new Pose[poseSet.Poses.Count];
        Parallel.For(0, made.Length, options, i => made[i] = CreatePose(poseSet.Poses[i]));
        return new List<Pose>(made);
    }

    private bool UsesTail(int skin, BoneWeight w)
    {
        var map = boneNode[skin];
        return (w.weight0 > 0f && map[w.boneIndex0] >= 0) || (w.weight1 > 0f && map[w.boneIndex1] >= 0) ||
               (w.weight2 > 0f && map[w.boneIndex2] >= 0) || (w.weight3 > 0f && map[w.boneIndex3] >= 0);
    }

    // 자세마다 꼬리 조절로 움직이지 않는 몸 정점을 미리 계산해 둔다. 여러 스레드에서 부른다
    private Pose CreatePose(DogPoseSet.Pose source)
    {
        var fixedMatrix = new Matrix4x4[skins.Length][];
        for (int s = 0; s < skins.Length; s++)
        {
            var skin = skins[s];
            fixedMatrix[s] = new Matrix4x4[skin.Bones.Length];   // 꼬리 뼈는 0 행렬로 두어 더해지지 않게
            for (int b = 0; b < skin.Bones.Length; b++)
                if (boneNode[s][b] < 0) fixedMatrix[s][b] = source.Bones[s][b] * skin.Bindposes[b];
        }
        Vector3[] Points(List<(int skin, int index)> list)
        {
            var result = new Vector3[list.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = Skinned(fixedMatrix[list[i].skin], skins[list[i].skin], list[i].index);
            return result;
        }
        var bodyHash = new PointHash(Points(body), SafeDistance);
        bodyHash.Rebuild();
        return new Pose
        {
            Name = source.Name, IdleWeight = source.IdleWeight, IdleTime = source.IdleTime,
            TailParent = source.TailParent, LocalPos = source.TailPos, LocalScale = source.TailScale, LocalRot = source.TailRot,
            TipFixed = Points(tips), MixedFixed = Points(mixed), Body = bodyHash,
            Floor = SafeDistance,
        };
    }

    private static Vector3 Skinned(Matrix4x4[] m, in Skin skin, int i)
    {
        var v = skin.Vertices[i];
        ref readonly var w = ref skin.Weights[i];
        var p = Vector3.zero;
        if (w.weight0 > 0f) p += m[w.boneIndex0].MultiplyPoint3x4(v) * w.weight0;
        if (w.weight1 > 0f) p += m[w.boneIndex1].MultiplyPoint3x4(v) * w.weight1;
        if (w.weight2 > 0f) p += m[w.boneIndex2].MultiplyPoint3x4(v) * w.weight2;
        if (w.weight3 > 0f) p += m[w.boneIndex3].MultiplyPoint3x4(v) * w.weight3;
        return p;
    }

    /// <summary>조절 전부터 안전 거리보다 가까운 자세는 그 거리를 기준으로 삼는다 (조절 때문에 더 가까워지는 것만 막음). 첫 자세들로 만든 직후 한 번 부른다</summary>
    public void SetFloors(float[] zeroAngles, float minWagAngle, int threads, CancellationToken cancel)
    {
        Parallel.ForEach(poses, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancel }, p => p.Floor = Mathf.Min(SafeDistance, Measure(p, zeroAngles, 1f, minWagAngle).Distance * 0.999f));
        floors = poses.ConvertAll(p => p.Floor).ToArray();
    }

    /// <summary>지켜야 할 거리보다 가까운 자세가 있는지. 있으면 가장 많이 가까워진 자리와 그 자세에서 지켜야 할 거리</summary>
    public bool IsCloserThanFloor(float[] angles, float length, float wagAngle, int threads, out Hit worst, out float floor)
    {
        lock (poseOrder)
        {
            var hits = new Hit[poses.Count];
            Parallel.For(0, hits.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, i => hits[i] = Measure(poses[i], angles, length, wagAngle));
            worst = default;
            floor = 0f;
            float most = 0f;
            for (int i = 0; i < hits.Length; i++)
            {
                float closer = poses[i].Floor - hits[i].Distance;
                if (closer > most) (most, worst, floor) = (closer, hits[i], poses[i].Floor);
            }
            return most > 0f;
        }
    }

    /// <summary>모든 자세에서 기준 거리를 지키는지. blocked: 지키지 못했을 때 걸린 자리. threads: 함께 쓸 스레드 수 (-1이면 제한 없음)</summary>
    public bool IsSafe(float[] angles, float length, float wagAngle, int threads, out Hit blocked)
    {
        lock (poseOrder)
        {
            // 바로 전에 걸린 자세가 맨 앞에 있다. 다음 값도 같은 자세에서 걸리는 일이 많아 이것만으로 끝나는 경우가 많다
            int blockedAt = -1;
            var found = Measure(poses[0], angles, length, wagAngle);
            if (found.Distance < poses[0].Floor) blockedAt = 0;
            else
            {
                var gate = new object();
                Parallel.For(1, poses.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, (i, state) =>
                {
                    if (state.IsStopped) return;
                    var hit = Measure(poses[i], angles, length, wagAngle);
                    if (hit.Distance >= poses[i].Floor) return;
                    lock (gate) { found = hit; blockedAt = i; }
                    state.Stop();
                });
            }
            blocked = blockedAt < 0 ? default : found;
            if (blockedAt < 0) return true;
            (poses[0], poses[blockedAt]) = (poses[blockedAt], poses[0]);
            return false;
        }
    }

    /// <summary>모든 자세 중 가장 가까운 쌍</summary>
    public Hit Closest(float[] angles, float length, float wagAngle, int threads)
    {
        lock (poseOrder)
        {
            var hits = new Hit[poses.Count];
            Parallel.For(0, hits.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, i => hits[i] = Measure(poses[i], angles, length, wagAngle));
            var best = hits[0];
            foreach (var h in hits) if (h.Distance < best.Distance) best = h;
            return best;
        }
    }
    // 여러 스레드에서 부른다: 자세와 스킨은 읽기만 하고 계산 공간은 스레드마다 따로다
    private Hit Measure(Pose p, float[] angles, float length, float wagAngle)
    {
        var work = scratch.Value;
        var nodeWorld = work.NodeWorld;
        var tailMatrix = work.TailMatrix;
        var tipPoints = work.TipPoints;
        // DogBodyAdjuster.Apply와 같은 계산: 회전 = 애니메이션 x 조절, 위치 = 첫 뼈만 빼고 길이 배율
        for (int n = 0; n < nodeWorld.Length; n++)
        {
            int k = nodeTailIndex[n];
            var rot = p.LocalRot[n];
            var pos = p.LocalPos[n];
            if (k >= 0)
            {
                if (p.IdleWeight > 0f) rot = Quaternion.Slerp(rot, wag(k, p.IdleTime, wagAngle), p.IdleWeight);
                rot *= Quaternion.AngleAxis(angles[k], axes[k]);
                if (k > 0) pos *= length;
            }
            nodeWorld[n] = (nodeParent[n] < 0 ? p.TailParent : nodeWorld[nodeParent[n]]) * Matrix4x4.TRS(pos, rot, p.LocalScale[n]);
        }
        for (int s = 0; s < skins.Length; s++)
            for (int b = 0; b < tailMatrix[s].Length; b++)
                if (boneNode[s][b] >= 0) tailMatrix[s][b] = nodeWorld[boneNode[s][b]] * skins[s].Bindposes[b];

        float bestSq = float.PositiveInfinity;
        var hit = new Hit { Pose = p.Name, Distance = float.PositiveInfinity };
        for (int i = 0; i < tipPoints.Length; i++)
        {
            tipPoints[i] = p.TipFixed[i] + Skinned(tailMatrix[tips[i].skin], skins[tips[i].skin], tips[i].index);
            int near = p.Body.Nearest(tipPoints[i], ref bestSq);
            if (near >= 0) { hit.Tail = tips[i]; hit.Body = body[near]; }
        }
        if (mixed.Count > 0)
        {
            work.TipHash.Rebuild();
            for (int i = 0; i < mixed.Count; i++)
            {
                int near = work.TipHash.Nearest(p.MixedFixed[i] + Skinned(tailMatrix[mixed[i].skin], skins[mixed[i].skin], mixed[i].index), ref bestSq);
                if (near >= 0) { hit.Tail = tips[near]; hit.Body = mixed[i]; }
            }
        }
        if (bestSq < SafeDistance * SafeDistance) hit.Distance = Mathf.Sqrt(bestSq);
        return hit;
    }
    /// <summary>한 칸 = 안전 거리인 해시 격자. 이웃 27칸만 보므로 안전 거리 안쪽은 정확하고 그 밖은 놓칠 수 있다</summary>
    private sealed class PointHash
    {
        private const int Size = 1 << 12;
        private readonly Vector3[] points;
        private readonly float cell;
        private readonly int[] head = new int[Size], next;
        private Vector3 min, max;

        public PointHash(Vector3[] points, float cell)
        {
            this.points = points;
            this.cell = cell;
            next = new int[points.Length];
        }

        private static int Hash(int x, int y, int z) => (x * 73856093 ^ y * 19349663 ^ z * 83492791) & (Size - 1);

        public void Rebuild()
        {
            Array.Fill(head, -1);
            min = Vector3.positiveInfinity;
            max = Vector3.negativeInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                int h = Hash(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
                next[i] = head[h];
                head[h] = i;
            }
        }

        /// <summary>bestSq보다 가까운 점이 있으면 bestSq를 줄이고 그 번호를, 없으면 -1을 돌려준다</summary>
        public int Nearest(Vector3 p, ref float bestSq)
        {
            if (p.x < min.x - cell || p.y < min.y - cell || p.z < min.z - cell ||
                p.x > max.x + cell || p.y > max.y + cell || p.z > max.z + cell) return -1;
            int best = -1;
            int cx = Mathf.FloorToInt(p.x / cell), cy = Mathf.FloorToInt(p.y / cell), cz = Mathf.FloorToInt(p.z / cell);
            for (int x = cx - 1; x <= cx + 1; x++)
            for (int y = cy - 1; y <= cy + 1; y++)
            for (int z = cz - 1; z <= cz + 1; z++)
                for (int i = head[Hash(x, y, z)]; i >= 0; i = next[i])
                {
                    float dx = points[i].x - p.x, dy = points[i].y - p.y, dz = points[i].z - p.z;
                    float d = dx * dx + dy * dy + dz * dz;
                    if (d < bestSq) { bestSq = d; best = i; }
                }
            return best;
        }
    }
}
