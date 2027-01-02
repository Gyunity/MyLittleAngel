// 마지막 꼬리 결과 저장(TailResultCache, tail-result.json) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using static TailLimiterCheck;

public static class TailResultCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("꼬리 결과 저장: 다시 읽은 값이 비트까지 같고, 그 값으로 열면 계산하지 않음", RestoresExactly),
        ("꼬리 결과 저장: 모델·설정·꼬리·몸 중 하나라도 다르면 쓰지 않음", RejectsMismatch),
        ("꼬리 결과 저장: 깨진 파일은 버리고 새로 계산해 바꿔 넣음", RejectsBroken),
        ("꼬리 결과 저장: 저장된 결과로 열고 바로 끌어도 확인한 모양만 보이고, 놓은 값이 맞음", DragsRightAfter),
        ("꼬리 결과 저장: 저장된 결과로 열고 바로 다리를 바꿔 놓아도 맞는 값", ChangesLegRightAfter),
        ("꼬리 결과 저장: 잇달아 저장하면 마지막 것만 남고, 지운 강아지의 폴더를 되살리지 않음", KeepsLatest),
        ("꼬리 결과 저장: 몸 모양 글이 언어 설정과 관계없고 값마다 다름", BodyText),
    };

    private static readonly TailAdjust Curled = new(40f, 135f, 1f), Other = new(20f, 100f, 1f);

    private static string NewModel(string name)
    {
        string dir = Path.Combine("Temp", "TailResultCheck", name), model = Path.Combine(dir, "dog.glb");
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir)) File.Delete(f);   // 이 점검이 만든 파일
        File.WriteAllText(model, "model");
        return model;
    }

    private static T Quiet<T>(Func<T> body)
    {
        bool log = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // 일부러 내는 경고와 읽을 때마다 나는 로그
        try { return body(); }
        finally { Debug.unityLogger.logEnabled = log; }
    }

    private static string Wait(TailResultCache c)
    {
        for (int i = 0; i < 1000 && c.IsWriting; i++) Thread.Sleep(5);
        return c.IsWriting ? "5초 안에 저장이 끝나지 않음" : null;
    }

    // 계산해서 저장까지 마친다
    private static string SaveOne(TailRig rig, string model, TailAdjust v, float leg)
    {
        var cache = new TailResultCache(model, "check");
        using var limiter = rig.Unsolved(results: cache);
        limiter.StartSolve(v, leg);
        return Finish(limiter) ?? Wait(cache) ?? (cache.Exists ? null : "저장 파일이 없음");
    }

    // 불러올 때와 같은 순서로 연다. 저장된 결과를 쓸 수 없으면 null
    private static TailLimiter Open(TailRig rig, string model, TailAdjust v, float leg, string basis = "check", Func<bool> count = null)
    {
        var limiter = rig.Unsolved(count, new TailResultCache(model, basis));
        if (limiter.Restore(limiter.FindSaved(v, leg).Result)) return limiter;
        limiter.Dispose();
        return null;
    }

    private static string RestoresExactly() => Quiet(() =>
    {
        using var rig = new TailRig();
        using var direct = rig.Limiter();
        string model = NewModel("exact");
        foreach (float leg in new[] { 1f, 0.8f, 1.2f })
            foreach (var v in new[] { TailAdjust.None, Other, Curled, new TailAdjust(33.3f, 77.7f, 1.3f) })
            {
                if (SaveOne(rig, model, v, leg) is { } error) return error;
                int calls = 0;
                using var limiter = Open(rig, model, v, leg, count: () => { calls++; return false; });
                if (limiter == null) return $"다리 {leg}, 들기 {v.Lift}: 저장한 결과를 쓰지 않음";
                var value = limiter.Limit(v, leg);
                if (calls > 0) return "저장한 결과가 있는데 계산함";
                var expected = direct.Limit(v, leg);
                if (!value.SameAs(expected) || limiter.WagScale != direct.WagScale || limiter.Ratio != direct.Ratio || limiter.LegTooClose != direct.LegTooClose)
                    return $"다리 {leg}, 들기 {v.Lift}: 계산한 값과 다름";
                limiter.Describe("점검");
            }
        return null;
    });

    private static string RejectsMismatch() => Quiet(() =>
    {
        using var rig = new TailRig();
        string model = NewModel("mismatch");
        if (SaveOne(rig, model, Curled, 1.2f) is { } error) return error;
        string Use(string what, TailAdjust v, float leg, string basis = "check")
        {
            using var limiter = Open(rig, model, v, leg, basis);
            return limiter != null ? what + "이 다른데 저장된 결과를 씀" : null;
        }
        using (var same = Open(rig, model, Curled, 1.2f)) if (same == null) return "시험이 잘못됨: 모두 같은데 쓰지 않음";
        var bad = Use("들기", new(40.001f, 135f, 1f), 1.2f) ?? Use("말림", new(40f, 134f, 1f), 1.2f) ?? Use("길이", new(40f, 135f, 1.1f), 1.2f) ??
                  Use("다리", Curled, 1.15f) ?? Use("다리(1.0)", Curled, 1f) ?? Use("설정", Curled, 1.2f, "check2");
        if (bad != null) return bad;
        File.WriteAllText(model, "modem");   // 길이는 같고 내용만 다름
        return Use("모델", Curled, 1.2f);
    });

    private static string RejectsBroken() => Quiet(() =>
    {
        using var rig = new TailRig();
        string model = NewModel("broken");
        if (SaveOne(rig, model, Curled, 1.2f) is { } error) return error;
        string path = new TailResultCache(model, "check").FilePath, good = File.ReadAllText(path);
        int wag = good.IndexOf("\"wagScale\":\"", StringComparison.Ordinal) + 12;
        var broken = new[]
        {
            "", "null", "[]", "{}", "{\"model\":1}", good[..(good.Length / 2)], good[..^1], "\0\0\0\0" + good[4..],
            good[..wag] + "0.9" + good[(wag + 3)..], good.Replace("legRatio=1.2", "legRatio=1.25"), good.Replace("\"legTooClose\":false", "\"legTooClose\":true"), good.Replace("\"at\":[", "\"at\":[9"),
        };
        for (int i = 0; i < broken.Length; i++)
        {
            if (broken[i] == good) return $"시험이 잘못됨: {i}번이 원래 내용과 같음";
            File.WriteAllText(path, broken[i]);
            using var limiter = Open(rig, model, Curled, 1.2f);
            if (limiter != null) return $"깨진 파일 {i}번을 씀";
        }
        if (SaveOne(rig, model, Curled, 1.2f) is { } again) return again;
        return File.ReadAllText(path) == good || Open(rig, model, Curled, 1.2f) is { } ok && Done(ok) ? null : "깨진 파일을 새 결과로 바꾸지 않음";
    });

    private static bool Done(TailLimiter l) { l.Dispose(); return true; }

    private static string DragsRightAfter() => Quiet(() =>
    {
        using var rig = new TailRig();
        using var direct = rig.Limiter();
        string model = NewModel("drag");
        foreach (float leg in new[] { 1f, 0.8f, 1.2f })
            foreach (var (from, to) in new[] { (Curled, new TailAdjust(-20f, 135f, 1f)), (Other, new(60f, 135f, 1.3f)), (TailAdjust.None, Curled) })
            {
                if (SaveOne(rig, model, from, leg) is { } error) return error;
                using var limiter = Open(rig, model, from, leg);
                if (limiter == null) return "저장한 결과를 쓰지 않음";
                var start = limiter.Limit(from, leg);
                var shown = limiter.Preview(to, leg, start);
                if (!shown.SameAs(start)) return "몸이 없는데 확인하지 않은 모양을 보여 줌";
                if (!limiter.IsChecking) return "끌었는데 확인 중이 아님";
                for (int i = 0; limiter.IsChecking; i++)
                {
                    if (i > 1000) return "5초 안에 따라오지 않음";
                    limiter.TryFinish();
                    if (limiter.HasNewPreview) shown = limiter.Preview(to, leg, shown);
                    if (!shown.SameAs(start) && !direct.Limit(shown, leg).SameAs(shown)) return $"다리 {leg}: 한계를 넘은 모양이 보임 ({shown.Lift}/{shown.Curl})";
                    Thread.Sleep(5);
                }
                limiter.StartSolve(to, leg);
                if (Finish(limiter) is { } late) return late;
                if (!limiter.Limit(to, leg).SameAs(direct.Limit(to, leg)) || limiter.WagScale != direct.WagScale || limiter.Ratio != direct.Ratio) return $"다리 {leg}: 놓은 값이 다름";
            }
        return null;
    });

    private static string ChangesLegRightAfter() => Quiet(() =>
    {
        using var rig = new TailRig();
        using var direct = rig.Limiter();
        string model = NewModel("leg");
        foreach (var (from, to) in new[] { (1f, 1.2f), (1.2f, 1f), (1.2f, 0.8f) })
            foreach (bool warm in new[] { false, true })
            {
                if (SaveOne(rig, model, Curled, from) is { } error) return error;
                using var limiter = Open(rig, model, Curled, from);
                if (limiter == null) return "저장한 결과를 쓰지 않음";
                var start = limiter.Limit(Curled, from);
                if (warm) limiter.Warm(Curled, from);   // 패널이 열려 몸을 만드는 중
                if (!limiter.Preview(Curled, to, start).SameAs(start)) return "다리를 끄는 동안 꼬리 모양이 바뀜";
                limiter.StartSolve(Curled, to);
                if (Finish(limiter) is { } late) return late;
                if (!limiter.Limit(Curled, to).SameAs(direct.Limit(Curled, to)) || limiter.WagScale != direct.WagScale || limiter.Ratio != direct.Ratio) return $"{from} → {to}: 값이 다름";
            }
        return null;
    });

    private static string KeepsLatest() => Quiet(() =>
    {
        string model = NewModel("latest");
        var cache = new TailResultCache(model, "check");
        TailLimitSolver.Result R(int i) => new() { Value = new(i, 1f, 1f), WagScale = 0.5f, Ratio = float.PositiveInfinity };
        for (int i = 0; i < 200; i++) cache.Save(new(i, 2f, 1f), "", R(i), false);
        if (Wait(cache) is { } error) return error;
        if (new TailResultCache(model, "check").Find(new(199f, 2f, 1f), "") is not { } s || s.result.Value.Lift != 199f || !float.IsPositiveInfinity(s.result.Ratio)) return "마지막 결과가 아님";
        if (Directory.GetFiles(Path.GetDirectoryName(model)).Length != 2) return "임시 파일이 남음";
        Directory.Delete(Path.GetDirectoryName(model), true);
        cache.Save(new(1f, 2f, 1f), "", R(1), false);
        return Wait(cache) ?? (Directory.Exists(Path.GetDirectoryName(model)) ? "지운 폴더를 되살림" : null);
    });

    private static string BodyText()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var name in new[] { "ko-KR", "de-DE" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                if (TailLimitBody.Key(1f) != "") return "모두 원래대로인데 빈 글이 아님";
                if (TailLimitBody.Key(1.2f) != "legRatio=1.2") return $"{name}: {TailLimitBody.Key(1.2f)}";
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
        int steps = LegPart.StepOf(LegPart.MaxRatio) + 1;
        return Enumerable.Range(0, steps).Select(i => TailLimitBody.Key(LegPart.RatioAt(i))).Distinct().Count() == steps ? null : "다른 다리 값인데 글이 같음";
    }
}
