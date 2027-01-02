// 시간 재기(DogTimingLog) 점검. DogBodyAdjusterCheck가 함께 돌린다 (메뉴 Tools/Dog/부위 조절 점검, 배치도 같음).
using System;
using System.Collections.Generic;
using static DogTimingLog;

public static class DogTimingCheck
{
    internal static readonly (string name, Func<string> body)[] Checks =
    {
        ("시간 재기: 불러오기를 계산한 것과 저장된 결과로 나눠 적음", Loads),
        ("시간 재기: 끄는 동안의 간격과 놓은 뒤 계산을 따로 적음", DragAndRelease),
        ("시간 재기: 계산이 끝나기 전에 다시 끌거나 불러오지 못하면 적지 않음", SkipsUnfinished),
        ("시간 재기: 평소 프레임은 그대로인 동안 한 번만 적음", UsualOnce),
    };

    private sealed class Run
    {
        public readonly DogTimingLog Log = new();
        public readonly List<string> Lines = new();
        public State S = new() { Model = "dog", Loaded = true, Visible = true, Limited = true, Shown = TailAdjust.None, Leg = 1f, ShoulderCm = 35.4f, Threads = 2 };
        private double now = 1000;

        public void Frames(int count, double ms = 30)
        {
            for (int i = 0; i < count; i++)
            {
                now += ms;
                if (Log.Tick(now, ms, S) is { } line) Lines.Add(line);
            }
        }

        public string Expect(params string[] parts)
        {
            if (Lines.Count != 1) return $"{Lines.Count}줄이 나옴 (기대 1): {string.Join(" // ", Lines)}";
            foreach (var p in parts) if (!Lines[0].Contains(p)) return $"\"{p}\"가 없음: {Lines[0]}";
            Lines.Clear();
            return null;
        }
    }

    private static string Loads()
    {
        var r = new Run();
        r.Frames(5);
        r.S.Loading = true; r.Frames(10);                                       // 읽는 동안 앞 강아지가 보임: 300ms
        r.S.Loaded = false; r.Frames(1, 200); r.S.Solving = r.S.Building = true; r.Frames(4);
        r.S.Building = false; r.Frames(6);
        (r.S.Loading, r.S.Loaded, r.S.Solving) = (false, true, false); r.Frames(1); r.Frames(1, 90); r.Frames(5);
        if (r.Expect("load dog leg 1.00 threads 2 | 830ms, no dog 330ms (body 150 + solve 180), shoulder 35.4cm", "/200ms, over 50ms: 2") is { } e) return e;
        r.S.Loading = true; r.S.Loaded = false; r.Frames(5); (r.S.Loading, r.S.Loaded) = (false, true); r.Frames(6);
        return r.Expect("load dog", "(saved result)");
    }

    private static string DragAndRelease()
    {
        var r = new Run();
        r.Frames(3);
        r.S.Dragging = r.S.Checking = true; r.Frames(4);                         // 첫 모양까지 몸을 기다림
        for (int i = 1; i <= 5; i++) { r.S.Shown = new TailAdjust(i, 0f, 1f); r.Frames(2); }
        r.S.Checking = false; r.Frames(20);                                     // 손을 멈춤: 간격에 넣지 않는다
        (r.S.Dragging, r.S.Solving) = (false, true); r.Frames(5);
        if (r.Expect("drag dog", "shapes 5, first 150ms, gap 60 (max 60)ms") is { } e) return e;
        r.S.Solving = false; r.Frames(1); r.Frames(1, 120); r.Frames(5);
        if (r.Expect("release dog", "180ms (body 0 + solve 180)", "/120ms, over 50ms: 1") is { } f) return f;
        r.S.Dragging = true; r.Frames(2); r.S.Dragging = false; r.Frames(10);   // 버튼
        return r.Lines.Count == 0 ? null : "짧은 끌기를 적음: " + r.Lines[0];
    }

    private static string SkipsUnfinished()
    {
        var r = new Run();
        r.S.Solving = true; r.Frames(5);
        (r.S.Solving, r.S.Dragging) = (false, true); r.Frames(1);
        if (r.Lines.Count > 0) return "버린 계산을 적음: " + r.Lines[0];
        r.S.Dragging = false; r.Frames(10);
        (r.S.Loading, r.S.Loaded) = (true, false); r.Frames(10);
        r.S.Loading = false; r.Frames(10);
        return r.Lines.Count == 0 ? null : "불러오지 못했는데 적음: " + r.Lines[0];
    }

    private static string UsualOnce()
    {
        var r = new Run();
        r.S.Visible = false; r.Frames(500);
        if (r.Lines.Count > 0) return "강아지가 안 보이는데 적음";
        r.S.Visible = true; r.Frames(800);
        if (r.Expect("usual dog leg 1.00 threads 2 | 10s | frame 30/30/30ms, over 50ms: 0") is { } e) return e;
        r.S.Threads = 4; r.Frames(800);
        return r.Expect("usual dog leg 1.00 threads 4");
    }
}
