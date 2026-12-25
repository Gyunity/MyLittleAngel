// 27일차: 정점당 뼈 2개와 4개의 프레임 시간 비교 (Development Build 폰 확인용). DogAdjustPanel의 버튼으로 시작한다.
// 2-4-4-2 순서로 재서 폰이 데워지며 느려지는 영향을 양쪽에 고르게 나눈다.
// AR은 카메라 속도(보통 30fps)에 맞춰 기다리므로 전체 프레임 시간은 같게 나올 수 있다. CPU(기다림 제외)와 GPU 시간을 본다.
// 결과: 화면과 logcat의 [FrameTest]. FrameTimingManager는 Development Build에서 항상 켜져 있다 (에디터에서는 값이 없을 수 있음).
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class DogFrameTest : MonoBehaviour
{
    const float SettleSeconds = 2f, MeasureSeconds = 8f;
    static readonly SkinWeights[] Order = { SkinWeights.TwoBones, SkinWeights.FourBones, SkinWeights.FourBones, SkinWeights.TwoBones };

    public bool Running { get; private set; }
    public string Status { get; private set; } = "";
    SkinWeights original;

    sealed class Samples
    {
        public readonly List<double> Frame = new(), Main = new(), Render = new(), Gpu = new();
    }

    public void Begin()
    {
        if (!Running) StartCoroutine(Run());
    }

    void OnDisable()
    {
        if (Running) QualitySettings.skinWeights = original;
        Running = false;
    }

    IEnumerator Run()
    {
        Running = true;
        original = QualitySettings.skinWeights;
        var two = new Samples();
        var four = new Samples();
        var timing = new FrameTiming[1];
        for (int i = 0; i < Order.Length; i++)
        {
            QualitySettings.skinWeights = Order[i];
            var to = Order[i] == SkinWeights.TwoBones ? two : four;
            Status = $"Testing {i + 1}/{Order.Length} ({(int)Order[i]} bones)... keep the dog on screen";
            yield return new WaitForSecondsRealtime(SettleSeconds);
            for (float end = Time.realtimeSinceStartup + MeasureSeconds; Time.realtimeSinceStartup < end;)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                to.Frame.Add(Time.unscaledDeltaTime * 1000.0);
                if (FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                Add(to.Main, timing[0].cpuMainThreadFrameTime - timing[0].cpuMainThreadPresentWaitTime);
                Add(to.Render, timing[0].cpuRenderThreadFrameTime);
                Add(to.Gpu, timing[0].gpuFrameTime);
            }
        }
        QualitySettings.skinWeights = original;
        string Table(bool p95) =>
            Line("Frame", two.Frame, four.Frame, p95) + Line("CPU main", two.Main, four.Main, p95) +
            Line("CPU render", two.Render, four.Render, p95) + Line("GPU", two.Gpu, four.Gpu, p95);
        Status = "Median ms, 2 -> 4 bones\n" + Table(false);   // 화면은 한 줄씩, p95는 로그에만
        Running = false;
        Debug.Log($"[FrameTest] {SystemInfo.deviceModel}, {SystemInfo.graphicsDeviceType}, {Screen.width}x{Screen.height}, 표본 {two.Frame.Count}/{four.Frame.Count}프레임\nms, 중앙값 (p95), 뼈 2개 -> 4개\n{Table(true)}");
    }

    // 기기가 재지 못한 값은 0으로 온다
    static void Add(List<double> list, double ms) { if (ms > 0.0) list.Add(ms); }

    static string Line(string name, List<double> a, List<double> b, bool p95)
    {
        if (a.Count == 0 || b.Count == 0) return $"{name}: not available\n";
        a.Sort();
        b.Sort();
        double At(List<double> l, float p) => l[Mathf.RoundToInt((l.Count - 1) * p)];
        string Show(List<double> l) => p95 ? $"{At(l, 0.5f):0.00} ({At(l, 0.95f):0.00})" : $"{At(l, 0.5f):0.00}";
        return $"{name}: {Show(a)} -> {Show(b)}  {At(b, 0.5f) - At(a, 0.5f):+0.00;-0.00;0.00}\n";
    }
}
