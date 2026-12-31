// 어깨 높이 맞춤(DogShoulderFit) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using static DogBodyAdjusterCheck;

public static class DogShoulderFitCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("어깨: 머리와 다리가 1.0이면 배율이 정확히 1 (0.98 다리, 재기 전, 연결을 끊은 뒤도)", OneIsExact),
        ("어깨: 재는 동안 자세와 뼈 목록이 그대로이고 보조 뼈를 만들지 않음", MeasureLeavesNoTrace),
        ("어깨: 계산용 다리 행렬의 정점이 화면용 보조 뼈의 정점과 같음", MatrixMatchesHelpers),
        ("어깨: 다리 0.8~1.2 x 머리 0.85~1.2에서 고정한 자리의 높이가 입력값과 같음", KeepsHeight),
        ("어깨: 3000번 바꾸고 프레임을 돌려도 배율이 쌓이지 않고, 끄는 동안의 값과 놓은 값이 같음", NoAccumulation),
        ("어깨: Reset하면 정확히 1, 저장값은 고른 값 그대로", ResetAndStorage),
    };

    private static readonly float[] Legs = { 0.8f, 0.85f, 0.9f, 0.95f, 1f, 1.05f, 1.1f, 1.15f, 1.2f }, Heads = { 0.85f, 1f, 1.07f, 1.2f };

    private static DogBodyAdjust Values(float leg, float head) => new() { LegRatio = leg, HeadSize = head };

    internal sealed class ShoulderRig : IDisposable
    {
        public readonly DogGroundFitCheck.GroundRig Ground = new();
        public readonly float Height;       // 조절하지 않은 어깨 높이 (부모 좌표)
        private readonly int[] shoulder;    // 고정한 정점들

        public DogBodyAdjuster Adjuster => Ground.Adjuster;
        private Rig Rig => Ground.Skin.Rig;
        private Transform Frame => Ground.Model.parent;

        public ShoulderRig()
        {
            Pose();
            var points = Points();
            var at = Frame.InverseTransformPoint(Rig.Map.Chest.position + Vector3.up * 0.02f);
            int center = Enumerable.Range(0, points.Length).OrderBy(i => (points[i] - at).sqrMagnitude).First(IsBody);
            float radius = 0.08f;
            shoulder = Enumerable.Range(0, points.Length).Where(i => IsBody(i) && (points[i] - points[center]).magnitude <= radius).ToArray();
            Height = HeightNow();
            Adjuster.Shoulder.Measure(Frame, Ground.Model, points, IsBody, points[center], radius, Height, Adjuster.Head, Adjuster.Leg);
        }

        /// <summary>어깨를 재는 자세 (걷기 첫 프레임)에 지금 조절값을 건다</summary>
        public void Pose() => Rig.Frame(0, 0f);

        /// <summary>고정한 어깨 정점의 높이 - 가장 낮은 다리 정점의 높이. 몸 전체 배율은 걸지 않은 값 (DogShoulderFit과 따로 계산)</summary>
        public float HeightNow()
        {
            var points = Points();
            float ground = Frame.InverseTransformPoint(new Vector3(0f, Ground.Lowest(Ground.Legs()), 0f)).y;
            return shoulder.Average(i => points[i].y) - ground;
        }

        private Vector3[] Points() => Array.ConvertAll(Ground.Skin.Vertices(), Frame.InverseTransformPoint);

        private bool IsBody(int i) => !Rig.Map.IsHeadOrTail(Ground.Skin.Bones[Ground.Skin.Skin.sharedMesh.boneWeights[i].boneIndex0]);

        public void Dispose() => Ground.Dispose();
    }

    private static string OneIsExact()
    {
        using var rig = new ShoulderRig();
        int changed = 0;
        rig.Adjuster.ShoulderScaleChanged += () => changed++;
        foreach (float leg in new[] { 1f, 0.98f, 1.02f, float.NaN })
        {
            var v = Adjust(40, 120, 1.3f);   // 꼬리는 어깨 높이와 관계없다
            v.LegRatio = leg;
            rig.Adjuster.SetValues(v);
            if (rig.Adjuster.ShoulderScale != 1f || rig.Adjuster.StrideRatio != 1f || changed > 0) return $"다리 {leg}: 배율 {rig.Adjuster.ShoulderScale:R}, 보폭 {rig.Adjuster.StrideRatio:R}, 알림 {changed}번";
        }
        rig.Adjuster.SetValues(Values(0.8f, 1.2f));
        if (rig.Adjuster.ShoulderScale == 1f || changed != 1) return $"다리 0.8인데 배율 {rig.Adjuster.ShoulderScale:R}, 알림 {changed}번";
        rig.Adjuster.Bind(rig.Ground.Skin.Rig.Map);   // 다른 모델: 재기 전에는 배율을 쓰지 않는다
        if (rig.Adjuster.ShoulderScale != 1f) return "연결을 끊은 뒤 이전 배율이 남음";
        rig.Adjuster.SetValues(Values(0.8f, 1.2f));
        return rig.Adjuster.ShoulderScale != 1f ? "재기 전인데 이전 모델의 배율을 씀" : null;
    }

    private static string MeasureLeavesNoTrace()
    {
        using var rig = new ShoulderRig();
        using var plain = new DogGroundFitCheck.GroundRig();
        plain.Skin.Rig.Frame(0, 0f);
        return DogBodyAdjusterCheck.Diff(rig.Ground.Skin.Rig.Pose(), plain.Skin.Rig.Pose()) != 0f ? "재고 나서 자세가 다름"
            : rig.Adjuster.IsAdjusted ? "재고 나서 조절이 걸려 있음"
            : rig.Ground.Skin.Helpers().Length > 0 ? "재면서 보조 뼈를 만듦"
            : rig.Ground.Skin.SkinIsOriginal("잰 뒤");
    }

    private static string MatrixMatchesHelpers()
    {
        using var rig = new DogLegPartCheck.SkinRig();
        using var plain = new DogLegPartCheck.SkinRig();
        foreach (float ratio in Legs)
            foreach (float time in new[] { 0f, 0.2f, 0.35f })
            {
                rig.Adjuster.SetValues(Values(ratio, 1f));
                rig.Rig.Frame(0, time);
                plain.Rig.Frame(0, time);
                var want = rig.Vertices();
                var got = plain.Vertices(Array.ConvertAll(plain.Bones, b => plain.Adjuster.Leg.TryStretch(b, ratio, out var m) ? m : b.localToWorldMatrix));
                float d = want.Zip(got, (p, q) => (p - q).magnitude).Max();
                if (d > 1e-5f) return $"{ratio}, {time}초: 정점이 {d}m 다름";
            }
        return null;
    }

    private static string KeepsHeight()
    {
        using var rig = new ShoulderRig();
        float moved = 0f;
        foreach (float leg in Legs)
            foreach (float head in Heads)
            {
                var v = Adjust(40, 120, 1.3f);
                (v.LegRatio, v.HeadSize) = (leg, head);
                rig.Adjuster.SetValues(v);
                rig.Pose();
                float raw = rig.HeightNow();
                moved = Mathf.Max(moved, Mathf.Abs(raw / rig.Height - 1f));
                // 어깨 40cm로 바꿔 0.1cm 이내
                string error = Near($"다리 {leg}, 머리 {head}의 어깨 (cm)", raw * rig.Adjuster.ShoulderScale / rig.Height * 40f, 40f, 0.1f) ??
                    Near("보폭", rig.Adjuster.StrideRatio, rig.Adjuster.ShoulderScale * leg, 0f);
                if (error != null) return error;
            }
        return moved < 0.05f ? $"시험이 잘못됨: 어깨가 {moved:P1}만 움직임" : null;
    }

    private static string NoAccumulation()
    {
        using var rig = new ShoulderRig();
        var expected = Legs.SelectMany(l => Heads.Select(h => (l, h))).ToDictionary(k => k, k =>
        {
            rig.Adjuster.SetValues(Values(k.l, k.h));
            return rig.Adjuster.ShoulderScale;
        });
        var keys = expected.Keys.ToArray();
        for (int i = 0; i < 3000; i++)
        {
            var (leg, head) = keys[i * 7 % keys.Length];
            if (i % 2 == 0) rig.Adjuster.PreviewValues(Values(leg, head));   // 끄는 동안
            else rig.Adjuster.SetValues(Values(leg, head));                  // 놓았을 때
            rig.Ground.Skin.Rig.Frame(i / 20 % 3, i * 0.016f % 0.7f);
            if (rig.Adjuster.ShoulderScale != expected[(leg, head)]) return $"{i}번째, 다리 {leg}, 머리 {head}: {rig.Adjuster.ShoulderScale:R} (처음 {expected[(leg, head)]:R})";
        }
        return null;
    }

    private static string ResetAndStorage()
    {
        using var rig = new ShoulderRig();
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DogShoulderFitCheck"));   // 저장소에 들어가지 않음
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "walking.glb");
        rig.Adjuster.SetValues(Values(0.8f, 1.2f));
        float scale = rig.Adjuster.ShoulderScale;
        var text = File.ReadAllText(DogBodyAdjustStore.Save(file, rig.Adjuster.Values));
        rig.Adjuster.SetValues(new DogBodyAdjust());   // Reset 버튼
        if (rig.Adjuster.ShoulderScale != 1f || rig.Adjuster.StrideRatio != 1f) return $"Reset 뒤 배율 {rig.Adjuster.ShoulderScale:R}";
        var loaded = DogBodyAdjustStore.Load(file);
        rig.Adjuster.SetValues(loaded);
        return First(Near("저장한 다리", loaded.LegRatio, 0.8f, 0f), Near("저장한 머리", loaded.HeadSize, 1.2f, 0f), Near("다시 불러온 배율", rig.Adjuster.ShoulderScale, scale, 0f),
            text.IndexOf("scale", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ? "저장 파일에 배율이 들어감" : null);
    }
}
