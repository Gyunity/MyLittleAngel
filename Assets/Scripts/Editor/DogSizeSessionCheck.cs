// 조절하는 동안 몸 크기 고정(DogSizeSession) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using static DogBodyAdjusterCheck;

public static class DogSizeSessionCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("조절 중: 다리 0.8 → 1.2에도 머리와 몸의 크기가 그대로이고 발 높이를 지킴", HoldsBody),
        ("조절 끝: 어깨 높이가 입력값과 같고 머리:몸:다리 비율은 끝내기 전과 같음", SettlesToHeight),
        ("조절 끝: 0.3초 동안 튀지 않고 옮기며 프레임마다 발 높이를 지킴", SettlesSmoothly),
        ("조절: 시작을 두 번, 시작 없이 끝, 끝을 두 번 불러도 문제없음", ToleratesExtraCalls),
        ("조절: 여러 번 시작하고 끝내거나 옮기는 중에 다시 열어도 쌓이지 않고, 1.0이면 완전히 같음", NoAccumulation),
        ("조절: 도중에 모델을 바꾸면 이전 크기를 버리고, 새 모델에서도 조절이 이어짐", ModelChange),
        ("조절 끝: 옮기는 동안 메모리를 새로 만들지 않음", NoAllocation),
    };

    private const float Frame = 1f / 60f;

    // 배율을 실제로 거는 가짜 강아지
    private sealed class SizeRig : IDisposable
    {
        public readonly DogShoulderFitCheck.ShoulderRig Shoulder = new();
        public int Changed;

        public DogBodyAdjuster Adjuster => Shoulder.Adjuster;
        private DogGroundFitCheck.GroundRig Ground => Shoulder.Ground;
        private DogBoneMap Map => Ground.Skin.Rig.Map;

        public SizeRig() => Adjuster.ShoulderScaleChanged += () =>
        {
            Changed++;
            Ground.Model.localScale = Vector3.one * Adjuster.ShoulderScale;
        };

        public void Set(float leg, float head = 1f)
        {
            Adjuster.SetValues(new DogBodyAdjust { LegRatio = leg, HeadSize = head });
            Shoulder.Pose();
        }

        /// <summary>실제 순서: 되돌리기 → 크기 옮기기 → 애니메이션 → 덧씌우기. 발 높이가 지켜지지 않으면 오류를 돌려준다</summary>
        public string Step(float time = 0f)
        {
            Adjuster.Restore();
            Adjuster.Advance(Frame);
            Ground.Skin.Rig.Walk.SampleAnimation(Ground.Model.gameObject, time);
            float want = Ground.Lowest(Ground.Legs());
            Adjuster.Apply();
            return Near("가장 낮은 발 높이", Ground.Lowest(Ground.Legs()), want, 0.0005f);
        }

        public string Finish()
        {
            for (int i = 0; i < 100 && Adjuster.IsSettling; i++) if (Step() is { } error) return error;
            return Adjuster.IsSettling ? "100프레임이 지나도 끝나지 않음" : null;
        }

        public float Height => Shoulder.HeightNow();
        public float Head => Map.Head.lossyScale.y;
        public float Body => Vector3.Distance(Map.Hips.position, Map.Chest.position);
        public float Leg => Vector3.Distance(Map.FrontLegL.position, Map.FrontToeL.position);

        public void Dispose() => Shoulder.Dispose();
    }

    private static string HoldsBody()
    {
        using var rig = new SizeRig();
        rig.Set(0.9f, 1.1f);   // 조절해 둔 강아지를 다시 여는 경우
        float scale = rig.Adjuster.ShoulderScale, head = rig.Head, body = rig.Body, leg = rig.Leg;
        rig.Adjuster.BeginAdjust();
        foreach (float ratio in new[] { 0.8f, 0.95f, 1f, 1.2f, 0.8f, 1.2f })
        {
            rig.Set(ratio, 1.1f);
            string error = First(Near($"{ratio} 배율", rig.Adjuster.ShoulderScale, scale, 0f), Near($"{ratio} 머리 크기", rig.Head, head, 1e-6f),
                Near($"{ratio} 몸 길이", rig.Body, body, 1e-6f), rig.Step(0.2f));
            if (error != null) return error;
            rig.Shoulder.Pose();
        }
        return rig.Leg / leg < 1.2f ? $"다리가 바뀌지 않음 ({leg} → {rig.Leg})" : null;
    }

    private static string SettlesToHeight()
    {
        using var rig = new SizeRig();
        using var direct = new SizeRig();
        float off = 0f;   // 끝내기 전 어깨 높이가 틀어진 정도. 머리와 다리가 서로 상쇄하는 조합도 있어 가장 큰 값을 본다
        foreach (float leg in new[] { 0.8f, 1.2f })
            foreach (float headSize in new[] { 0.85f, 1.2f })
            {
                rig.Adjuster.BeginAdjust();
                rig.Set(leg, headSize);
                float head = rig.Head / rig.Body, legs = rig.Leg / rig.Body, raw = rig.Height;
                off = Mathf.Max(off, Mathf.Abs(raw / rig.Shoulder.Height - 1f));
                rig.Adjuster.EndAdjust();
                string error = rig.Finish();
                rig.Shoulder.Pose();
                direct.Set(leg, headSize);   // 조절 화면 없이 불러온 것과 같아야 한다
                error ??= First(Near("어깨 높이 (cm)", rig.Height / rig.Shoulder.Height * 40f, 40f, 0.1f), Near("머리:몸", rig.Head / rig.Body, head, 1e-4f),
                    Near("다리:몸", rig.Leg / rig.Body, legs, 1e-4f), Near("바로 맞춘 배율", rig.Adjuster.ShoulderScale, direct.Adjuster.ShoulderScale, 0f));
                if (error != null) return $"다리 {leg}, 머리 {headSize}: {error}";
            }
        return off < 0.05f ? $"시험이 잘못됨: 끝내기 전에도 어깨 높이가 맞음 ({off:P1})" : null;
    }

    private static string SettlesSmoothly()
    {
        using var rig = new SizeRig();
        rig.Adjuster.BeginAdjust();
        rig.Set(0.8f);
        rig.Adjuster.EndAdjust();
        if (rig.Adjuster.ShoulderScale != 1f) return "끝내자마자 크기가 튐";
        int frames = 0;
        float last = 1f, biggest = 0f;
        while (rig.Adjuster.IsSettling && frames < 100)
        {
            string error = rig.Step(frames * 0.031f % 0.7f);
            if (error != null) return $"{frames}프레임: {error}";
            float now = rig.Adjuster.ShoulderScale;
            if (now < last) return $"{frames}프레임: 배율이 거꾸로 감 ({last} → {now})";
            biggest = Mathf.Max(biggest, now - last);
            last = now;
            frames++;
        }
        float total = last - 1f;
        // 부드러운 곡선의 가장 빠른 곳은 평균의 1.5배
        return First(Near("걸린 시간 (초)", frames * Frame, DogSizeSession.SettleSeconds, 0.02f),
            biggest > total * 1.6f / 18f ? $"한 프레임에 {biggest / total:P0}가 바뀜" : null);
    }

    private static string ToleratesExtraCalls()
    {
        using var rig = new SizeRig();
        rig.Adjuster.EndAdjust();   // 시작 없이 끝
        if (rig.Adjuster.IsSettling || rig.Adjuster.IsAdjusting || rig.Changed > 0) return "시작 없이 끝냈는데 상태가 바뀜";
        rig.Set(0.8f);
        float fit = rig.Adjuster.ShoulderScale;
        if (fit == 1f) return "조절 중이 아닌데 바로 맞추지 않음";
        rig.Adjuster.EndAdjust();
        if (rig.Adjuster.ShoulderScale != fit || rig.Adjuster.IsSettling) return "시작 없이 끝냈는데 크기가 바뀜";

        rig.Adjuster.BeginAdjust();
        rig.Set(1.2f);
        rig.Adjuster.BeginAdjust();   // 두 번째 시작이 고정한 값을 바꾸지 않는다
        if (rig.Adjuster.ShoulderScale != fit) return "두 번째 시작에서 크기가 바뀜";
        rig.Adjuster.EndAdjust();     // 한 번만 끝내도 끝난다
        if (rig.Adjuster.IsAdjusting || !rig.Adjuster.IsSettling) return "두 번 시작한 뒤 한 번 끝냈는데 끝나지 않음";
        rig.Step();
        float middle = rig.Adjuster.ShoulderScale;
        rig.Adjuster.EndAdjust();     // 옮기는 중에 또 끝: 처음부터 다시 옮기지 않는다
        if (rig.Adjuster.ShoulderScale != middle) return "끝을 두 번 부르자 크기가 튐";
        string error = rig.Finish();
        using var direct = new SizeRig();
        direct.Set(1.2f);
        return error ?? Near("끝난 배율", rig.Adjuster.ShoulderScale, direct.Adjuster.ShoulderScale, 0f);
    }

    private static string NoAccumulation()
    {
        using var rig = new SizeRig();
        using var plain = new SizeRig();
        for (int i = 0; i < 50; i++)   // 값을 바꾸지 않고 열고 닫기
        {
            rig.Adjuster.BeginAdjust();
            rig.Step(i * 0.017f % 0.7f);
            rig.Adjuster.EndAdjust();
            rig.Step(i * 0.017f % 0.7f);
        }
        if (rig.Changed > 0 || rig.Adjuster.ShoulderScale != 1f) return $"1.0에서 열고 닫았는데 크기 알림이 {rig.Changed}번 옴";

        var legs = new[] { 0.8f, 1.15f, 0.95f, 1.2f, 1f };
        for (int i = 0; i < 300; i++)
        {
            rig.Adjuster.BeginAdjust();
            rig.Set(legs[i % legs.Length], i % 3 == 0 ? 1.2f : 0.9f);
            rig.Adjuster.EndAdjust();
            for (int f = 0; f < i % 25; f++) if (rig.Step(f * 0.02f) is { } bad) return $"{i}번째: {bad}";   // 옮기는 중에 다시 열기도 한다
        }
        rig.Adjuster.BeginAdjust();
        rig.Set(1f);   // Reset 버튼
        rig.Adjuster.EndAdjust();
        string error = rig.Finish();
        if (error != null) return error;
        rig.Shoulder.Pose();
        plain.Shoulder.Pose();
        float d = Diff(rig.Shoulder.Ground.Skin.Rig.Pose(), plain.Shoulder.Ground.Skin.Rig.Pose());
        return rig.Adjuster.ShoulderScale != 1f ? $"Reset 뒤 배율 {rig.Adjuster.ShoulderScale:R}"
            : d != 0f || !rig.Shoulder.Ground.Model.localPosition.Equals(plain.Shoulder.Ground.Model.localPosition) || rig.Height != plain.Height ? $"Reset 뒤 자세나 자리가 다름 ({d})" : null;
    }

    private static string ModelChange()
    {
        using var rig = new SizeRig();
        rig.Adjuster.BeginAdjust();
        rig.Set(0.8f);
        rig.Adjuster.FitNow();   // 불러온 직후: 조절 중이어도 바로 맞추고 그 크기로 고정한다
        float fit = rig.Adjuster.ShoulderScale;
        rig.Set(1.2f);
        if (fit == 1f || rig.Adjuster.ShoulderScale != fit || !rig.Adjuster.IsAdjusting) return "불러온 크기로 고정되지 않음";
        rig.Adjuster.EndAdjust();
        rig.Step();
        rig.Adjuster.BeginAdjust();
        rig.Adjuster.Bind(rig.Shoulder.Ground.Skin.Rig.Map);
        return rig.Adjuster.ShoulderScale != 1f || rig.Adjuster.IsSettling ? "이전 모델의 크기가 남음"
            : !rig.Adjuster.IsAdjusting ? "화면이 열려 있는데 조절이 끝남" : null;
    }

    private static string NoAllocation()
    {
        using var rig = new SizeRig();
        rig.Adjuster.BeginAdjust();
        rig.Set(0.8f);
        rig.Adjuster.Restore();
        rig.Adjuster.Apply();
        var recorder = Recorder.Get("GC.Alloc");
        recorder.FilterToCurrentThread();
        int Count(Action action)
        {
            recorder.enabled = false;
            recorder.enabled = true;
            for (int i = 0; i < 15; i++) action();
            recorder.enabled = false;
            return recorder.sampleBlockCount;
        }
        object keep = null;
        int control = Count(() => keep = new int[4]);
        rig.Adjuster.EndAdjust();
        int made = Count(() => { rig.Adjuster.Restore(); rig.Adjuster.Advance(Frame); rig.Adjuster.Apply(); });
        return control < 15 || keep == null ? $"시험이 잘못됨: 새 메모리 15번 중 {control}번만 세어짐"
            : rig.Changed < 15 ? $"시험이 잘못됨: 크기가 {rig.Changed}번만 바뀜" : made > 0 ? $"15프레임에 {made}번 새로 만듦" : null;
    }
}
