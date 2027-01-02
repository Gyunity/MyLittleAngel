// 폰에서 시간 재기 (Docs/leg-head-plan.md 3-3). 불러오기, 끌기, 놓은 뒤 계산, 평소 프레임을 logcat에 [DogTiming] 한 줄씩 남긴다.
// 에디터와 Development Build에만 들어간다: 이 파일 전체가 출시 빌드에서는 컴파일되지 않는다.
// 로더의 상태를 읽기만 하므로 꼬리 값과 저장 파일에 영향이 없다. DogAdjustPanel이 붙이고 그린다.
// 글은 영어로 쓴다 (디버그 패널 글꼴, 윈도우 콘솔에서 logcat의 한글이 깨짐).
#pragma warning disable UAC0009   // DEVELOPMENT_BUILD는 Unity 6.8에서 없어진다. 그때는 이 파일이 에디터에서만 돈다 (출시 빌드에는 여전히 안 들어감)
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public sealed class DogTiming : MonoBehaviour
{
    private GlbRuntimeLoader loader;
    private readonly DogTimingLog log = new();
    private string path, model = "";

    public void Bind(GlbRuntimeLoader dog) => loader = dog;

    // 앱을 내렸다 올린 시간은 재지 않는다
    private void OnApplicationPause(bool paused) => log.Reset();

    private void LateUpdate()
    {
        if (loader == null) return;
        var adjuster = loader.Adjuster;
        if (path != loader.LoadedPath) model = NameOf(path = loader.LoadedPath);
        var line = log.Tick(Time.realtimeSinceStartupAsDouble * 1000.0, Time.unscaledDeltaTime * 1000.0, new DogTimingLog.State
        {
            Model = model, Loading = loader.IsLoading, Loaded = loader.IsLoaded, Visible = loader.isActiveAndEnabled,
            Solving = loader.IsAdjustPending, Building = loader.IsTailBuilding, Dragging = loader.IsTailDragging, Checking = loader.IsTailChecking,
            Limited = !float.IsNaN(loader.TailClearanceRatio), Shown = adjuster != null ? adjuster.Effective.Tail : TailAdjust.None,
            Leg = adjuster != null ? adjuster.Effective.LegRatio : 1f, ShoulderCm = loader.ShoulderHeightCm, Threads = TailLimitSolver.BackgroundThreads,
        });
        if (line != null) Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", "[DogTiming] " + line);
    }

    /// <summary>패널에 그리는 스레드 스위치와 마지막 결과</summary>
    public void DrawContents()
    {
        int test = TailLimitSolver.TestThreads;
        if (GUILayout.Button($"Tail threads: {TailLimitSolver.BackgroundThreads}{(test == 0 ? " (default)" : "")}", GUILayout.Height(28f)))
            TailLimitSolver.TestThreads = test == 0 && TailLimitSolver.BackgroundThreads != 2 ? 2 : test == 4 ? 0 : 4;   // 폰: 2 ↔ 4, PC: 기본 → 2 → 4
        GUILayout.Label(log.Last);
    }

    // job 폴더의 모델은 파일 이름이 모두 model.glb라 폴더 이름의 끝(8a10)을 쓴다
    private static string NameOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var name = Path.GetFileNameWithoutExtension(path);
        if (name != "model") return name;
        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        return folder.Substring(folder.LastIndexOf('-') + 1);
    }
}

/// <summary>매 프레임의 상태를 받아 동작(불러오기, 끌기, 놓은 뒤 계산, 평소) 하나가 끝날 때마다 한 줄을 만든다. 시간은 모두 ms이고 프레임 하나만큼 어긋날 수 있다</summary>
public sealed class DogTimingLog
{
    public struct State
    {
        public string Model;
        public bool Loading, Loaded, Visible;
        public bool Solving, Building;      // 놓은 뒤나 불러올 때의 정확한 계산 / 그중 몸 만들기
        public bool Dragging, Checking;     // 끄는 중 / 고른 모양을 확인하는 중 (보이는 꼬리가 늦음)
        public bool Limited;                // 꼬리 한계를 잴 수 있는 모델
        public TailAdjust Shown;
        public float Leg, ShoulderCm;
        public int Threads;
    }

    private enum Kind { None, Load, Drag, Release }

    private const int AfterFrames = 3;            // 끝난 직후의 멈춤(결과 적용, 그림자)까지 넣는다
    private const double ShortDrag = 200, UsualMs = 10000, Hitch = 50;

    private Kind kind;
    private int after;                            // 0보다 크면 끝났고 뒤따르는 프레임만 더 본다
    private double start, end, gone, solveAt, builtAt;
    private bool solved;
    private readonly List<double> frames = new(), gaps = new(), usual = new();
    private int shapes;
    private double first, waitFrom, usualTotal;
    private TailAdjust shown;
    private State info;
    private string usualFor;

    /// <summary>패널에 보일 마지막 결과 (두 줄)</summary>
    public string Last { get; private set; } = "no timing yet";

    public void Reset()
    {
        kind = Kind.None;
        ClearUsual();
    }

    /// <param name="now">지금 시각</param>
    /// <param name="frame">바로 앞 프레임이 걸린 시간</param>
    /// <returns>끝난 동작이 있으면 로그 한 줄, 없으면 null</returns>
    public string Tick(double now, double frame, in State s)
    {
        var next = s.Loading ? Kind.Load : !s.Loaded ? Kind.None : s.Solving ? Kind.Release : s.Dragging ? Kind.Drag : Kind.None;
        string line = null;
        if (kind != Kind.None)
        {
            frames.Add(frame);
            if (after == 0 && next == kind) Follow(now, frame, s);
            else if (after == 0)
            {
                end = now;
                // 불러오지 못했거나, 계산이 끝나기 전에 다시 끌었으면 잰 것이 아니다
                if ((kind == Kind.Load && !s.Loaded) || (kind == Kind.Release && next == Kind.Drag)) kind = Kind.None;
                else if (kind != Kind.Release || next != Kind.Load) { info = s; after = AfterFrames; }
                else kind = Kind.None;
            }
            else after--;
            if (kind != Kind.None && after > 0 && next != Kind.None) after = -1;   // 바로 다음 동작이 시작됨
            if (kind != Kind.None && (after == -1 || (after == 1))) { line = Finish(); kind = Kind.None; }
        }
        if (kind == Kind.None && next != Kind.None) Begin(next, now, frame, s);
        return Usual(now, frame, s, next == Kind.None && kind == Kind.None) ?? line;
    }

    private void Begin(Kind next, double now, double frame, in State s)
    {
        kind = next;
        after = 0;
        start = now - frame;                      // 지난번에 볼 때는 아직 시작하지 않았다
        end = now;
        gone = s.Loaded ? double.NaN : start;
        solved = false;
        first = waitFrom = double.NaN;
        frames.Clear();
        gaps.Clear();
        shapes = 0;
        if (next == Kind.Load) usualFor = null;   // 다시 불러오면 평소 프레임도 다시 잰다 (폰이 데워진 뒤와 비교)
        shown = s.Shown;
        Follow(now, frame, s);
    }

    private void Follow(double now, double frame, in State s)
    {
        info = s;
        if (!s.Loaded && double.IsNaN(gone)) gone = now;
        if (s.Solving)
        {
            if (!solved) { solved = true; solveAt = now - frame; builtAt = s.Building ? double.NaN : solveAt; }
            if (!s.Building && double.IsNaN(builtAt)) builtAt = now;
        }
        if (kind != Kind.Drag) return;
        if (!s.Shown.SameAs(shown))
        {
            shown = s.Shown;
            if (shapes++ == 0) first = now - start;     // 몸을 기다린 시간이 들어가므로 간격과 나눈다
            else if (!double.IsNaN(waitFrom)) gaps.Add(now - waitFrom);
            waitFrom = s.Checking ? now : double.NaN;
        }
        else if (s.Checking && double.IsNaN(waitFrom)) waitFrom = now - frame;
        else if (!s.Checking) waitFrom = double.NaN;
    }

    private string Finish()
    {
        string what = kind.ToString().ToLowerInvariant(), result;
        if (kind == Kind.Drag)
        {
            if (end - start < ShortDrag) return null;   // 버튼으로 한 번에 바꾼 것
            result = $"{Ms(end - start)}ms, shapes {shapes}" + (shapes > 0 ? $", first {Ms(first)}ms" : "") + (gaps.Count > 0 ? $", gap {Ms(At(gaps, 0.5f))} (max {Ms(At(gaps, 1f))})ms" : "");
        }
        else
        {
            if (solved && double.IsNaN(builtAt)) builtAt = end;
            string calc = solved ? $"body {Ms(builtAt - solveAt)} + solve {Ms(end - builtAt)}" : info.Limited ? "saved result" : "no tail limit";
            result = kind == Kind.Load ? $"{Ms(end - start)}ms, no dog {Ms(end - gone)}ms ({calc}), shoulder {F(info.ShoulderCm, "0.0")}cm" : $"{Ms(end - start)}ms ({calc})";
        }
        return Line(what, result, frames);
    }

    // 아무것도 하지 않는 10초. 강아지, 다리, 스레드가 그대로면 한 번만
    private string Usual(double now, double frame, in State s, bool quiet)
    {
        if (!quiet || !s.Loaded || !s.Visible) { ClearUsual(); return null; }
        string key = $"{s.Model} {s.Leg} {s.Threads}";
        if (key == usualFor) return null;
        usual.Add(frame);
        if ((usualTotal += frame) < UsualMs) return null;
        usualFor = key;
        info = s;
        var line = Line("usual", "10s", usual);
        ClearUsual();
        return line;
    }

    private void ClearUsual()
    {
        usual.Clear();
        usualTotal = 0;
    }

    private string Line(string what, string result, List<double> list)
    {
        int slow = list.FindAll(f => f > Hitch).Count;
        string stats = $"frame {Ms(At(list, 0.5f))}/{Ms(At(list, 0.95f))}/{Ms(At(list, 1f))}ms, over {Hitch:0}ms: {slow}";   // 중앙값/p95/가장 긴 것
        Last = $"{what} {result}\n{stats}";
        return $"{what} {info.Model} leg {F(info.Leg, "0.00")} threads {info.Threads} | {result} | {stats}";
    }

    private static double At(List<double> list, float p)
    {
        list.Sort();
        return list[Mathf.RoundToInt((list.Count - 1) * p)];
    }

    private static string Ms(double v) => v.ToString("0", CultureInfo.InvariantCulture);
    private static string F(float v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
}
#endif
