// 꼬리를 끄는 동안 확인한 모양만 보여 주는지(TailDrag) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.Threading;
using UnityEngine;
using static TailLimiterCheck;

public static class TailDragCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("꼬리 끌기: 끄는 동안 보이는 모양이 모두 한계 안이고, 멈추면 놓은 값과 같음", ShowsOnlySafe),
        ("꼬리 끌기: 다리를 막 바꿔 확인한 모양이 없으면 그 다리의 한계부터 구함", StartsFromLimit),
        ("꼬리 끌기: 확인 중 상태가 켜졌다가 끝나면 꺼짐", ReportsChecking),
        ("꼬리 끌기: 놓거나 버린 뒤에는 늦은 모양을 쓰지 않음", DropsLateShape),
    };

    private static readonly TailAdjust Curled = new(40f, 135f, 1f), Other = new(20f, 100f, 1f);

    // GlbRuntimeLoader.Update처럼 새 모양이 있을 때만 다시 묻는다. 확인이 끝나면 null
    private static string Settle(TailLimiter limiter, TailAdjust wanted, float leg, ref TailAdjust shown, Func<TailAdjust, string> check)
    {
        for (int i = 0; i < 1000; i++)
        {
            limiter.TryFinish();
            if (limiter.HasNewPreview) shown = limiter.Preview(wanted, leg, shown);
            if (check(shown) is { } error) return error;
            if (!limiter.IsChecking) return null;
            Thread.Sleep(5);
        }
        return "5초 안에 확인이 끝나지 않음";
    }

    private static string ShowsOnlySafe()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        string Safe(TailAdjust v, float leg) => direct.Limit(v, leg).SameAs(v) ? null : $"다리 {leg}: 한계를 넘은 모양이 보임 ({v.Lift}/{v.Curl}/{v.Length})";
        foreach (float leg in new[] { 1f, 0.8f, 1.2f })
        {
            var shown = limiter.Limit(TailAdjust.None, leg);
            foreach (var (from, to) in new[] { (TailAdjust.None, Curled), (Curled, new(-20f, 135f, 0.7f)), (new(-20f, 0f, 1f), new(60f, 135f, 1.3f)), (Curled, Other) })
            {
                for (int i = 0; i <= 20; i++)
                {
                    float t = i / 20f;
                    var wanted = new TailAdjust(Mathf.Lerp(from.Lift, to.Lift, t), Mathf.Lerp(from.Curl, to.Curl, t), Mathf.Lerp(from.Length, to.Length, t));
                    shown = limiter.Preview(wanted, leg, shown);
                    if (Safe(shown, leg) is { } error) return error;
                    Thread.Sleep(2);
                }
                if (Settle(limiter, to, leg, ref shown, v => Safe(v, leg)) is { } late) return late;
                var exact = direct.Limit(to, leg);
                if (!shown.SameAs(exact)) return $"다리 {leg}: 멈춘 모양 {shown.Lift}/{shown.Curl} (놓은 값 {exact.Lift}/{exact.Curl})";
            }
        }
        return null;
    }

    private static string StartsFromLimit()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        var before = limiter.Limit(Curled, 1f);
        var shown = before;
        limiter.StartSolve(Curled, 1.2f);
        shown = limiter.Preview(Other, 1.2f, shown);   // 1.2의 몸이 나오기 전에 꼬리를 끎
        if (!shown.SameAs(before)) return "몸이 없는데 모양이 바뀜";
        if (!limiter.IsChecking) return "몸을 기다리는데 확인 중이 아님";
        string error = Settle(limiter, Other, 1.2f, ref shown, v => v.SameAs(before) || direct.Limit(v, 1.2f).SameAs(v) ? null : $"한계를 넘은 모양이 보임 ({v.Lift}/{v.Curl})");
        return error ?? (shown.SameAs(direct.Limit(Other, 1.2f)) ? null : "다리 1.2의 한계와 다름");
    }

    private static string ReportsChecking()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        var shown = limiter.Limit(TailAdjust.None, 1f);
        if (limiter.IsChecking) return "끌지 않았는데 확인 중";
        shown = limiter.Preview(Curled, 1f, shown);
        if (!limiter.IsChecking) return "끌었는데 확인 중이 아님";
        if (Settle(limiter, Curled, 1f, ref shown, _ => null) is { } error) return error;
        limiter.Preview(TailAdjust.None, 1.1f, shown);
        if (limiter.IsChecking) return "다리를 끄는 중인데 확인 중";
        limiter.Preview(Other, 1f, shown);
        limiter.StartSolve(Other, 1f);
        return limiter.IsChecking ? "놓았는데 확인 중으로 남음" : Finish(limiter);
    }

    private static string DropsLateShape()
    {
        using var rig = new TailRig();
        var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        limiter.Preview(Curled, 1f, TailAdjust.None);
        limiter.StartSolve(Other, 1f);
        if (Finish(limiter) is { } error) return error;
        Thread.Sleep(100);
        if (limiter.HasNewPreview) return "놓은 뒤에 끌던 모양이 들어감";
        if (!limiter.Limit(Other, 1f).SameAs(direct.Limit(Other, 1f))) return "놓은 값이 다름";
        limiter.Preview(Curled, 1f, TailAdjust.None);
        limiter.Dispose();
        Thread.Sleep(100);
        return limiter.HasNewPreview || limiter.IsChecking ? "버린 뒤에도 모양이 들어감" : null;
    }
}
