// 27일차: 부위 조절기(DogBodyAdjuster)와 꼬리 찾기, 저장 점검. 가짜 뼈대로 돌리므로 Play·모델·네트워크가 필요 없다.
// 실제 실행 순서(되돌리기 → 애니메이션 → 덧씌우기)를 Frame()으로 흉내낸다.
// 에디터: 메뉴 Tools/Dog/부위 조절 점검
// 배치:  Unity -batchmode -projectPath . -executeMethod DogBodyAdjusterCheck.RunBatch -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class DogBodyAdjusterCheck
{
    [MenuItem("Tools/Dog/부위 조절 점검")]
    private static void RunMenu()
    {
        var (ok, report) = Run();
        Debug.Log(report);
        EditorUtility.DisplayDialog("부위 조절 점검", ok ? "모두 통과 (콘솔 참고)" : "실패 항목 있음 (콘솔 참고)", "확인");
    }

    public static void RunBatch()
    {
        var (ok, report) = Run();
        Debug.Log(report);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static (bool ok, string report) Run()
    {
        var checks = new (string name, Func<string> body)[]
        {
            ("조절값 0이면 애니메이션 자세와 완전히 같음", ZeroIsIdentical),
            ("걷기·idle·애니메이션 없는 프레임을 반복해도 값이 쌓이지 않음", NoAccumulation),
            ("초기화하면 원래대로 (애니메이션이 멈춰 있어도)", ResetRestores),
            ("꼬리 뼈 0·1·2·3·8개 제한", Limits),
            ("말림 나누기: 합계 유지, 뼈당 최대, 짧은 마디는 적게", Distribution),
            ("방향: 들기는 위로, 말림은 위·앞으로, 길이는 뼈 간격만", Directions),
            ("흔들기 유지: 애니메이션 회전 위에 일정한 조절만 더해짐", KeepsAnimation),
            ("꼬리 찾기: hips 아래 먼저, 없으면 root 아래", TailSearch),
            ("추천값: 꼬리 방향 0도 이하 40/123, 60도 이상 0/0, 사이는 이어짐", RecommendedByDirection),
            ("저장: job.json bodyAdjust / GLB 옆 파일 / 깨진 파일", Storage),
            ("꼬리를 제한하거나 추천값으로 바꿔도 꼬리 아닌 값이 남음", KeepsOtherValues),
            ("저장 키가 그대로이고 예전 파일과 NaN을 읽음", FileFormat),
            ("머리: 애니메이션이 쓴 크기 x 배율, 범위 0.85~1.2, 다른 뼈는 그대로", HeadScales),
            ("머리: 기준 뼈 5% 규칙, 다리·꼬리·몸통이 달린 뼈로는 올라가지 않음", HeadBone),
            ("머리 + 꼬리: 쌓이지 않고, Restore와 Reset 뒤 둘 다 원래 자세", HeadAndTailRestore),
            ("머리만 바꾸면 꼬리 한계에 넘기는 값과 결과가 그대로", HeadKeepsTailLimit),
            ("머리 저장: 숫자가 아니면 1, 다른 값과 job은 그대로 읽음", HeadStorage),
        }.Concat(DogLegPartCheck.Checks).Concat(DogGroundFitCheck.Checks).Concat(DogShoulderFitCheck.Checks).Concat(DogSizeSessionCheck.Checks).Concat(TailLimiterCheck.Checks).Concat(LegTailCheck.Checks).Concat(TailDragCheck.Checks).Concat(TailResultCheck.Checks).Concat(DogTimingCheck.Checks);
        var sb = new StringBuilder("[DogBodyAdjusterCheck]\n");
        bool all = true;
        foreach (var (name, body) in checks)
        {
            string error;
            try { error = body(); }
            catch (Exception e) { error = "예외: " + e; }
            all &= error == null;
            sb.AppendLine($"{(error == null ? "통과" : "실패")}  {name}{(error == null ? "" : "\n      → " + error)}");
        }
        sb.AppendLine(all ? "=> 모두 통과" : "=> 실패 있음");
        return (all, sb.ToString());
    }

    // ---------- 가짜 강아지 ----------

    internal sealed class Rig : IDisposable
    {
        public readonly GameObject Go;
        public readonly DogBodyAdjuster Adjuster;
        public readonly DogBoneMap Map;
        public readonly Transform[] All;
        private readonly AnimationClip walk, idle;
        public AnimationClip Walk => walk;
        public AnimationClip Idle => idle;

        /// <param name="tailUnderRoot">꼬리를 hips가 아니라 root에 붙임 (12/22 v3i2 시험 포메)</param>
        /// <param name="legBones">다리 하나의 뼈 수. 2보다 크면 사이에 방향이 제각각인 뼈를 넣는다</param>
        public Rig(int tailBones, bool tailUnderRoot = false, bool alsoRootTail = false, int legBones = 2)
        {
            Go = new GameObject("DogBodyAdjusterCheck") { hideFlags = HideFlags.HideAndDontSave };
            var root = Bone("root", Go.transform, new Vector3(0, 0.25f, 0), new Vector3(10, 0, 0));
            // 이름이 tail인 뼈가 root 쪽에 먼저 있어도 hips 아래 것을 골라야 함
            if (alsoRootTail) Bone("tail_decoy", root, new Vector3(0, 0, -0.1f), Vector3.zero);
            var hips = Bone("hips", root, new Vector3(0, 0.05f, -0.1f), new Vector3(-80, 20, 5));
            var chest = Bone("chest", hips, Vector3.zero, new Vector3(30, 0, 0));
            chest.position = new Vector3(0, 0.3f, 0.15f);
            Bone("head", chest, new Vector3(0, 0.1f, 0.05f), Vector3.zero);
            foreach (var s in new[] { "L", "R" })
            {
                float x = s == "L" ? -0.05f : 0.05f;
                var front = Bone("clavicle." + s, chest, new Vector3(x, 0, 0), Vector3.zero);
                Bone("frontToe." + s, Middle(front, "frontMid", s, legBones - 2), new Vector3(0, -0.2f, 0), Vector3.zero);
                var rear = Bone("rearUpr." + s, hips, new Vector3(x, 0, 0), Vector3.zero);
                Bone("rearToe." + s, Middle(rear, "rearMid", s, legBones - 2), new Vector3(0, -0.2f, 0), Vector3.zero);
            }
            // 뒤로 곧게 뻗은 꼬리. 뼈마다 로컬 축이 다르게 돌아가 있어도 결과가 같아야 함
            var parent = tailUnderRoot ? root : hips;
            for (int i = 0; i < tailBones; i++)
            {
                var t = Bone("tail" + (i + 1), parent, Vector3.zero, Vector3.zero);
                t.SetPositionAndRotation(new Vector3(0, 0.32f, -0.12f - 0.06f * i), Quaternion.Euler(37f * i + 15f, 80f - 50f * i, 25f * i));
                parent = t;
            }
            All = Go.GetComponentsInChildren<Transform>();
            walk = Clip(20f, 0.7f);
            idle = Clip(6f, 1.2f);
            Map = DogBoneMap.Build(Go.transform);
            Adjuster = Go.AddComponent<DogBodyAdjuster>();
            Adjuster.Bind(Map);
        }

        private static Transform Bone(string name, Transform parent, Vector3 pos, Vector3 euler)
        {
            var t = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave }.transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.localRotation = Quaternion.Euler(euler);
            return t;
        }

        private static Transform Middle(Transform parent, string name, string side, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var from = parent.position;
                parent = Bone($"{name}{i}.{side}", parent, Vector3.zero, Vector3.zero);
                // 마지막 뼈는 돌리지 않아 발끝이 똑바로 아래에 온다
                parent.SetPositionAndRotation(from + new Vector3(0.005f, -0.06f, i % 2 == 0 ? 0.03f : -0.04f),
                    i == count - 1 ? Quaternion.identity : Quaternion.Euler(35f + 50f * i, 20f, -40f));
            }
            return parent;
        }

        // 실제 걷기·idle처럼 모든 뼈의 위치와 회전을 쓰는 클립
        private AnimationClip Clip(float angle, float duration)
        {
            var clip = new AnimationClip { legacy = true, hideFlags = HideFlags.HideAndDontSave };
            foreach (var t in All)
            {
                if (t == Go.transform) continue;
                var path = AnimationUtility.CalculateTransformPath(t, Go.transform);
                var p = t.localPosition;
                var a = t.localRotation;
                var b = a * Quaternion.Euler(0f, angle, angle * 0.3f);
                Curve("localPosition.x", p.x, p.x); Curve("localPosition.y", p.y, p.y); Curve("localPosition.z", p.z, p.z);
                Curve("localRotation.x", a.x, b.x); Curve("localRotation.y", a.y, b.y);
                Curve("localRotation.z", a.z, b.z); Curve("localRotation.w", a.w, b.w);
                float big = t.name == "head" ? 1.1f : 1f;   // 실제 걷기 클립처럼 머리 크기도 쓴다
                Curve("localScale.x", 1f, big); Curve("localScale.y", 1f, big); Curve("localScale.z", 1f, big);
                void Curve(string prop, float from, float to) => clip.SetCurve(path, typeof(Transform), prop,
                    new AnimationCurve(new Keyframe(0, from), new Keyframe(duration * 0.5f, to), new Keyframe(duration, from)));
            }
            return clip;
        }

        /// <summary>한 프레임: 되돌리기 → 애니메이션(kind 0 걷기, 1 idle, 2 없음) → 덧씌우기</summary>
        public void Frame(int kind, float time)
        {
            Adjuster.Restore();
            if (kind != 2) (kind == 0 ? walk : idle).SampleAnimation(Go, time);
            Adjuster.Apply();
        }

        public (Vector3 p, Quaternion r, Vector3 s)[] Pose() =>
            All.Select(t => (t.localPosition, t.localRotation, t.localScale)).ToArray();

        public void Dispose()
        {
            Object.DestroyImmediate(Go);
            Object.DestroyImmediate(walk);
            Object.DestroyImmediate(idle);
        }
    }

    internal static DogBodyAdjust Adjust(float lift, float curl, float length) =>
        new() { TailLift = lift, TailCurl = curl, TailLength = length };

    // 두 자세의 가장 큰 차이 (성분 값). 0이면 비트까지 같음
    internal static float Diff((Vector3 p, Quaternion r, Vector3 s)[] a, (Vector3 p, Quaternion r, Vector3 s)[] b)
    {
        float max = 0f;
        for (int i = 0; i < a.Length; i++)
            for (int k = 0; k < 4; k++)
            {
                max = Mathf.Max(max, Mathf.Abs(a[i].r[k] - b[i].r[k]));
                if (k == 3) continue;
                max = Mathf.Max(max, Mathf.Abs(a[i].p[k] - b[i].p[k]), Mathf.Abs(a[i].s[k] - b[i].s[k]));
            }
        return max;
    }

    internal static string Near(string what, float actual, float expected, float tolerance = 0.01f) =>
        Mathf.Abs(actual - expected) <= tolerance ? null : $"{what}: {actual} (기대 {expected})";

    internal static string First(params string[] errors) => errors.FirstOrDefault(e => e != null);

    // ---------- 점검 ----------

    private static string ZeroIsIdentical()
    {
        using var plain = new Rig(3);
        using var zero = new Rig(3);
        zero.Adjuster.SetValues(new DogBodyAdjust());
        for (int i = 0; i < 100; i++)
        {
            float time = i * 0.013f % 0.7f;
            plain.Frame(i % 2, time);   // 값을 한 번도 정하지 않은 쪽
            zero.Frame(i % 2, time);
            plain.Adjuster.Restore();
            float d = Diff(plain.Pose(), zero.Pose());
            if (d != 0f) return $"{i}번째 프레임에서 차이 {d}";
        }
        return zero.Adjuster.IsAdjusted ? "조절값 0인데 IsAdjusted가 true" : null;
    }

    private static string NoAccumulation()
    {
        using var many = new Rig(3);
        using var once = new Rig(3);
        var v = Adjust(30, 135, 1.3f);
        many.Adjuster.SetValues(v);
        once.Adjuster.SetValues(v);
        // 걷기 20프레임 → idle 20프레임 → 애니메이션 없음 20프레임을 50번
        for (int i = 0; i < 3000; i++) many.Frame(i / 20 % 3, i * 0.016f % 0.7f);
        foreach (int kind in new[] { 0, 1, 2 })
        {
            if (kind != 2) once.Frame(kind, 0.21f);
            if (kind != 2) many.Frame(kind, 0.21f);
            else for (int i = 0; i < 1000; i++) many.Frame(2, 0f);   // 멈춘 채 1000프레임
            float d = Diff(many.Pose(), once.Pose());
            if (d > 1e-5f) return $"{(kind == 0 ? "걷기" : kind == 1 ? "idle" : "멈춤")} 뒤 차이 {d}";
        }
        // Apply를 되돌리기 없이 두 번 불러도 한 번과 같아야 함
        many.Adjuster.Apply();
        float twice = Diff(many.Pose(), once.Pose());
        return twice > 1e-5f ? $"Apply를 두 번 불렀을 때 차이 {twice}" : null;
    }

    private static string ResetRestores()
    {
        using var rig = new Rig(3);
        using var plain = new Rig(3);
        plain.Frame(0, 0.21f);
        rig.Adjuster.SetValues(Adjust(60, 135, 0.7f));
        rig.Frame(0, 0.21f);
        if (Diff(rig.Pose(), plain.Pose()) < 0.01f) return "조절을 걸었는데 자세가 바뀌지 않음";
        rig.Adjuster.SetValues(new DogBodyAdjust());
        rig.Frame(2, 0f);   // 애니메이션이 뼈를 다시 쓰지 않는 프레임
        float d = Diff(rig.Pose(), plain.Pose());
        return d != 0f ? $"초기화 뒤 차이 {d}" : null;
    }

    private static string Limits()
    {
        // (뼈 수, 들기 최대, 말림 최대, 뼈당, 길이 최소, 길이 최대)
        var expected = new (int n, float lift, float curl, float each, float min, float max)[]
        {
            (0, 0, 0, 0, 1, 1), (1, 60, 0, 0, 1, 1), (2, 60, 60, 30, 0.7f, 1.3f),
            (3, 60, 135, 45, 0.7f, 1.3f), (8, 60, 135, 45, 0.7f, 1.3f),
        };
        foreach (var e in expected)
        {
            using var rig = new Rig(e.n);
            var limits = rig.Adjuster.Tail.Limits;
            string error = First(
                Near("뼈 수", limits.BoneCount, e.n),
                Near("들기 최대", limits.Lift(new TailAdjust(999, 0, 1)), e.lift),
                Near("들기 최소", limits.Lift(new TailAdjust(-999, 0, 1)), e.n > 0 ? -20 : 0),
                Near("말림 최대", limits.Curl(new TailAdjust(0, 999, 1)), e.curl),
                Near("말림 최소", limits.Curl(new TailAdjust(0, -999, 1)), 0),
                Near("길이 최소", limits.Length(new TailAdjust(0, 0, 0)), e.min),
                Near("길이 최대", limits.Length(new TailAdjust(0, 0, 99)), e.max),
                Near("NaN 말림", limits.Curl(new TailAdjust(0, float.NaN, 1)), 0));
            if (error != null) return $"뼈 {e.n}개 {error}";

            // 뼈에 실제로 걸린 각도도 제한 안이어야 함
            rig.Adjuster.SetValues(Adjust(0, 999, 1));
            var angles = rig.Adjuster.Tail.BoneAngles();
            error = First(Near("걸린 말림 합계", angles.Sum(), e.curl),
                angles.Any(a => a > e.each + 0.01f) ? $"뼈당 {angles.Max()}도 > {e.each}도" : null);
            if (error != null) return $"뼈 {e.n}개 {error}";

            // 뼈가 모자라 모두 꺼진 경우 자세가 그대로인지
            using var plain = new Rig(e.n);
            rig.Adjuster.SetValues(Adjust(e.n == 0 ? 999 : 0, e.n <= 1 ? 999 : 0, e.n <= 1 ? 99 : 1));
            rig.Frame(0, 0.2f);
            plain.Frame(0, 0.2f);
            if (Diff(rig.Pose(), plain.Pose()) != 0f) return $"뼈 {e.n}개: 꺼져 있어야 할 조절이 걸림";
        }
        return null;
    }

    private static string Distribution()
    {
        var result = new float[6];
        // ee42와 비슷한 비중 (끝 마디가 아주 짧음)
        TailPart.Distribute(135, new[] { 0.066f, 0.058f, 0.048f, 0.050f, 0.032f, 0.009f }, 45, result);
        if (Mathf.Abs(result.Sum() - 135) > 0.01f) return $"합계 {result.Sum()}";
        if (result[5] > 10f) return $"짧은 끝 마디에 {result[5]:0.0}도";
        // 한 뼈에 몰린 비중: 45도에서 막히고 나머지는 다른 뼈로
        var three = new float[3];
        TailPart.Distribute(100, new[] { 1f, 0.1f, 0.1f }, 45, three);
        return First(Near("첫 뼈", three[0], 45), Near("둘째 뼈", three[1], 27.5f), Near("합계", three.Sum(), 100));
    }

    private static string Directions()
    {
        using var rig = new Rig(3);
        rig.Frame(0, 0f);
        var tail = rig.Map.Tail;
        Vector3 Tip() => tail[2].position - tail[0].position;
        var rest = Tip();
        float side = Mathf.Abs(rest.x);

        rig.Adjuster.SetValues(Adjust(30, 0, 1));
        rig.Frame(0, 0f);
        var lifted = Tip();
        float liftAngle = Vector3.Angle(rest, lifted);

        rig.Adjuster.SetValues(Adjust(0, 135, 1));
        rig.Frame(0, 0f);
        var curled = Tip();

        rig.Adjuster.SetValues(Adjust(0, 0, 1.3f));
        rig.Frame(0, 0f);
        var longer = Tip();
        return First(
            lifted.y <= rest.y + 0.01f ? $"들기: 위로 가지 않음 ({rest.y} → {lifted.y})" : null,
            Near("들기 각도", liftAngle, 30, 0.1f),
            Near("들기 옆 치우침", Mathf.Abs(lifted.x), side, 0.001f),
            curled.y <= rest.y + 0.01f || curled.z <= rest.z + 0.01f ? $"말림: 위·앞으로 가지 않음 ({rest} → {curled})" : null,
            Near("말림 옆 치우침", Mathf.Abs(curled.x), side, 0.001f),
            Near("길이 배율", longer.magnitude / rest.magnitude, 1.3f, 0.001f),
            Near("길이 방향", Vector3.Angle(longer, rest), 0, 0.1f));
    }

    private static string KeepsAnimation()
    {
        using var rig = new Rig(3);
        using var plain = new Rig(3);
        rig.Adjuster.SetValues(Adjust(30, 90, 1.2f));
        var angles = rig.Adjuster.Tail.BoneAngles();
        for (int f = 0; f < 20; f++)
        {
            rig.Frame(0, f * 0.035f);
            plain.Frame(0, f * 0.035f);
            for (int i = 0; i < 3; i++)
            {
                float angle = Quaternion.Angle(plain.Map.Tail[i].localRotation, rig.Map.Tail[i].localRotation);
                string error = Near($"{f}프레임 {i}번 뼈 조절 각도", angle, angles[i], 0.1f);
                if (error != null) return error;
            }
        }
        // 꼬리가 아닌 뼈는 건드리지 않음
        for (int i = 0; i < rig.All.Length; i++)
            if (!rig.Map.IsTail(rig.All[i]) && rig.All[i].localRotation != plain.All[i].localRotation)
                return $"꼬리가 아닌 {rig.All[i].name}이 바뀜";
        return null;
    }

    private static string TailSearch()
    {
        using var underHips = new Rig(3, alsoRootTail: true);
        using var underRoot = new Rig(3, tailUnderRoot: true);
        string Names(Rig r) => string.Join(">", r.Map.Tail.Select(t => t.name));
        return First(
            Names(underHips) != "tail1>tail2>tail3" ? $"hips 아래: {Names(underHips)}" : null,
            Names(underRoot) != "tail1>tail2>tail3" ? $"root 아래: {Names(underRoot)}" : null,
            underRoot.Map.Tail[0].parent.name != "root" ? "시험 뼈대가 잘못됨" : null);
    }

    private static string RecommendedByDirection()
    {
        string At(float angle, float lift, float curl)
        {
            var r = TailAdjust.Recommended(angle);
            return First(Near($"{angle}도 들기", r.Lift, lift), Near($"{angle}도 말림", r.Curl, curl), Near($"{angle}도 길이", r.Length, 1));
        }
        string error = First(At(-24, 40, 123), At(0, 40, 123), At(15, 30, 92), At(30, 20, 62), At(60, 0, 0), At(120, 0, 0));
        // 방향이 조금 달라졌을 때 값이 뛰지 않고, 위로 갈수록 커지지 않음
        for (float a = -30f; error == null && a < 90f; a += 1f)
        {
            var p = TailAdjust.Recommended(a);
            var q = TailAdjust.Recommended(a + 1f);
            if (q.Lift > p.Lift || q.Curl > p.Curl || p.Curl - q.Curl > 3.1f) error = $"{a}도 근처에서 뜀: {p.Curl} → {q.Curl}";
        }
        return error;
    }

    private static string Storage()
    {
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DogBodyAdjusterCheck"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        string Same(string where, DogBodyAdjust a, float lift, float curl, float length) =>
            First(Near(where + " 들기", a.TailLift, lift), Near(where + " 말림", a.TailCurl, curl), Near(where + " 길이", a.TailLength, length));

        // job 폴더 밖: GLB 옆 파일
        var outside = Path.Combine(dir, "walking.glb");
        string error = Same("파일 없음", DogBodyAdjustStore.Load(outside), 0, 0, 1);
        if (error != null) return error;
        var saved = DogBodyAdjustStore.Save(outside, Adjust(20, 100, 1.1f));
        error = First(Path.GetFileName(saved) != "walking.adjust.json" ? $"파일 이름 {saved}" : null,
            Same("GLB 옆", DogBodyAdjustStore.Load(outside), 20, 100, 1.1f));
        if (error != null) return error;

        // job 폴더: job.json bodyAdjust, 다른 값은 그대로
        var job = DogCreationJob.Create(dir);
        job.PromptVersion = "check";
        job.ShoulderHeightCm = 23.5f;
        job.State = JobState.Done;
        job.Save();
        if (File.ReadAllText(job.JobFile).Contains("bodyAdjust")) return "조절하지 않은 job에도 bodyAdjust가 저장됨";
        saved = DogBodyAdjustStore.Save(job.ModelFile, Adjust(-10, 45, 0.8f));
        var loaded = DogCreationJob.Load(job.Dir);
        error = First(saved != job.JobFile ? $"job인데 {saved}에 저장됨" : null,
            Same("job", DogBodyAdjustStore.Load(job.ModelFile), -10, 45, 0.8f),
            loaded.PromptVersion != "check" || loaded.ShoulderHeightCm != 23.5f || loaded.State != JobState.Done ? "job의 다른 값이 바뀜" : null);
        if (error != null) return error;

        // 깨진 파일: 경고만 남기고 기본값
        File.WriteAllText(DogBodyAdjustStore.SidecarPath(outside), "{ broken");
        return Same("깨진 파일", DogBodyAdjustStore.Load(outside), 0, 0, 1);
    }

    private static string KeepsOtherValues()
    {
        using var rig = new Rig(3);
        rig.Adjuster.Limiter = a => a.Tail.WithCurl(10f);
        rig.Adjuster.PreviewLimiter = a => a.Tail.WithCurl(20f);
        var v = Adjust(20, 999, 1.2f);
        v.HeadSize = 1.1f;
        rig.Adjuster.SetValues(v);
        string error = First(
            Near("제한 뒤 머리", rig.Adjuster.Effective.HeadSize, 1.1f, 0f), Near("뼈 수 제한만 건 머리", rig.Adjuster.ClampedValues.HeadSize, 1.1f, 0f),
            Near("제한한 말림", rig.Adjuster.Effective.TailCurl, 10), Near("고른 말림", rig.Adjuster.Values.TailCurl, 999),
            rig.Adjuster.IsLimited ? null : "줄었는데 IsLimited가 false");
        rig.Adjuster.PreviewValues(v);
        v.Tail = TailAdjust.Recommended(0f);
        return error ?? First(
            Near("끄는 동안 머리", rig.Adjuster.Effective.HeadSize, 1.1f, 0f), Near("끄는 동안 말림", rig.Adjuster.Effective.TailCurl, 20),
            Near("추천값 뒤 머리", v.HeadSize, 1.1f, 0f), Near("추천 말림", v.TailCurl, 123), Near("추천 길이", v.TailLength, 1));
    }

    private static string FileFormat()
    {
        string keys = string.Join(",", JObject.FromObject(Adjust(1, 2, 1.1f)).Properties().Select(p => p.Name));
        if (keys != "version,tailLift,tailCurl,tailLength,headSize,legRatio") return $"저장 키가 바뀜: {keys}";
        var old = JsonConvert.DeserializeObject<DogBodyAdjust>("{\"version\":1,\"tailLift\":40.0,\"tailCurl\":123.0,\"tailLength\":1.1}");
        string error = First(Near("예전 들기", old.TailLift, 40), Near("예전 말림", old.TailCurl, 123), Near("예전 길이", old.TailLength, 1.1f), Near("예전 머리", old.HeadSize, 1, 0f));
        if (error != null) return error;

        // NaN이 있어도 "저장 안 됨"이 뜨지 않고, 조절 없음으로 보인다
        using var rig = new Rig(3);
        rig.Adjuster.SetValues(JsonConvert.DeserializeObject<DogBodyAdjust>("{\"tailLift\":NaN,\"tailCurl\":NaN,\"tailLength\":NaN}"));
        rig.Adjuster.MarkSaved();
        return !float.IsNaN(rig.Adjuster.Values.TailCurl) ? "NaN을 그대로 읽지 않음"
            : rig.Adjuster.HasUnsavedChanges ? "NaN인데 저장 안 됨으로 나옴"
            : rig.Adjuster.IsLimited || rig.Adjuster.IsAdjusted ? "NaN인데 조절이 걸림" : null;
    }

    // ---------- 머리 ----------

    private static DogBodyAdjust WithHead(DogBodyAdjust v, float size)
    {
        v.HeadSize = size;
        return v;
    }

    private static string HeadScales()
    {
        using var rig = new Rig(3);
        using var plain = new Rig(3);
        // (고른 값, 실제로 걸리는 값)
        foreach (var (chosen, expected) in new[] { (0.85f, 0.85f), (1.2f, 1.2f), (0.1f, 0.85f), (9f, 1.2f), (float.NaN, 1f), (1f, 1f) })
        {
            rig.Adjuster.SetValues(WithHead(new DogBodyAdjust(), chosen));
            for (int f = 0; f < 10; f++)
            {
                rig.Frame(0, f * 0.07f);
                plain.Frame(0, f * 0.07f);
                for (int i = 0; i < rig.All.Length; i++)
                {
                    float want = rig.All[i] == rig.Map.Head ? expected : 1f;
                    string error = Near($"머리 {chosen}, {f}프레임 {rig.All[i].name} 크기", rig.All[i].localScale.x, plain.All[i].localScale.x * want, 1e-5f);
                    if (error != null) return error;
                }
            }
            if (rig.Adjuster.IsAdjusted != (expected != 1f)) return $"머리 {chosen}: IsAdjusted가 {rig.Adjuster.IsAdjusted}";
            if (!rig.Adjuster.Values.HeadSize.Equals(chosen)) return $"고른 값 {chosen}이 {rig.Adjuster.Values.HeadSize}로 바뀜";
        }
        return Diff(rig.Pose(), plain.Pose()) != 0f ? "머리 1.0인데 자세가 다름" : null;
    }

    private static string HeadBone()
    {
        // 정점 100개 중 head에 붙은 개수 → 고르는 뼈
        string Pick(int onHead, Action<Rig, Transform> change = null)
        {
            using var rig = new Rig(3);
            var neck = new GameObject("neck1") { hideFlags = HideFlags.HideAndDontSave }.transform;
            neck.SetParent(rig.Map.Chest, false);
            rig.Map.Head.SetParent(neck, true);
            change?.Invoke(rig, neck);
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = new Vector3[100] };
            try
            {
                // head 정점은 절반만 붙여 "절반 이상" 경계도 본다
                mesh.boneWeights = Enumerable.Range(0, 100).Select(i => i < onHead
                    ? new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f }
                    : new BoneWeight { boneIndex0 = 0, weight0 = 1f }).ToArray();
                mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                var smr = rig.Go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { rig.Map.Chest, rig.Map.Head };
                rig.Adjuster.Bind(rig.Map);
                return rig.Adjuster.Head.Bone.name;
            }
            finally { Object.DestroyImmediate(mesh); }
        }
        string Want(string what, string actual, string expected) => actual == expected ? null : $"{what}: {actual} (기대 {expected})";
        string error = First(
            Want("4%", Pick(4), "neck1"), Want("5%", Pick(5), "head"), Want("30%", Pick(30), "head"),
            Want("목 아래에 앞다리", Pick(1, (r, neck) => r.Map.FrontLegL.SetParent(neck, true)), "head"),
            Want("목 아래에 앞발끝", Pick(1, (r, neck) => r.Map.FrontToeR.SetParent(neck, true)), "head"),
            Want("목 아래에 꼬리", Pick(1, (r, neck) => r.Map.Tail[0].SetParent(neck, true)), "head"),
            Want("부모가 가슴", Pick(1, (r, neck) => r.Map.Head.SetParent(r.Map.Chest, true)), "head"));
        if (error != null) return error;
        // 스킨이 없어 잴 수 없으면 head
        using var bare = new Rig(3);
        return Want("스킨 없음", bare.Adjuster.Head.Bone.name, "head");
    }

    private static string HeadAndTailRestore()
    {
        using var rig = new Rig(3);
        using var once = new Rig(3);
        using var plain = new Rig(3);
        var v = WithHead(Adjust(40, 120, 1.3f), 1.2f);
        rig.Adjuster.SetValues(v);
        once.Adjuster.SetValues(v);
        for (int i = 0; i < 3000; i++) rig.Frame(i / 20 % 3, i * 0.016f % 0.7f);
        rig.Frame(0, 0.21f);
        once.Frame(0, 0.21f);
        plain.Frame(0, 0.21f);
        for (int i = 0; i < 1000; i++) rig.Frame(2, 0f);   // 멈춘 채 1000프레임
        rig.Adjuster.Apply();                              // 되돌리지 않고 한 번 더
        float d = Diff(rig.Pose(), once.Pose());
        if (d != 0f) return $"반복한 뒤 차이 {d}";
        int head = Array.IndexOf(rig.All, rig.Map.Head), tail = Array.IndexOf(rig.All, rig.Map.Tail[1]);
        if (rig.All[head].localScale == plain.All[head].localScale || rig.All[tail].localRotation == plain.All[tail].localRotation)
            return "머리와 꼬리 중 걸리지 않은 부위가 있음";

        rig.Adjuster.Restore();
        d = Diff(rig.Pose(), plain.Pose());
        if (d != 0f) return $"Restore 뒤 차이 {d}";
        rig.Adjuster.Restore();   // 두 번 불러도 그대로
        d = Diff(rig.Pose(), plain.Pose());
        if (d != 0f) return $"Restore를 두 번 부른 뒤 차이 {d}";

        rig.Adjuster.Apply();
        rig.Adjuster.SetValues(new DogBodyAdjust());   // Reset 버튼
        rig.Frame(2, 0f);
        d = Diff(rig.Pose(), plain.Pose());
        return d != 0f ? $"Reset 뒤 차이 {d}" : rig.Adjuster.IsAdjusted ? "Reset 뒤 IsAdjusted가 true" : null;
    }

    // 실제 앱은 넘겨받은 꼬리 값이 지난번과 같으면 다시 계산하지 않는다 (GlbRuntimeLoader.ReuseLimit)
    private static string HeadKeepsTailLimit()
    {
        using var rig = new Rig(3);
        var asked = new List<TailAdjust>();
        rig.Adjuster.Limiter = a => { asked.Add(a.Tail); return a.Tail.WithCurl(50f); };
        var v = Adjust(20, 100, 1.1f);
        rig.Adjuster.SetValues(v);
        var before = rig.Adjuster.Effective.Tail;
        foreach (float size in new[] { 0.85f, 1.03f, 1.2f, 1f })
        {
            rig.Adjuster.SetValues(WithHead(v, size));
            if (!rig.Adjuster.Effective.Tail.SameAs(before)) return $"머리 {size}: 꼬리 결과가 바뀜";
        }
        return asked.All(t => t.SameAs(asked[0])) ? null : "꼬리 한계에 넘긴 값이 바뀜";
    }

    private static string HeadStorage()
    {
        // 점검용 임시 폴더 (Temp는 저장소에 들어가지 않음)
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DogBodyAdjusterCheckHead"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var outside = Path.Combine(dir, "walking.glb");
        DogBodyAdjustStore.Save(outside, WithHead(Adjust(20, 100, 1.1f), 0.9f));
        var job = DogCreationJob.Create(dir);
        job.PromptVersion = "check";
        job.Save();
        DogBodyAdjustStore.Save(job.ModelFile, WithHead(Adjust(20, 100, 1.1f), 1.15f));
        string error = First(Near("GLB 옆 머리", DogBodyAdjustStore.Load(outside).HeadSize, 0.9f, 0f),
            Near("job 머리", DogBodyAdjustStore.Load(job.ModelFile).HeadSize, 1.15f, 0f));
        if (error != null) return error;

        // (파일에 적힌 값, 읽은 값). null은 키가 없음. 범위 밖 숫자는 고른 값 그대로 읽고 쓸 때 자른다
        foreach (var (text, expected) in new[] { (null, 1f), ("null", 1f), ("\"big\"", 1f), ("true", 1f), ("[1,2]", 1f), ("{\"a\":1}", 1f),
                     ("NaN", 1f), ("\"NaN\"", 1f), ("1", 1f), ("0.9", 0.9f), ("5", 5f) })
        {
            var json = "{\"tailLift\":20.0,\"tailCurl\":100.0" + (text == null ? "" : ",\"headSize\":" + text) + ",\"tailLength\":1.1}";
            File.WriteAllText(DogBodyAdjustStore.SidecarPath(outside), json);
            var file = JObject.Parse(File.ReadAllText(job.JobFile));
            file["bodyAdjust"] = new JRaw(json);
            File.WriteAllText(job.JobFile, file.ToString());
            foreach (var path in new[] { outside, job.ModelFile })
            {
                var a = DogBodyAdjustStore.Load(path);
                error = First(Near($"headSize {text ?? "(없음)"}", a.HeadSize, expected, 0f), Near($"headSize {text ?? "(없음)"}일 때 말림", a.TailCurl, 100),
                    Near($"headSize {text ?? "(없음)"}일 때 길이", a.TailLength, 1.1f));
                if (error != null) return error;
            }
            if (DogCreationJob.Load(job.Dir).PromptVersion != "check") return $"headSize {text}: job의 다른 값이 바뀜";
        }

        using var rig = new Rig(3);
        rig.Adjuster.SetValues(WithHead(new DogBodyAdjust(), 1.1f));
        if (!rig.Adjuster.HasUnsavedChanges) return "머리만 바꿨는데 저장 안 됨이 뜨지 않음";
        rig.Adjuster.MarkSaved();
        return rig.Adjuster.HasUnsavedChanges ? "저장했는데 저장 안 됨으로 나옴" : null;
    }
}