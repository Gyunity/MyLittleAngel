// 꼬리 한계(TailLimiter, TailSurface, DogPoseSet) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static DogBodyAdjusterCheck;

public static class TailLimiterCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("꼬리 한계: 끄는 중 → 놓음 → 계산 끝에서 흔들기 폭과 거리가 차례로 바뀜", DragAndRelease),
        ("꼬리 한계: 끌었다가 되돌리면 전 결과를 흔들기 폭까지 다시 씀", DragBack),
        ("꼬리 한계: 계산 중에 다시 끌거나 버리면 늦게 끝난 결과를 쓰지 않음", DropsLateResult),
        ("꼬리 자세: 담은 뒤에 뼈가 움직여도 결과가 같음", PosesAreCopies),
        ("꼬리 한계: 정점 수가 다르거나 꼬리·몸 정점이 없는 모델을 알아냄", CannotMeasure),
        ("꼬리 거리: 한계 계산과 따로 잰 값이 서로 맞음", DirectAgrees),
        ("불러오기: 처음부터 뒤에서 계산해도 바로 계산한 값과 같음", FirstSolveInBackground),
        ("불러오기: 기다리는 동안 강아지를 버리면 늦은 결과를 쓰지 않음", DisposedWhileLoading),
        ("불러오기: 계산이 실패하면 조절 전 꼬리, 고른 값과 저장 파일은 그대로, 다시 놓으면 계산함", FailureKeepsChosen),
        ("불러오기: 숨긴 것만 다시 보임", VeilRestores),
        ("꼬리 한계 저장: 쓰는 중에 읽어도 저장된 칸을 모두 읽음", ReadsWhileSaving),
    };

    internal const float MinWag = 0.25f;
    private static readonly TailAdjust Curled = new(40f, 135f, 1f), Other = new(20f, 100f, 1f);

    // 스킨이 붙은 가짜 강아지와, 걷기 4자세 + 흔드는 idle 4자세
    internal sealed class TailRig : IDisposable
    {
        public readonly DogLegPartCheck.SkinRig Skin = new();
        private DogBoneMap Map => Skin.Rig.Map;

        public TailSurface Surface(int extraPoints = 0)
        {
            var points = Skin.Vertices().ToList();
            for (int i = 0; i < extraPoints; i++) points.Add(Vector3.zero);
            var tailBones = Array.ConvertAll(Skin.Skin.bones, b => Map.IsTail(b) ? 1f : 0f);
            return TailSurface.Build(new Renderer[] { Skin.Skin }, Map, Matrix4x4.identity, new TailSurface.Rest
            {
                Points = points,
                TailWeights = Skin.Skin.sharedMesh.boneWeights.Select(w => tailBones[w.boneIndex0] * w.weight0 + tailBones[w.boneIndex1] * w.weight1).ToList(),
                TailRoot = Map.Tail[0].position, Forward = Vector3.forward, FirstSegment = 0.03f, BodyLength = 0.4f,
            });
        }

        /// <param name="pose">애니메이션 위에 더 바꿀 자세</param>
        public DogPoseSet Poses(TailSurface surface, int walk = 4, int idle = 4, Action pose = null)
        {
            var poses = new DogPoseSet(Array.ConvertAll(surface.Skins, s => s.Bones), Map.Tail[0], Skin.Adjuster.Leg);
            for (int i = 0; i < walk; i++) { Skin.Rig.Walk.SampleAnimation(Skin.Rig.Go, 0.7f * i / 4f); pose?.Invoke(); poses.Add($"걷기 {i}", Matrix4x4.identity); }
            for (int i = 0; i < idle; i++) { Skin.Rig.Idle.SampleAnimation(Skin.Rig.Go, 1.2f * i / 4f); poses.Add($"idle {i}", Matrix4x4.identity, 1f, i * 0.3f); }
            Skin.Rig.Walk.SampleAnimation(Skin.Rig.Go, 0f);
            return poses;
        }

        public TailLimiter Limiter(TailSurface surface, DogPoseSet poses, float safeRatio = 0.06f, TailLimitCache cache = null,
            bool ready = true, Func<bool> fail = null, TailResultCache results = null)
        {
            var rest = Array.ConvertAll(Map.Tail, t => t.localRotation);
            var limiter = new TailLimiter(surface, poses, Skin.Adjuster.Tail, (index, time, angle) =>
                fail != null && fail() ? throw new InvalidOperationException("시험") : rest[index] * Quaternion.Euler(0f, angle * Mathf.Sin(time * 5f), 0f),
                60f, MinWag, safeRatio, cache, results);
            if (ready) limiter.Limit(TailAdjust.None, 1f);
            return limiter;
        }

        /// <summary>만들기만 하고 아직 아무것도 계산하지 않은 것 (불러온 직후)</summary>
        public TailLimiter Unsolved(Func<bool> fail = null, TailResultCache results = null)
        {
            var surface = Surface();
            return Limiter(surface, Poses(surface), ready: false, fail: fail, results: results);
        }

        public TailLimiter Limiter(TailLimitCache cache = null)
        {
            var surface = Surface();
            return Limiter(surface, Poses(surface), cache: cache);
        }

        public void Dispose() => Skin.Dispose();
    }

    internal static string Finish(TailLimiter limiter)
    {
        for (int i = 0; i < 1000 && limiter.IsSolving; i++)
        {
            if (limiter.TryFinish()) return null;
            Thread.Sleep(5);
        }
        return "5초 안에 계산이 끝나지 않음";
    }

    private static string DragAndRelease()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        using var direct = rig.Limiter();
        float wag = limiter.WagScale, ratio = limiter.Ratio;
        var exact = direct.Limit(Curled, 1f);
        if (exact.SameAs(Curled)) return "시험이 잘못됨: 한계에 걸리지 않음";
        if (wag == MinWag || direct.WagScale == MinWag) return $"시험이 잘못됨: 흔들기 폭이 처음부터 가장 작음 ({wag}, {direct.WagScale})";
        limiter.Preview(Curled, 1f, TailAdjust.None);
        if (limiter.WagScale != MinWag || limiter.Ratio != ratio) return $"끄는 중: 흔들기 {limiter.WagScale}, 거리 {limiter.Ratio}";
        if (!limiter.StartSolve(Curled, 1f) || !limiter.IsSolving) return "놓았는데 계산을 시작하지 않음";
        if (limiter.WagScale != MinWag) return "계산이 끝나기 전에 흔들기 폭이 바뀜";
        if (Finish(limiter) is { } error) return error;
        if (limiter.IsSolving || limiter.WagScale != direct.WagScale || limiter.Ratio != direct.Ratio) return $"끝난 뒤: 흔들기 {limiter.WagScale} (기대 {direct.WagScale}), 거리 {limiter.Ratio} (기대 {direct.Ratio})";
        return limiter.Limit(Curled, 1f).SameAs(exact) ? null : "끝난 뒤 값이 바로 계산한 값과 다름";
    }

    private static string DragBack()
    {
        using var rig = new TailRig();
        using var limiter = rig.Limiter();
        var value = limiter.Limit(Other, 1f);
        float wag = limiter.WagScale, ratio = limiter.Ratio;
        limiter.Preview(Curled, 1f, value);
        if (limiter.WagScale != MinWag) return "끄는 중인데 흔들기 폭이 가장 작지 않음";
        var back = limiter.Preview(Other, 1f, value);
        if (!back.SameAs(value) || limiter.WagScale != wag || limiter.Ratio != ratio) return "되돌렸는데 전 결과와 다름";
        return limiter.StartSolve(Other, 1f) || limiter.IsSolving ? "같은 값인데 다시 계산함" : null;
    }

    private static string DropsLateResult()
    {
        using var rig = new TailRig();
        var limiter = rig.Limiter();
        float ratio = limiter.Ratio;
        limiter.StartSolve(Curled, 1f);
        limiter.Preview(Other, 1f, TailAdjust.None);
        if (limiter.IsSolving) return "다시 끌었는데 계산 중으로 남음";
        Thread.Sleep(100);
        if (limiter.TryFinish() || limiter.WagScale != MinWag || limiter.Ratio != ratio) return "취소한 계산의 결과가 들어감";
        limiter.StartSolve(Other, 1f);
        limiter.Dispose();
        Thread.Sleep(100);
        return limiter.IsSolving || limiter.TryFinish() ? "버린 뒤에도 결과가 들어감" : null;
    }

    private static string PosesAreCopies()
    {
        using var rig = new TailRig();
        var surface = rig.Surface();
        using var expected = rig.Limiter(surface, rig.Poses(surface));
        var poses = rig.Poses(surface);
        var saved = Array.ConvertAll(rig.Skin.Rig.All, t => (t.localPosition, t.localRotation, t.localScale));
        foreach (var t in rig.Skin.Rig.All) { t.localPosition += Vector3.one; t.localScale *= 1.5f; }
        // 흔들기 함수는 뼈의 지금 회전을 읽으므로 회전은 그대로 둔다
        using var moved = rig.Limiter(surface, poses);
        for (int i = 0; i < saved.Length; i++) (rig.Skin.Rig.All[i].localPosition, rig.Skin.Rig.All[i].localRotation, rig.Skin.Rig.All[i].localScale) = saved[i];
        return !expected.Limit(Curled, 1f).SameAs(moved.Limit(Curled, 1f)) || expected.Ratio != moved.Ratio || expected.WagScale != moved.WagScale ? "뼈를 움직이자 결과가 달라짐" : null;
    }

    private static string CannotMeasure()
    {
        using var rig = new TailRig();
        if (rig.Surface() is not { TipCount: > 0, BodyCount: > 0 }) return "시험이 잘못됨: 정상 모델을 재지 못함";
        bool log = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // 일부러 내는 경고
        try { if (rig.Surface(extraPoints: 1) != null) return "정점 수가 다른데 만들어짐"; }
        finally { Debug.unityLogger.logEnabled = log; }

        var mesh = rig.Skin.Skin.sharedMesh;
        TailSurface AllOn(Transform bone)
        {
            int b = Array.IndexOf(rig.Skin.Skin.bones, bone);
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = b, weight0 = 1f }, mesh.vertexCount).ToArray();
            return rig.Surface();
        }
        var map = rig.Skin.Rig.Map;
        int tips = AllOn(map.Hips).TipCount, body = AllOn(map.Tail[1]).BodyCount;
        return tips != 0 ? $"꼬리 정점이 {tips}개" : body != 0 ? $"몸 정점이 {body}개" : null;
    }

    private static string DirectAgrees()
    {
        using var rig = new TailRig();
        var surface = rig.Surface();
        rig.Skin.Rig.Walk.SampleAnimation(rig.Skin.Rig.Go, 0f);
        using var limiter = rig.Limiter(surface, rig.Poses(surface, walk: 1, idle: 0), 0.2f);
        float direct = limiter.MeasureDirect(rig.Skin.Vertices().ToList(), 1f);
        return float.IsInfinity(limiter.Ratio) ? "시험이 잘못됨: 안전 거리보다 멂" : Near("거리 / 몸 길이", direct, limiter.Ratio, 1e-5f);
    }

    private static string FirstSolveInBackground()
    {
        using var rig = new TailRig();
        using var direct = rig.Limiter();
        foreach (float leg in new[] { 1f, 0.8f, 1.2f })
            foreach (var v in new[] { TailAdjust.None, Other, Curled })
            {
                using var limiter = rig.Unsolved();
                if (!limiter.Preview(v, leg, TailAdjust.None).SameAs(TailAdjust.None)) return "계산하기 전인데 모양이 바뀜";
                if (!limiter.StartSolve(v, leg)) return "계산을 시작하지 않음";
                if (!limiter.Solving.Wait(5000)) return "5초 안에 끝나지 않음";
                if (!limiter.TryFinish()) return "끝났는데 결과를 넣지 않음";
                var expected = direct.Limit(v, leg);
                if (!limiter.Limit(v, leg).SameAs(expected) || limiter.WagScale != direct.WagScale || limiter.Ratio != direct.Ratio || limiter.LegTooClose != direct.LegTooClose)
                    return $"다리 {leg}, 들기 {v.Lift} 말림 {v.Curl}: 바로 계산한 값과 다름";
            }
        return null;
    }

    private static string DisposedWhileLoading()
    {
        using var rig = new TailRig();
        foreach (int wait in new[] { 0, 1, 5, 20 })
        {
            var limiter = rig.Unsolved();
            limiter.StartSolve(Curled, 1.2f);
            var solving = limiter.Solving;
            Thread.Sleep(wait);
            limiter.Dispose();
            if (!solving.Wait(5000)) return "버렸는데 기다리는 쪽이 끝나지 않음";
            if (limiter.IsSolving || limiter.TryFinish() || !float.IsNaN(limiter.Ratio)) return "버린 뒤에 결과가 들어감";
        }
        return null;
    }

    private static string FailureKeepsChosen()
    {
        string dir = Path.Combine("Temp", "TailLimiterCheck"), model = Path.Combine(dir, "fail.glb");
        Directory.CreateDirectory(dir);
        File.WriteAllText(model, "model");
        using var rig = new TailRig();
        using var direct = rig.Limiter();
        int fail = 1, calls = 0;
        using var limiter = rig.Unsolved(() => { Interlocked.Increment(ref calls); return Volatile.Read(ref fail) == 1; });
        var adjuster = rig.Skin.Adjuster;
        adjuster.Limiter = v => limiter.Limit(v.Tail, v.LegRatio);
        var chosen = new DogBodyAdjust { Tail = Curled, LegRatio = 1.2f, HeadSize = 1.1f };
        string path = DogBodyAdjustStore.Save(model, chosen), before = File.ReadAllText(path);
        bool log = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // 일부러 내는 오류
        try
        {
            // 불러올 때와 같은 순서
            limiter.StartSolve(Curled, 1.2f);
            if (Finish(limiter) is { } error) return error;
            int after = calls;
            adjuster.SetValues(DogBodyAdjustStore.Load(model));
            adjuster.MarkSaved();
            if (!adjuster.Effective.Tail.SameAs(TailAdjust.None) || limiter.WagScale != MinWag || !float.IsNaN(limiter.Ratio)) return "실패했는데 조절 전 꼬리가 아님";
            if (adjuster.Effective.LegRatio != 1.2f || adjuster.Effective.HeadSize != 1.1f) return "꼬리 말고 다른 부위까지 되돌림";
            if (calls != after) return "화면 쪽에서 다시 계산함";
            limiter.Warm(Curled, 1.2f);
            if (calls != after) return "실패한 계산을 되풀이함";
            if (!adjuster.Values.SameAs(chosen) || adjuster.HasUnsavedChanges) return "고른 값이 바뀜";
            if (File.ReadAllText(path) != before) return "저장 파일이 바뀜";
            DogBodyAdjustStore.Save(model, adjuster.Values);   // 이 상태에서 저장을 눌러도
            if (File.ReadAllText(path) != before) return "저장을 누르자 고른 값 대신 보이는 값이 저장됨";
            Volatile.Write(ref fail, 0);
            if (!limiter.StartSolve(Curled, 1.2f)) return "다시 놓았는데 계산하지 않음";
            if (Finish(limiter) is { } late) return late;
            adjuster.SetValues(adjuster.Values);
            return adjuster.Effective.Tail.SameAs(direct.Limit(Curled, 1.2f)) && limiter.WagScale == direct.WagScale ? null : "다시 계산한 값이 다름";
        }
        finally { Debug.unityLogger.logEnabled = log; }
    }

    private static string VeilRestores()
    {
        var root = new GameObject("veil");
        try
        {
            var a = new GameObject("a").AddComponent<MeshRenderer>();
            var b = new GameObject("b").AddComponent<LineRenderer>();
            a.transform.SetParent(root.transform);
            b.transform.SetParent(a.transform);
            a.forceRenderingOff = true;
            var veil = new ModelVeil();
            veil.Hide(root.transform);
            veil.Hide(root.transform);
            if (!b.forceRenderingOff) return "숨기지 않음";
            veil.Show();
            return b.forceRenderingOff ? "다시 보이지 않음" : !a.forceRenderingOff ? "원래 숨긴 것까지 보임" : null;
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static string ReadsWhileSaving()
    {
        string dir = Path.Combine("Temp", "TailLimiterCheck"), model = Path.Combine(dir, "dog.glb");
        Directory.CreateDirectory(dir);
        File.WriteAllText(model, "model");
        var cells = Enumerable.Range(-4, 17).ToDictionary(i => (i, 10), i => new TailAdjust(i * 5f, 100f, 1f));
        var writer = new TailLimitCache(model, "check");
        bool log = Debug.unityLogger.logEnabled;
        Debug.unityLogger.logEnabled = false;   // 읽을 때마다 나는 로그
        try
        {
            writer.Load();   // 모델을 읽어야 저장할 수 있다
            writer.Save(cells);
            var saving = Task.Run(() => { for (int i = 0; i < 100; i++) writer.Save(cells); });
            int reads = 0, bad = 0;
            do
            {
                reads++;
                if (new TailLimitCache(model, "check").Load().Count != cells.Count) bad++;
            } while (!saving.IsCompleted);
            saving.Wait();
            return bad > 0 ? $"{reads}번 중 {bad}번 저장된 칸을 읽지 못함" : null;
        }
        finally { Debug.unityLogger.logEnabled = log; }
    }
}
