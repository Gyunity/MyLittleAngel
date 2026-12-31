// 발 바닥 맞춤(DogGroundFit) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using static DogBodyAdjusterCheck;
using Object = UnityEngine.Object;

public static class DogGroundFitCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("발 바닥: 다리 1.0이면 재지 않고, 모델 높이와 자세가 전과 완전히 같음", OneIsUntouched),
        ("발 바닥: 0.8과 1.2의 걷기·멈춤에서 가장 낮은 높이가 바꾸기 전과 같음", KeepsLowest),
        ("발 바닥: 3000프레임과 멈춘 1000프레임에도 모델 높이가 쌓이지 않음", NoAccumulation),
        ("발 바닥: Restore, Reset, 연결 끊기 뒤 모델 높이가 원래대로", RestoresHeight),
        ("발 바닥: 접촉점을 다른 부위로 바꾸면 그 부위의 높이를 지킴", SwitchesContacts),
        ("발 바닥: 매 프레임 메모리를 새로 만들지 않음", NoAllocation),
    };

    // 놓은 강아지처럼 높이·방향·크기가 있는 부모 아래에 둔 가짜 강아지
    internal sealed class GroundRig : IDisposable
    {
        public readonly DogLegPartCheck.SkinRig Skin = new();
        public readonly Vector3 Home;
        private readonly GameObject place = new("DogGroundFitCheck") { hideFlags = HideFlags.HideAndDontSave };

        public Transform Model => Skin.Rig.Go.transform;
        public DogBodyAdjuster Adjuster => Skin.Adjuster;

        public GroundRig()
        {
            place.transform.SetPositionAndRotation(new Vector3(1f, 0.7f, -2f), Quaternion.Euler(0f, 40f, 0f));
            place.transform.localScale = Vector3.one * 0.6f;
            Model.SetParent(place.transform, false);
            Home = Model.localPosition;
            Connect();
        }

        public void Connect()
        {
            if (!Model.TryGetComponent<Animation>(out var animation))
            {
                animation = Model.gameObject.AddComponent<Animation>();
                animation.AddClip(Skin.Rig.Walk, "walk");
                animation.AddClip(Skin.Rig.Idle, "idle");
            }
            Adjuster.Ground.Bind(Model, animation, Legs(), "walk", "idle");
        }

        public Transform[] Legs() => Skin.Rig.Map.FrontLegs.Concat(Skin.Rig.Map.BackLegs).ToArray();

        /// <summary>부위에 붙은 정점 전부의 가장 낮은 높이 (DogGroundFit과 따로 계산)</summary>
        public float Lowest(Transform[] parts)
        {
            var weights = Skin.Skin.sharedMesh.boneWeights;
            var inside = Array.ConvertAll(Skin.Bones, b => parts.Any(p => b.IsChildOf(p)));
            return Skin.Vertices().Where((_, i) => inside[weights[i].boneIndex0]).Min(v => v.y);
        }

        public void Dispose()
        {
            Skin.Dispose();
            Object.DestroyImmediate(place);
        }
    }

    private static DogBodyAdjust Leg(float ratio) => new() { LegRatio = ratio };

    private static string OneIsUntouched()
    {
        using var rig = new GroundRig();
        using var plain = new GroundRig();
        plain.Adjuster.Ground.Unbind();
        foreach (float ratio in new[] { 1f, 0.98f })
        {
            var v = Leg(ratio);
            v.HeadSize = 1.2f;   // 다른 부위만 바꿔도 재지 않는다
            rig.Adjuster.SetValues(v);
            plain.Adjuster.SetValues(v);
            for (int i = 0; i < 40; i++)
            {
                rig.Skin.Rig.Frame(i % 2, i * 0.017f % 0.7f);
                plain.Skin.Rig.Frame(i % 2, i * 0.017f % 0.7f);
                if (Diff(rig.Skin.Rig.Pose(), plain.Skin.Rig.Pose()) != 0f || !rig.Model.localPosition.Equals(rig.Home)) return $"{ratio}: {i}번째 프레임의 자세나 모델 높이가 다름";
            }
        }
        return rig.Adjuster.Ground.PointCount == 0 ? null : "다리 1.0인데 접촉점을 골랐음";
    }

    private static string KeepsLowest()
    {
        using var rig = new GroundRig();
        using var plain = new GroundRig();
        float low = float.MaxValue, high = float.MinValue, moved = 0f;
        foreach (float ratio in new[] { 0.8f, 0.95f, 1.2f })
        {
            rig.Adjuster.SetValues(Leg(ratio));
            for (int i = 0; i < 46; i++)
            {
                rig.Skin.Rig.Frame(i % 2, i * 0.031f % 0.7f);
                plain.Skin.Rig.Frame(i % 2, i * 0.031f % 0.7f);
                float want = plain.Lowest(plain.Legs());
                string error = Near($"{ratio}, {i}프레임 가장 낮은 높이", rig.Lowest(rig.Legs()), want, 0.0005f);
                if (error != null) return error;
                (low, high) = (Mathf.Min(low, want), Mathf.Max(high, want));
                moved = Mathf.Max(moved, Mathf.Abs(rig.Model.localPosition.y - rig.Home.y));
            }
        }
        // 바닥에 붙이는 방식이면 자세가 달라도 높이가 하나로 같아진다. 그 차이를 볼 수 있는 시험인지 확인한다
        return high - low < 0.002f ? "시험이 잘못됨: 자세마다 가장 낮은 높이가 같음" : moved < 0.005f ? "모델 높이를 옮기지 않음" : null;
    }

    private static string NoAccumulation()
    {
        using var many = new GroundRig();
        using var once = new GroundRig();
        var v = Adjust(40, 120, 1.3f);
        (v.HeadSize, v.LegRatio) = (1.2f, 0.8f);
        many.Adjuster.SetValues(v);
        once.Adjuster.SetValues(v);
        for (int i = 0; i < 3000; i++) many.Skin.Rig.Frame(i / 20 % 3, i * 0.016f % 0.7f);
        many.Skin.Rig.Frame(0, 0.21f);
        once.Skin.Rig.Frame(0, 0.21f);
        for (int i = 0; i < 1000; i++) many.Skin.Rig.Frame(2, 0f);   // 멈춘 채 1000프레임
        many.Adjuster.Apply();                                       // 되돌리지 않고 한 번 더
        // 접촉점을 고른 자세가 서로 달라 고른 점이 다를 수 있으므로 높이는 아주 작은 차이까지 허용한다
        float d = Diff(many.Skin.Rig.Pose(), once.Skin.Rig.Pose());
        if (d > 0.0005f) return $"반복한 뒤 차이 {d}";
        var height = many.Model.localPosition;
        many.Skin.Rig.Frame(2, 0f);
        if (!many.Model.localPosition.Equals(height)) return "멈춘 프레임에서 높이가 바뀜";
        many.Adjuster.Restore();
        return many.Model.localPosition.Equals(many.Home) ? null : "반복한 뒤 원래 높이로 돌아오지 않음";
    }

    private static string RestoresHeight()
    {
        using var rig = new GroundRig();
        foreach (var (what, undo) in new (string, Action)[]
                 {
                     ("Restore", () => { rig.Adjuster.Restore(); rig.Adjuster.Restore(); }),
                     ("Reset", () => { rig.Adjuster.SetValues(new DogBodyAdjust()); rig.Skin.Rig.Frame(2, 0f); }),
                     ("0.98", () => { rig.Adjuster.SetValues(Leg(0.98f)); rig.Skin.Rig.Frame(2, 0f); }),
                     ("연결 끊기", () => rig.Adjuster.Unbind()),
                     ("다시 연결", () => rig.Adjuster.Bind(rig.Skin.Rig.Map)),
                 })
        {
            if (!rig.Adjuster.Ground.CanFit) { rig.Adjuster.Bind(rig.Skin.Rig.Map); rig.Connect(); }
            rig.Adjuster.SetValues(Leg(1.2f));
            rig.Skin.Rig.Frame(0, 0.21f);
            if (rig.Model.localPosition.y - rig.Home.y < 0.005f) return $"{what}: 다리 1.2인데 모델이 올라가지 않음";
            undo();
            if (!rig.Model.localPosition.Equals(rig.Home)) return $"{what} 뒤 모델 높이가 남음 ({rig.Model.localPosition.y - rig.Home.y})";
        }
        return rig.Adjuster.Ground.CanFit ? "연결을 끊었는데 이전 모델을 붙잡고 있음" : null;
    }

    // 엎드리기처럼 닿는 곳이 다른 자세 대신, 꼬리가 닿는다고 보고 바꿔 본다
    private static string SwitchesContacts()
    {
        using var rig = new GroundRig();
        using var plain = new GroundRig();
        rig.Adjuster.SetValues(Leg(1.2f));
        rig.Skin.Rig.Frame(0, 0.1f);
        float legs = rig.Model.localPosition.y;
        rig.Adjuster.Restore();
        rig.Adjuster.Ground.SetContacts(new[] { rig.Skin.Rig.Map.Tail[0] }, "walk");
        rig.Skin.Rig.Frame(0, 0.1f);
        plain.Skin.Rig.Frame(0, 0.1f);
        string error = Near("꼬리의 가장 낮은 높이", rig.Lowest(new[] { rig.Skin.Rig.Map.Tail[0] }), plain.Lowest(new[] { plain.Skin.Rig.Map.Tail[0] }), 1e-5f) ??
            (Mathf.Abs(rig.Model.localPosition.y - legs) < 0.005f ? "접촉점을 바꿔도 높이가 그대로임" : null);
        if (error != null) return error;
        rig.Adjuster.Restore();
        rig.Adjuster.Ground.SetContacts(rig.Legs(), "walk", "idle");
        rig.Skin.Rig.Frame(0, 0.1f);
        return Near("다시 다리로 바꾼 높이", rig.Model.localPosition.y, legs, 0.0005f);
    }

    private static string NoAllocation()
    {
        using var rig = new GroundRig();
        rig.Adjuster.SetValues(Leg(1.2f));
        rig.Skin.Rig.Frame(0, 0.1f);
        var recorder = Recorder.Get("GC.Alloc");
        recorder.FilterToCurrentThread();
        int Count(Action action)
        {
            recorder.enabled = false;
            recorder.enabled = true;
            for (int i = 0; i < 100; i++) action();
            recorder.enabled = false;
            return recorder.sampleBlockCount;
        }
        object keep = null;
        int control = Count(() => keep = new int[4]), frames = Count(() => { rig.Adjuster.Restore(); rig.Adjuster.Apply(); });
        return control < 100 || keep == null ? $"시험이 잘못됨: 새 메모리 100번 중 {control}번만 세어짐" : frames > 0 ? $"100프레임에 {frames}번 새로 만듦" : null;
    }
}
