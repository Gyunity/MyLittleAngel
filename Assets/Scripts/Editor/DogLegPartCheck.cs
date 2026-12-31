// 다리 비율(LegPart) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
// 가짜 뼈대에 작은 스킨을 붙여 뼈 목록, 범위, 정점 위치까지 본다. Play·모델·네트워크가 필요 없다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static DogBodyAdjusterCheck;
using Object = UnityEngine.Object;

public static class DogLegPartCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("다리: 0.05 단위로 맞추고, 0.98처럼 1.0이 되는 값은 정확히 1", SnapsExactly),
        ("다리 1.0: 보조 뼈 없음, 뼈 목록·범위·자세·정점이 전과 완전히 같음", OneIsIdentical),
        ("다리: 정점이 뼈 방향으로만 늘린 계산과 같고, 네 발끝이 같은 만큼 오르내림", StretchesAlongBone),
        ("다리 + 머리 + 꼬리: 3000프레임과 멈춘 1000프레임에도 쌓이지 않음", NoAccumulation),
        ("다리 + 머리 + 꼬리: Restore와 Reset 뒤 자세·뼈 목록·범위가 원래대로", RestoreAndReset),
        ("다리: 1.0과 1.2를 오가도 보조 뼈가 늘지 않고, 뼈 매핑에 걸리지 않음", ReusesHelpers),
        ("다리: 같은 프레임에 다시 연결해도 옛 보조 뼈가 잡히지 않음 (Destroy는 늦게 지움)", RebindBeforeDestroy),
        ("다리: 보조 뼈까지 담은 idle 클립을 틀어도 결과가 같음", ClipWithHelpers),
        ("다리: 추천값·꼬리 한계 뒤에도 값이 남고, 꼬리 한계에 넘기는 값은 그대로", KeepsLegValue),
        ("다리 저장: 예전 파일과 숫자가 아닌 값은 1, 다른 값과 job은 그대로 읽음", Storage),
        ("다리: 다리 뼈를 찾지 못한 모델은 조절하지 않음", MissingBones),
    };

    // ---------- 스킨이 붙은 가짜 강아지 ----------

    internal sealed class SkinRig : IDisposable
    {
        public readonly Rig Rig;
        public readonly SkinnedMeshRenderer Skin;
        public readonly Transform[] Bones;   // 처음 넣은 뼈 목록
        public readonly Bounds Bounds;
        private readonly Mesh mesh;

        public DogBodyAdjuster Adjuster => Rig.Adjuster;

        public SkinRig()
        {
            Rig = new Rig(3, legBones: 5);
            var all = Rig.All.Where(t => t != Rig.Go.transform).ToArray();
            var vertices = new List<Vector3>();
            var weights = new List<BoneWeight>();
            for (int b = 0; b < all.Length; b++)
            {
                int parent = Mathf.Max(0, Array.IndexOf(all, all[b].parent));
                // 뼈 둘레의 정점. 절반은 부모 뼈와 섞어 붙인다
                foreach (var d in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                    foreach (float w in new[] { 1f, 0.6f })
                    {
                        vertices.Add(all[b].position + d * 0.03f);
                        weights.Add(new BoneWeight { boneIndex0 = b, weight0 = w, boneIndex1 = parent, weight1 = 1f - w });
                    }
            }
            mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = Array.ConvertAll(all, t => t.worldToLocalMatrix);
            mesh.RecalculateBounds();
            Skin = Rig.Go.AddComponent<SkinnedMeshRenderer>();
            Skin.sharedMesh = mesh;
            Skin.bones = all;
            Adjuster.Bind(Rig.Map);
            Bones = Skin.bones;
            Bounds = Skin.localBounds;
        }

        /// <summary>지금 스킨의 뼈 목록으로 계산한 정점 (화면과 같은 계산)</summary>
        public Vector3[] Vertices() => Vertices(Array.ConvertAll(Skin.bones, b => b.localToWorldMatrix));

        public Vector3[] Vertices(Matrix4x4[] bones)
        {
            var bind = mesh.bindposes;
            var w = mesh.boneWeights;
            return mesh.vertices.Select((v, i) =>
                (bones[w[i].boneIndex0] * bind[w[i].boneIndex0]).MultiplyPoint3x4(v) * w[i].weight0 +
                (bones[w[i].boneIndex1] * bind[w[i].boneIndex1]).MultiplyPoint3x4(v) * w[i].weight1).ToArray();
        }

        public Transform[] Helpers() => Rig.Go.GetComponentsInChildren<Transform>(true).Where(IsHelper).ToArray();

        /// <summary>뼈 목록과 범위가 처음과 완전히 같으면 null</summary>
        public string SkinIsOriginal(string when) =>
            !Skin.bones.SequenceEqual(Bones) ? $"{when}: 뼈 목록이 원래 배열이 아님"
            : !Skin.localBounds.Equals(Bounds) ? $"{when}: 범위가 {Skin.localBounds} (원래 {Bounds})" : null;

        public void Dispose()
        {
            Rig.Dispose();
            Object.DestroyImmediate(mesh);
        }
    }

    private static bool IsHelper(Transform t) => t.name == LegPart.OuterName || t.name == LegPart.InnerName;

    private static DogBodyAdjust Leg(float ratio) => new() { LegRatio = ratio };

    private static DogBodyAdjust AllParts(float ratio)
    {
        var v = Adjust(40, 120, 1.3f);
        v.HeadSize = 1.2f;
        v.LegRatio = ratio;
        return v;
    }

    private static float Diff(Vector3[] a, Vector3[] b) => a.Length != b.Length ? float.PositiveInfinity : a.Zip(b, (p, q) => (p - q).magnitude).Max();

    // ---------- 점검 ----------

    private static string SnapsExactly()
    {
        foreach (var (value, expected) in new[] { (0.98f, 1f), (0.976f, 1f), (1.024f, 1f), (1f, 1f), (0.9999999f, 1f), (0.8f, 0.8f), (0.83f, 0.85f),
                     (0.87f, 0.85f), (1.13f, 1.15f), (1.2f, 1.2f), (0f, 0.8f), (-3f, 0.8f), (9f, 1.2f), (float.NaN, 1f) })
            if (LegPart.Snap(value) != expected) return $"{value} → {LegPart.Snap(value):R} (기대 {expected:R})";
        // 슬라이더가 줄 수 있는 모든 자리: 맞춘 값을 다시 맞춰도 그대로여야 한다
        for (float v = 0.8f; v <= 1.2f; v += 0.001f)
            if (LegPart.Snap(LegPart.Snap(v)) != LegPart.Snap(v)) return $"{v}: 두 번 맞추면 달라짐";
        return null;
    }

    private static string OneIsIdentical()
    {
        using var plain = new SkinRig();
        using var rig = new SkinRig();
        foreach (float ratio in new[] { 1f, 0.98f, 1.02f, float.NaN })
        {
            rig.Adjuster.SetValues(Leg(ratio));
            for (int i = 0; i < 40; i++)
            {
                rig.Rig.Frame(i % 2, i * 0.017f % 0.7f);
                plain.Rig.Frame(i % 2, i * 0.017f % 0.7f);
                if (DogBodyAdjusterCheck.Diff(rig.Rig.Pose(), plain.Rig.Pose()) != 0f || Diff(rig.Vertices(), plain.Vertices()) != 0f)
                    return $"{ratio}: {i}번째 프레임의 자세나 정점이 다름";
            }
            string error = rig.SkinIsOriginal($"{ratio}") ?? (rig.Helpers().Length > 0 ? $"{ratio}: 보조 뼈를 만듦" : rig.Adjuster.IsAdjusted ? $"{ratio}: IsAdjusted가 true" : null);
            if (error != null) return error;
        }
        return null;
    }

    private static string StretchesAlongBone()
    {
        using var rig = new SkinRig();
        using var plain = new SkinRig();
        var map = plain.Rig.Map;
        var legs = new[] { (map.FrontLegL, map.FrontToeL, true), (map.FrontLegR, map.FrontToeR, true), (map.BackLegL, map.RearToeL, false), (map.BackLegR, map.RearToeR, false) };
        float restFront = map.FrontLegL.position.y - map.FrontToeL.position.y, restBack = map.BackLegL.position.y - map.RearToeL.position.y;
        foreach (float ratio in new[] { 0.8f, 0.95f, 1.2f })
        {
            rig.Adjuster.SetValues(Leg(ratio));
            var part = rig.Adjuster.Leg;
            float front = 1f + (ratio - 1f) * part.FrontShare, back = 1f + (ratio - 1f) * part.BackShare;
            string error = First(Near("앞뒤 몫의 평균", (part.FrontShare + part.BackShare) / 2f, 1f, 1e-5f),
                Near($"{ratio} 앞뒤 발끝이 움직인 높이", restFront * (1f - front), restBack * (1f - back), 1e-5f),
                rig.Helpers().Length == 4 * 4 * 2 ? null : $"보조 뼈 {rig.Helpers().Length}개 (기대 32)",
                rig.Skin.localBounds.size.x > rig.Bounds.size.x && rig.Skin.localBounds.size.y > rig.Bounds.size.y ? null : "범위를 넓히지 않음");
            if (error != null) return error;
            foreach (float time in new[] { 0f, 0.2f, 0.35f })
            {
                rig.Rig.Frame(0, time);
                plain.Rig.Frame(0, time);
                // 보조 뼈 없이: 뼈 행렬 x (뼈 방향으로만 늘리기), 뼈 자리는 앞 뼈부터 차례로 밀어서 구한다
                var matrix = plain.Bones.ToDictionary(b => b, b => b.localToWorldMatrix);
                foreach (var (legRoot, toe, isFront) in legs)
                {
                    float s = isFront ? front : back;
                    var chain = new List<Transform>();
                    for (var t = toe; t != legRoot; t = t.parent) chain.Insert(0, t);
                    var shift = Vector3.zero;
                    foreach (var next in chain)
                    {
                        var bone = next.parent;
                        var d = next.localPosition.normalized;
                        var stretch = Matrix4x4.identity;
                        for (int r = 0; r < 3; r++)
                            for (int c = 0; c < 3; c++) stretch[r, c] += (s - 1f) * d[r] * d[c];
                        matrix[bone] = Matrix4x4.Translate(shift) * bone.localToWorldMatrix * stretch;
                        shift += (next.position - bone.position) * (s - 1f);
                    }
                    matrix[toe] = Matrix4x4.Translate(shift) * toe.localToWorldMatrix;
                }
                float d1 = Diff(rig.Vertices(), plain.Vertices(Array.ConvertAll(plain.Bones, b => matrix[b])));
                if (d1 > 1e-5f) return $"{ratio}, {time}초: 정점이 계산과 {d1}m 다름";
                if (Diff(rig.Vertices(), plain.Vertices()) < 0.005f) return $"{ratio}: 정점이 움직이지 않음";
            }
        }
        return null;
    }

    private static string NoAccumulation()
    {
        using var many = new SkinRig();
        using var once = new SkinRig();
        many.Adjuster.SetValues(AllParts(0.8f));
        once.Adjuster.SetValues(AllParts(0.8f));
        for (int i = 0; i < 3000; i++) many.Rig.Frame(i / 20 % 3, i * 0.016f % 0.7f);
        many.Rig.Frame(0, 0.21f);
        once.Rig.Frame(0, 0.21f);
        for (int i = 0; i < 1000; i++) many.Rig.Frame(2, 0f);   // 멈춘 채 1000프레임
        many.Adjuster.Apply();                                  // 되돌리지 않고 한 번 더
        float pose = DogBodyAdjusterCheck.Diff(many.Rig.Pose(), once.Rig.Pose()), skin = Diff(many.Vertices(), once.Vertices());
        return pose != 0f || skin != 0f ? $"반복한 뒤 자세 차이 {pose}, 정점 차이 {skin}" : null;
    }

    private static string RestoreAndReset()
    {
        using var rig = new SkinRig();
        using var plain = new SkinRig();
        plain.Rig.Frame(0, 0.21f);
        foreach (float ratio in new[] { 0.8f, 1.2f })
        {
            rig.Adjuster.SetValues(AllParts(ratio));
            rig.Rig.Frame(0, 0.21f);
            for (int i = 0; i < 2; i++)   // 두 번 불러도 그대로
            {
                rig.Adjuster.Restore();
                if (DogBodyAdjusterCheck.Diff(rig.Rig.Pose(), plain.Rig.Pose()) != 0f) return $"{ratio}: Restore {i + 1}번 뒤 자세가 다름";
            }
            // 되돌린 상태의 보조 뼈는 화면에 영향이 없어야 한다 (회전을 되돌리는 계산 오차만)
            if (Diff(rig.Vertices(), plain.Vertices()) > 1e-6f) return $"{ratio}: Restore 뒤 정점이 다름";
            rig.Adjuster.Apply();
            rig.Adjuster.SetValues(new DogBodyAdjust());   // Reset 버튼
            rig.Rig.Frame(2, 0f);
            string error = rig.SkinIsOriginal($"{ratio} Reset") ??
                (DogBodyAdjusterCheck.Diff(rig.Rig.Pose(), plain.Rig.Pose()) != 0f || Diff(rig.Vertices(), plain.Vertices()) != 0f ? $"{ratio}: Reset 뒤 자세나 정점이 다름"
                : rig.Adjuster.IsAdjusted ? $"{ratio}: Reset 뒤 IsAdjusted가 true" : null);
            if (error != null) return error;
        }
        return null;
    }

    private static string ReusesHelpers()
    {
        using var rig = new SkinRig();
        string roles = rig.Rig.Map.Describe();
        rig.Adjuster.SetValues(Leg(1.2f));
        var first = rig.Helpers();
        // 자세를 움직이기 전에 비교한다 (앞 방향도 함께 적혀 있다)
        if (DogBoneMap.Build(rig.Rig.Go.transform).Describe() != roles) return "보조 뼈가 있을 때 뼈 매핑이 달라짐";
        for (int i = 0; i < 20; i++)
        {
            rig.Adjuster.SetValues(Leg(i % 2 == 0 ? 0.98f : 0.8f));
            rig.Rig.Frame(0, 0.1f);
            if (i % 2 == 0 && rig.SkinIsOriginal("0.98로 되돌림") is { } error) return error;
            if (!rig.Helpers().SequenceEqual(first)) return $"{i}번 오간 뒤 보조 뼈가 {rig.Helpers().Length}개 (처음 {first.Length})";
        }
        foreach (var word in new[] { "leg", "foot", "paw", "tail", "head" })
            if (first.Any(t => t.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)) return $"보조 뼈 이름에 {word}가 들어 있음";
        return null;
    }

    private static string RebindBeforeDestroy()
    {
        using var rig = new SkinRig();
        var waiting = new List<GameObject>();   // Play의 Destroy처럼 프레임이 끝날 때까지 살아 있는 보조 뼈
        var part = new LegPart(waiting.Add);
        part.Bind(rig.Rig.Map);
        part.Set(Leg(1.2f));
        part.Apply();
        var old = rig.Helpers();
        var before = rig.Rig.Map.Describe();

        part.Unbind();
        string error = rig.SkinIsOriginal("연결을 끊은 뒤") ??
            (old.Length == 0 || waiting.Count * 2 != old.Length ? $"지울 보조 뼈 {waiting.Count}쌍 (기대 {old.Length / 2})"
            : old.Any(t => t == null) ? "시험이 잘못됨: 보조 뼈가 이미 지워짐"
            : rig.Helpers().Length > 0 ? "지우기를 기다리는 보조 뼈가 모델에서 찾아짐"
            : old.Any(t => t.gameObject.activeInHierarchy) ? "지우기를 기다리는 보조 뼈가 켜져 있음"
            : DogBoneMap.Build(rig.Rig.Go.transform).Describe() != before ? "연결을 끊은 뒤 뼈 매핑이 달라짐" : null);
        if (error != null) return error;

        // 같은 프레임에 다시 연결
        part.Bind(rig.Rig.Map);
        part.Set(Leg(0.8f));
        part.Apply();
        if (rig.Helpers().Length != old.Length || rig.Helpers().Intersect(old).Any() || rig.Skin.bones.Intersect(old).Any()) return "다시 연결했을 때 옛 보조 뼈가 쓰임";
        var vertices = rig.Vertices();
        foreach (var go in waiting) Object.DestroyImmediate(go);   // 프레임 끝
        if (rig.Skin.bones.Any(b => b == null) || Diff(rig.Vertices(), vertices) != 0f) return "옛 보조 뼈가 지워지자 새 모습이 바뀜";
        waiting.Clear();
        part.Unbind();
        foreach (var go in waiting) Object.DestroyImmediate(go);

        // DogBodyAdjuster로 다시 연결해도 같다
        rig.Adjuster.SetValues(Leg(1.2f));
        rig.Adjuster.Apply();
        rig.Adjuster.Bind(rig.Rig.Map);
        return rig.SkinIsOriginal("Bind를 다시 부른 뒤") ?? (rig.Helpers().Length > 0 ? "Bind를 다시 불렀는데 보조 뼈가 남음" : null);
    }

    // 꼬리 흔들기 폭이 바뀌면 idle 클립을 다시 만든다. 그때 되돌린 상태의 보조 뼈 값도 클립에 들어간다
    private static string ClipWithHelpers()
    {
        using var rig = new SkinRig();
        using var plain = new SkinRig();
        rig.Adjuster.SetValues(Leg(1.2f));
        plain.Adjuster.SetValues(Leg(1.2f));
        rig.Rig.Frame(0, 0.1f);
        rig.Adjuster.Restore();
        var clip = new AnimationClip { legacy = true, hideFlags = HideFlags.HideAndDontSave };
        try
        {
            foreach (var t in rig.Helpers())
            {
                var path = UnityEditor.AnimationUtility.CalculateTransformPath(t, rig.Rig.Go.transform);
                for (int k = 0; k < 4; k++)
                {
                    string axis = "xyzw"[k].ToString();
                    clip.SetCurve(path, typeof(Transform), "localRotation." + axis, AnimationCurve.Constant(0f, 1f, t.localRotation[k]));
                    if (k < 3) clip.SetCurve(path, typeof(Transform), "localScale." + axis, AnimationCurve.Constant(0f, 1f, t.localScale[k]));
                }
            }
            foreach (float ratio in new[] { 1.2f, 0.8f, 1f })
            {
                rig.Adjuster.SetValues(Leg(ratio));
                plain.Adjuster.SetValues(Leg(ratio));
                for (int i = 0; i < 20; i++)
                {
                    rig.Rig.Frame(1, i * 0.05f);
                    plain.Rig.Frame(1, i * 0.05f);
                    rig.Adjuster.Restore();
                    clip.SampleAnimation(rig.Rig.Go, 0.5f);
                    rig.Adjuster.Apply();
                    float d = Diff(rig.Vertices(), plain.Vertices());
                    if (d > 1e-6f) return $"{ratio}, {i}프레임: 정점 차이 {d}";
                }
            }
            return null;
        }
        finally { Object.DestroyImmediate(clip); }
    }

    private static string KeepsLegValue()
    {
        using var rig = new SkinRig();
        var asked = new List<TailAdjust>();
        rig.Adjuster.Limiter = a => { asked.Add(a.Tail); return a.Tail.WithCurl(10f); };
        foreach (float ratio in new[] { 0.8f, 1f, 1.2f })
        {
            rig.Adjuster.SetValues(AllParts(ratio));
            string error = First(Near("꼬리 한계 뒤 다리", rig.Adjuster.Effective.LegRatio, ratio, 0f), Near("꼬리 한계 뒤 말림", rig.Adjuster.Effective.TailCurl, 10f));
            if (error != null) return error;
        }
        if (asked.Any(t => !t.SameAs(asked[0]))) return "다리만 바꿨는데 꼬리 한계에 넘긴 값이 바뀜";

        var v = rig.Adjuster.Values.Clone();   // Rec 버튼 (패널과 인스펙터가 같은 방식)
        v.Tail = TailAdjust.Recommended(0f);
        rig.Adjuster.SetValues(v);
        return First(Near("Rec 뒤 고른 다리", rig.Adjuster.Values.LegRatio, 1.2f, 0f), Near("Rec 뒤 걸린 다리", rig.Adjuster.Effective.LegRatio, 1.2f, 0f),
            Near("Rec 뒤 머리", rig.Adjuster.Effective.HeadSize, 1.2f, 0f), Near("Rec 뒤 고른 들기", rig.Adjuster.Values.TailLift, 40f));
    }

    private static string Storage()
    {
        // 점검용 임시 폴더 (Temp는 저장소에 들어가지 않음)
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DogLegPartCheck"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var outside = Path.Combine(dir, "walking.glb");
        DogBodyAdjustStore.Save(outside, AllParts(0.85f));
        var job = DogCreationJob.Create(dir);
        job.PromptVersion = "check";
        job.Save();
        DogBodyAdjustStore.Save(job.ModelFile, AllParts(1.15f));
        string error = First(Near("GLB 옆 다리", DogBodyAdjustStore.Load(outside).LegRatio, 0.85f, 0f),
            Near("job 다리", DogBodyAdjustStore.Load(job.ModelFile).LegRatio, 1.15f, 0f));
        if (error != null) return error;

        // (파일에 적힌 값, 읽은 값, 실제로 걸리는 값). null은 키가 없는 예전 파일. 단위와 범위 밖 숫자는 그대로 읽고 쓸 때 맞춘다
        using var rig = new SkinRig();
        foreach (var (text, read, used) in new[] { (null, 1f, 1f), ("null", 1f, 1f), ("\"long\"", 1f, 1f), ("true", 1f, 1f), ("[1,2]", 1f, 1f), ("{\"a\":1}", 1f, 1f),
                     ("NaN", 1f, 1f), ("1", 1f, 1f), ("0.98", 0.98f, 1f), ("0.87", 0.87f, 0.85f), ("5", 5f, 1.2f) })
        {
            string label = $"legRatio {text ?? "(없음)"}";
            var json = "{\"tailLift\":20.0,\"tailCurl\":100.0" + (text == null ? "" : ",\"legRatio\":" + text) + ",\"tailLength\":1.1,\"headSize\":0.9}";
            File.WriteAllText(DogBodyAdjustStore.SidecarPath(outside), json);
            var file = JObject.Parse(File.ReadAllText(job.JobFile));
            file["bodyAdjust"] = new JRaw(json);
            File.WriteAllText(job.JobFile, file.ToString());
            foreach (var path in new[] { outside, job.ModelFile })
            {
                var a = DogBodyAdjustStore.Load(path);
                rig.Adjuster.SetValues(a);
                rig.Adjuster.MarkSaved();
                error = First(Near(label, a.LegRatio, read, 0f), Near(label + " 걸린 값", rig.Adjuster.Effective.LegRatio, used, 0f), Near(label + " 고른 값", rig.Adjuster.Values.LegRatio, read, 0f),
                    Near(label + "일 때 말림", a.TailCurl, 100), Near(label + "일 때 머리", a.HeadSize, 0.9f, 0f), rig.Adjuster.HasUnsavedChanges ? label + ": 저장 안 됨으로 나옴" : null,
                    used == 1f ? rig.SkinIsOriginal(label) : null);
                if (error != null) return error;
            }
            if (DogCreationJob.Load(job.Dir).PromptVersion != "check") return $"{label}: job의 다른 값이 바뀜";
        }

        rig.Adjuster.SetValues(Leg(1.1f));
        rig.Adjuster.MarkSaved();
        rig.Adjuster.SetValues(Leg(1.15f));
        return rig.Adjuster.HasUnsavedChanges ? null : "다리만 바꿨는데 저장 안 됨이 뜨지 않음";
    }

    private static string MissingBones()
    {
        using var rig = new SkinRig();
        rig.Rig.Map.RearToeR.name = "unknown";
        rig.Adjuster.Bind(DogBoneMap.Build(rig.Rig.Go.transform));
        rig.Adjuster.SetValues(Leg(1.2f));
        rig.Rig.Frame(0, 0.1f);
        return rig.SkinIsOriginal("발끝 하나가 없음") ?? (rig.Adjuster.Leg.CanScale || rig.Adjuster.IsAdjusted || rig.Helpers().Length > 0 ? "발끝을 찾지 못했는데 조절이 걸림" : null);
    }
}
