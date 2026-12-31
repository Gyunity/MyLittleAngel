// 다리를 바꿨을 때 꼬리 한계를 다시 계산하는지 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static DogBodyAdjusterCheck;
using TailRig = TailLimiterCheck.TailRig;

public static class LegTailCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("다리 + 꼬리: 뒤에서 행렬로 계산한 다리가 화면의 다리와 같음", SameLegsAsScreen),
        ("다리 + 꼬리: 끄는 동안 꼬리 모양을 지키고, 놓으면 그 다리의 한계로 바뀜", DragAndRelease),
        ("다리 + 꼬리: 1.0으로 돌아오면 처음과 완전히 같음", BackToOne),
        ("다리 + 꼬리: 몸을 만드는 중에 꼬리를 끌면 더 말지 않고, 놓으면 맞는 값", TailDragWhileBuilding),
        ("다리 + 꼬리: 계산 중에 다리를 또 끌거나 버리면 늦은 결과를 쓰지 않음", DropsLateBody),
        ("다리 + 꼬리: 되돌려 결과를 다시 쓴 뒤에도 몸을 그 다리로 맞춤", RebuildsAfterReuse),
        ("다리 + 꼬리: 다리 1.0이 아니면 저장 파일을 읽거나 쓰지 않음", KeepsCacheFile),
        ("다리 + 꼬리: 조절 0인 꼬리가 다리 때문에 가까워지면 알리고, 1.0에서는 알리지 않음", WarnsAboutLeg),
        ("다리 + 꼬리: 한계 계산과 화면 정점에서 따로 잰 값이 서로 맞음", DirectAgrees),
    };

    private static readonly TailAdjust Curled = new(40f, 135f, 1f), Other = new(20f, 100f, 1f);

    private static string Differs(string when, TailLimiter a, TailLimiter b, TailAdjust v, float leg)
    {
        var x = a.Limit(v, leg);
        var y = b.Limit(v, leg);
        return x.SameAs(y) && a.WagScale == b.WagScale && a.Ratio == b.Ratio ? null
            : $"{when}: 들기 {x.Lift} 말림 {x.Curl} 흔들기 {a.WagScale} 거리 {a.Ratio} (기대 {y.Lift} {y.Curl} {b.WagScale} {b.Ratio})";
    }

    private static string SameLegsAsScreen()
    {
        using var rig = new TailRig();
        var set = rig.Poses(rig.Surface());
        foreach (float ratio in new[] { 0.8f, 0.95f, 1.2f })
        {
            var moved = Task.Run(() => set.WithLeg(ratio)).Result;   // 다른 스레드에서도 된다
            rig.Skin.Adjuster.SetValues(new DogBodyAdjust { LegRatio = ratio });
            for (int p = 0; p < 4; p++)
            {
                rig.Skin.Rig.Frame(0, 0.7f * p / 4f);
                var screen = Array.ConvertAll(rig.Skin.Skin.bones, b => b.localToWorldMatrix);
                for (int b = 0; b < screen.Length; b++)
                    for (int k = 0; k < 16; k++)
                        if (Mathf.Abs(screen[b][k] - moved.Poses[p].Bones[0][b][k]) > 1e-5f)
                            return $"{ratio}, {moved.Poses[p].Name}: {rig.Skin.Bones[b].name} 행렬이 다름";
            }
        }
        return set.WithLeg(1f) == set ? null : "1.0인데 자세를 새로 만듦";
    }

    private static string DragAndRelease()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        var shown = limiter.Limit(Curled, 1f);
        float ratio = limiter.Ratio;
        foreach (float leg in new[] { 1.05f, 1.1f, 1.2f })
        {
            if (!limiter.Preview(Curled, leg, shown).SameAs(shown)) return $"{leg}: 끄는 동안 꼬리 모양이 바뀜";
            if (limiter.WagScale != TailLimiterCheck.MinWag || limiter.Ratio != ratio) return $"{leg}: 끄는 동안 흔들기 {limiter.WagScale}, 거리 {limiter.Ratio}";
        }
        if (!limiter.StartSolve(Curled, 1.2f) || !limiter.IsSolving) return "놓았는데 계산을 시작하지 않음";
        if (TailLimiterCheck.Finish(limiter) is { } error) return error;
        float wag = limiter.WagScale, after = limiter.Ratio;
        direct.Limit(Curled, 1.2f);
        if (wag != direct.WagScale || after != direct.Ratio) return $"끝난 뒤 흔들기 {wag}, 거리 {after} (기대 {direct.WagScale}, {direct.Ratio})";
        return Differs("끝난 뒤", limiter, direct, Curled, 1.2f);
    }

    private static string BackToOne()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var fresh = rig.Limiter();
        foreach (float leg in new[] { 1.2f, 0.8f, 1f })
        {
            if (!limiter.StartSolve(Curled, leg)) return $"{leg}: 계산을 시작하지 않음";
            if (TailLimiterCheck.Finish(limiter) is { } error) return error;
        }
        return First(Differs("말림", limiter, fresh, Curled, 1f), Differs("다른 값", limiter, fresh, Other, 1f), Differs("조절 0", limiter, fresh, TailAdjust.None, 1f));
    }

    private static string TailDragWhileBuilding()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        var shown = limiter.Limit(Other, 1f);
        limiter.StartSolve(Other, 0.8f);
        var more = limiter.Preview(Curled, 0.8f, shown);
        if (limiter.IsSolving) return "꼬리를 끌었는데 앞의 계산이 남음";
        if (more.Curl > shown.Curl) return $"몸이 없는데 더 맒 ({shown.Curl} → {more.Curl})";
        if (limiter.Preview(Other.WithCurl(shown.Curl * 0.5f), 0.8f, shown).Curl != shown.Curl * 0.5f) return "말림을 줄일 수 없음";
        // 몸이 다 되고 칸이 채워지면 어림값이 다시 나온다. 어떤 값이든 그 다리의 정확한 한계를 넘지 않아야 한다
        var exact = direct.Limit(Curled, 0.8f);
        for (int i = 0; i < 1000; i++)
        {
            var v = limiter.Preview(Curled, 0.8f, shown);
            if (v.Lift == Curled.Lift && v.Curl > exact.Curl + 0.6f) return $"끄는 동안 한계 {exact.Curl}보다 많이 맒 ({v.Curl})";
            if (v.Lift == Curled.Lift) break;
            if (i == 999) return "몸이 다 되어도 꼬리가 따라오지 않음";
            Thread.Sleep(5);
        }
        limiter.StartSolve(Curled, 0.8f);
        return TailLimiterCheck.Finish(limiter) ?? Differs("놓은 뒤", limiter, direct, Curled, 0.8f);
    }

    private static string DropsLateBody()
    {
        using var rig = new TailRig();
        var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        var shown = limiter.Limit(Curled, 1f);
        float ratio = limiter.Ratio;
        limiter.StartSolve(Curled, 1.2f);
        limiter.Preview(Curled, 0.8f, shown);
        Thread.Sleep(150);
        if (limiter.IsSolving || limiter.TryFinish() || limiter.Ratio != ratio) return "취소한 1.2의 결과가 들어감";
        limiter.StartSolve(Curled, 0.8f);
        if ((TailLimiterCheck.Finish(limiter) ?? Differs("다시 놓은 뒤", limiter, direct, Curled, 0.8f)) is { } error) return error;
        limiter.StartSolve(Other, 1.2f);
        limiter.Dispose();
        Thread.Sleep(150);
        return limiter.IsSolving || limiter.TryFinish() ? "버린 뒤에도 결과가 들어감" : null;
    }

    private static string RebuildsAfterReuse()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        var shown = limiter.Limit(Curled, 1f);
        // 1.2의 몸은 다 됐지만 결과가 나오기 전에 1.0으로 되돌린 경우
        limiter.Warm(Curled, 1.2f);
        Thread.Sleep(150);
        limiter.TryFinish();
        if (!limiter.Preview(Curled, 1f, shown).SameAs(shown) || limiter.StartSolve(Curled, 1f)) return "되돌렸는데 전 결과를 쓰지 않음";
        limiter.Warm(Curled, 1f);
        Thread.Sleep(150);
        limiter.TryFinish();
        return Differs("되돌린 뒤 다른 값", limiter, direct, Other, 1f);
    }

    private static string KeepsCacheFile()
    {
        string dir = Path.Combine("Temp", "LegTailCheck"), model = Path.Combine(dir, "dog.glb");
        Directory.CreateDirectory(dir);
        File.WriteAllText(model, "model");
        string saved = TailLimitCache.PathFor(model);
        File.WriteAllText(saved, "keep");
        using var rig = new TailRig();
        using var limiter = rig.Limiter(new TailLimitCache(model, "check"));
        limiter.Limit(Curled, 1.2f);
        File.WriteAllText(saved, "keep");
        for (int i = 0; i < 60; i++) { limiter.Warm(Curled, 1.2f); Thread.Sleep(5); }
        limiter.Dispose();
        Thread.Sleep(50);
        return File.ReadAllText(saved) == "keep" ? null : "다리 1.2에서 저장 파일을 씀";
    }

    private static string WarnsAboutLeg()
    {
        using var rig = new TailRig();
        var surface = rig.Surface();
        // 꼬리를 뒷다리 쪽으로 늘어뜨린 자세. 다리가 길어지면 무릎이 꼬리 쪽으로 밀려난다
        var tail = rig.Skin.Rig.Map.Tail[0];
        var poses = rig.Poses(surface, walk: 1, idle: 0, () => tail.rotation = Quaternion.AngleAxis(-100f, Vector3.right) * tail.rotation);
        using var limiter = rig.Limiter(surface, poses, 0.1f);
        limiter.Limit(TailAdjust.None, 1f);
        if (limiter.LegTooClose) return "다리 1.0인데 알림";
        bool log = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // 일부러 내는 경고
        try
        {
            float one = limiter.Ratio;
            var value = limiter.Limit(TailAdjust.None, 1.2f);
            if (!limiter.LegTooClose) return $"가까워졌는데 알리지 않음 (거리 {one} → {limiter.Ratio})";
            if (!value.SameAs(TailAdjust.None) || !(limiter.Ratio < one)) return $"시험이 잘못됨: 거리 {one} → {limiter.Ratio}";
            limiter.Limit(TailAdjust.None, 1f);
            return limiter.LegTooClose ? "1.0으로 돌아왔는데 알림이 남음" : null;
        }
        finally { Debug.unityLogger.logEnabled = log; }
    }

    private static string DirectAgrees()
    {
        using var rig = new TailRig();
        var surface = rig.Surface();
        using var limiter = rig.Limiter(surface, rig.Poses(surface, walk: 1, idle: 0), 0.2f);
        foreach (float leg in new[] { 0.8f, 1f, 1.2f })
        {
            var shown = limiter.Limit(new TailAdjust(30f, 60f, 1f), leg);
            rig.Skin.Adjuster.SetValues(new DogBodyAdjust { Tail = shown, LegRatio = leg });
            rig.Skin.Rig.Frame(0, 0f);
            float direct = limiter.MeasureDirect(rig.Skin.Vertices().ToList(), 1f);
            rig.Skin.Adjuster.Restore();
            if (float.IsInfinity(limiter.Ratio)) return "시험이 잘못됨: 안전 거리보다 멂";
            if (Near($"다리 {leg} 거리 / 몸 길이", direct, limiter.Ratio, 1e-5f) is { } error) return error;
        }
        return null;
    }
}
