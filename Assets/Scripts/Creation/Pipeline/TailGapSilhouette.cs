// 12/23: 옆모습 윤곽으로 꼬리-몸 틈을 재서 꼬리가 몸에 닿았는지 봄 (AI 호출 없음, 무료). Docs/day6-plan.md "꼬리-몸 틈 코드 검사".
// 왜: 저장된 옆모습 43장에서 AI(tc-v1, tc-v4, tc-v5)보다 정답과 더 맞음 (43/43). 단, 규칙을 만들 때 모두 본 이미지라 처음 보는 이미지로는 아직 확인 안 됨.
// 재는 것 세 가지, 하나라도 걸리면 닿음:
//   1) 좁은 구간: 엉덩이 끝에서 머리 쪽으로 세로줄마다 꼬리와 등 사이 틈을 잼. 뿌리 뒤에서 틈이 GapLimit보다 좁은 줄의 합 ÷ 몸 길이
//   2) 뿌리 붙음: 뿌리에서 이어서 붙어 있는 길이가 길고, 꼬리 전체의 대부분인 경우 (등에 통째로 얹힌 꼬리)
//   3) 처짐: 엉덩이 밖으로 늘어진 꼬리가 몸 옆면과 붙어 내려가는 높이 ÷ 몸 높이
// 약점: 옆으로 휜 꼬리(옆모습에서는 겹쳐 보임), 처짐은 닿음 예시가 1장뿐, 흰 털 강아지는 막힌 틈에 남은 흰 배경을 털과 구분 못 함.
// 여기는 계산만 (Unity 없이도 돌아감). 파일 읽기와 옆모습 찾기는 TailGapMeter.cs. 엉덩이 끝·머리 쪽·몸 길이는 TailBaseSilhouette의 값을 씀.
using System;
using System.Collections.Generic;

namespace MyLittleAngel.Creation.Pipeline
{
    public static class TailGapSilhouette
    {
        // ---------- 판정 기준값 (12/23 사용자 결정) ----------
        /// <summary>틈 폭이 몸 높이의 이만큼(%)보다 좁으면 그 세로줄은 붙은 것으로 봄 (최소 1px)</summary>
        public const float GapLimit = 1f;
        /// <summary>뿌리 뒤에서 다시 좁아진 구간이 몸 길이의 이만큼(%) 이상이면 닿음. 안 닿음 세트 최대 0.6%, 닿음 세트 최소 1.8%</summary>
        public const float NarrowLimit = 1f;
        /// <summary>처진 꼬리가 몸 옆면과 붙어 내려간 높이가 몸 높이의 이만큼(%) 이상이면 닿음. 닿음 예시 1장 34%, 안 닿음 8%</summary>
        public const float HangLimit = 25f;
        /// <summary>뿌리에서 이어 붙은 길이가 몸 길이의 RootLimit% 이상이고 꼬리 길이의 RootShareLimit% 이상이면 닿음.
        /// 닿음 세트의 꼬리 길이 비율 최소 74%, 안 닿음 세트 최대 48% (b907/fix, 뿌리 32%)</summary>
        public const float RootLimit = 20f, RootShareLimit = 60f;

        // ---------- 재는 방법 ----------
        /// <summary>꼬리를 찾는 범위: 엉덩이 끝에서 몸 길이의 이만큼(%)까지 (더 가면 목·머리)</summary>
        const int TailTo = 65;
        /// <summary>몸 높이의 이만큼(%) 위에서 시작하는 덩어리만 꼬리·등으로 봄 (아래는 배·다리)</summary>
        const int UpperBody = 55;
        /// <summary>등선보다 몸 높이의 이만큼(%) 이상 솟아야 꼬리로 봄</summary>
        const float RisePercent = 4f;
        /// <summary>세로줄에서 몸 높이의 이만큼(%)보다 얇은 덩어리는 털 한 올로 보고 뺌 (최소 2px)</summary>
        const float HairPercent = 0.6f;

        // 처짐
        /// <summary>처진 꼬리를 찾는 높이: 위에서 HangFrom%부터 바닥 위 HangFloor%까지. 바닥 위 LegFloor% 아래까지 이어지면 다리</summary>
        const int HangFrom = 25, HangFloor = 10, LegFloor = 8;
        /// <summary>몸에서 갈라진 뒤 이만큼(% 몸 높이)은 늘어져야 꼬리 (털 뭉치 제외), 붙은 높이가 이만큼을 넘으면 다리로 봄</summary>
        const float HangMinLength = 15f, HangMaxAttach = 45f;

        // 막힌 틈에 남은 배경: 꼬리와 등으로 둘러싸인 곳은 투명해지지 않고 흰색·회색으로 남기도 함
        const int PaleChroma = 9, PaleMin = 140;
        /// <summary>털 자체가 이만큼(%) 이상 희거나 회색이면 배경과 구분이 안 되므로 남은 배경을 지우지 않음</summary>
        const float PaleFurPercent = 10f;
        const int GrowTimes = 3, GrowChroma = 20, GrowMin = 195;

        public struct Result
        {
            /// <summary>뿌리 뒤에서 다시 좁아진 구간 ÷ 몸 길이 (%)</summary>
            public float Narrow;
            /// <summary>뿌리에서 이어 붙은 길이 ÷ 몸 길이 (%), ÷ 꼬리 길이 (%)</summary>
            public float Root, RootShare;
            /// <summary>처진 꼬리가 몸 옆면과 붙은 높이 ÷ 몸 높이 (%). null이면 처진 꼬리 없음</summary>
            public float? Hang;
            /// <summary>뿌리 뒤에서 가장 좁은 틈 (px). null이면 뿌리 뒤에 등 위로 온 꼬리가 없음</summary>
            public int? MinGapPx;
            /// <summary>이 이미지에서 GapLimit에 해당하는 폭 (px)</summary>
            public float GapLimitPx;

            public bool Touching => IsTouching(Narrow, Root, RootShare, Hang);

            public override string ToString() => Describe(Narrow, Root, RootShare, Hang, MinGapPx, GapLimitPx);
        }

        public static bool IsTouching(float narrow, float root, float rootShare, float? hang) =>
            narrow >= NarrowLimit || IsRootStuck(root, rootShare) || hang >= HangLimit;

        static bool IsRootStuck(float root, float rootShare) => root >= RootLimit && rootShare >= RootShareLimit;

        /// <summary>측정값 한 줄 (시험 창·로그·막힌 이유 공통). 기준에 걸린 값에는 ★</summary>
        public static string Describe(float narrow, float root, float rootShare, float? hang, int? minGapPx, float gapLimitPx) =>
            $"좁은 구간 {narrow:0.0#}%{(narrow >= NarrowLimit ? "★" : "")}, " +
            $"가장 좁은 틈 {(minGapPx is { } g ? g + "px" : "-")}(기준 {gapLimitPx:0.0}px), " +
            $"뿌리 {root:0}%·꼬리의 {rootShare:0}%{(IsRootStuck(root, rootShare) ? "★" : "")}, " +
            $"처짐 {(hang is { } d ? $"{d:0.0}%{(d >= HangLimit ? "★" : "")}" : "없음")}";

        /// <param name="rgba">픽셀마다 R,G,B,A 4바이트, 맨 윗줄부터</param>
        /// <param name="why">false일 때 못 잰 이유</param>
        public static bool TryMeasure(byte[] rgba, int w, int h, out Result r, out string why)
        {
            r = default;
            if (!TailBaseSilhouette.TryMeasure(rgba, w, h, out var body, out why)) return false;

            var on = TailBaseSilhouette.Mask(rgba, w, h, out _);
            TailBaseSilhouette.Bounds(on, w, h, out int top, out int bottom);
            var s = new Side
            {
                W = w, H = h, On = on, Top = top, Bottom = bottom, Height = bottom - top,
                Rump = body.RumpX, Dir = body.HeadRight ? 1 : -1, Length = Math.Abs(body.ChestX - body.RumpX),
            };
            ClearLeftoverBackground(rgba, s);

            // 등선: 등이 가장 낮은 세로줄의 윗선. 그 줄 위로도 꼬리가 지나가면 꼬리 아래 덩어리가 등
            var runs = s.Runs(Math.Abs(body.SaddleX - body.RumpX), 1, h);
            if (runs.Count == 0) { why = "등 윤곽이 끊김"; return false; }
            int back = runs.Count > 1 && runs[0].to < top + s.Height * 0.5 ? runs[1].from : runs[0].from;

            MeasureGaps(s, back, ref r);
            r.Hang = MeasureHang(s);
            why = null;
            return true;
        }

        sealed class Side
        {
            public int W, H, Top, Bottom, Height, Length, Rump, Dir;
            public bool[] On;

            /// <summary>엉덩이 끝에서 머리 쪽으로 k번째 세로줄의 x (음수면 엉덩이 밖)</summary>
            public int X(int k) => Rump + Dir * k;

            /// <summary>k번째 세로줄의 강아지 덩어리 (위에서부터). minRun보다 얇은 것과 below 아래에서 시작하는 것은 뺌</summary>
            public List<(int from, int to)> Runs(int k, int minRun, int below)
            {
                var list = new List<(int, int)>();
                int x = X(k);
                if (x < 0 || x >= W) return list;
                int start = -1;
                for (int y = 0; y <= H; y++)
                {
                    bool v = y < H && On[y * W + x];
                    if (v && start < 0) start = y;
                    if (v || start < 0) continue;
                    if (start >= below) break;
                    if (y - start >= minRun) list.Add((start, y - 1));
                    start = -1;
                }
                return list;
            }
        }

        /// <summary>좁은 구간·뿌리 붙음·가장 좁은 틈</summary>
        static void MeasureGaps(Side s, int back, ref Result r)
        {
            int below = s.Top + s.Height * UpperBody / 100;
            int minRun = Math.Max(2, (int)Math.Round(s.Height * HairPercent / 100.0));
            int end = s.Length * TailTo / 100;

            // 세로줄마다 꼬리와 몸 사이 틈 (px). -1: 등선 위로 솟은 것이 없음, 0: 붙음
            var gaps = new int[end + 1];
            for (int k = 0; k <= end; k++)
            {
                gaps[k] = -1;
                var runs = s.Runs(k, minRun, below);
                if (runs.Count == 0 || back - runs[0].from < s.Height * RisePercent / 100.0) continue;
                // 여러 덩어리면 몸(마지막)과 그 바로 위 사이만 봄: 꼬리 윗면에 삐친 털과의 사이를 틈으로 재지 않게
                gaps[k] = runs.Count == 1 ? 0 : runs[runs.Count - 1].from - runs[runs.Count - 2].to - 1;
            }

            // 꼬리 끝: 엉덩이 끝에서 시작해 솟은 줄이 끊길 때까지
            int tip = -1, hole = 0;
            for (int k = 0; k <= end; k++)
            {
                if (gaps[k] >= 0) { tip = k; hole = 0; }
                else if (tip < 0 ? k > s.Length / 10 : ++hole > s.Length / 40) break;
            }
            // 엉덩이 밖으로 나간 길이
            int outside = 0;
            for (int k = -1; s.X(k) >= 0 && s.X(k) < s.W; k--)
                if (s.Runs(k, minRun, below).Count > 0) outside = -k;

            double limit = Math.Max(1.0, s.Height * GapLimit / 100.0);
            r.GapLimitPx = (float)limit;
            bool Near(int k) => gaps[k] >= 0 && gaps[k] < limit;
            int least = Math.Max(3, s.Length / 100); // 이보다 짧게 붙거나 끊긴 것은 무시

            // 뿌리: 처음으로 least줄 이상 이어서 붙은 곳
            int root = -1;
            for (int k = 0, run = 0; k <= tip && root < 0; k++)
            {
                run = Near(k) ? run + 1 : 0;
                if (run >= least) root = k - run + 1;
            }

            int from = 0; // 가장 좁은 틈을 찾기 시작하는 곳 (뿌리 다음)
            if (root >= 0)
            {
                from = root;
                while (from <= tip && Near(from)) from++;

                int k = root, rootLines = 0, narrowLines = 0;
                for (int miss = 0; k <= tip; k++)
                {
                    if (Near(k)) { rootLines++; miss = 0; }
                    else if (++miss >= least) break;
                }
                for (; k <= tip; k++) if (Near(k)) narrowLines++;
                r.Root = (float)(100.0 * rootLines / s.Length);
                r.RootShare = (float)(100.0 * rootLines / (tip + 1 + outside));
                r.Narrow = (float)(100.0 * narrowLines / s.Length);
            }
            for (int k = from; k <= tip; k++)
                if (gaps[k] >= 0 && !(gaps[k] >= r.MinGapPx)) r.MinGapPx = gaps[k];
        }

        /// <summary>처진 꼬리: 위에서 내려오며, 그 줄 아래만 남겼을 때 엉덩이 쪽 맨 바깥 덩어리가 몸·다리와 떨어지는 첫 줄을 찾음.
        /// 그 줄부터 바로 안쪽 몸 윗선까지가 붙은 높이</summary>
        static float? MeasureHang(Side s)
        {
            var seen = new int[s.W * s.H]; // 채우기마다 줄 번호로 표시 (매번 비우지 않게)
            var stack = new Stack<int>();
            for (int y = s.Top + s.Height * HangFrom / 100; y < s.Bottom - s.Height * HangFloor / 100; y++)
            {
                int x = s.Dir > 0 ? 0 : s.W - 1;
                while (x >= 0 && x < s.W && !s.On[y * s.W + x]) x += s.Dir;
                if (x < 0 || x >= s.W) continue;
                if (!FillBelow(s, x, y, seen, stack, out int lowest, out int inner)) continue;
                if (lowest - y < s.Height * HangMinLength / 100.0) continue;
                int beside = inner + s.Dir * 2;
                if (beside < 0 || beside >= s.W) continue;
                int edge = 0;
                while (edge < s.H && !s.On[edge * s.W + beside]) edge++;
                int attached = y - edge;
                if (attached < 0 || attached > s.Height * HangMaxAttach / 100.0) return null;
                return (float)(100.0 * attached / s.Height);
            }
            return null;
        }

        /// <summary>줄 y0 아래만 남기고 (x0, y0)에서 이어진 덩어리. 바닥(발)까지 가면 다리이므로 false</summary>
        /// <param name="lowest">덩어리의 맨 아랫줄</param>
        /// <param name="inner">줄 y0에서 가장 머리 쪽 x</param>
        static bool FillBelow(Side s, int x0, int y0, int[] seen, Stack<int> stack, out int lowest, out int inner)
        {
            lowest = y0;
            inner = x0;
            int floor = s.Bottom - s.Height * LegFloor / 100, w = s.W;
            stack.Clear();
            stack.Push(y0 * w + x0);
            seen[y0 * w + x0] = y0 + 1;
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w;
                if (y > floor) return false;
                if (y > lowest) lowest = y;
                if (y == y0 && (x - inner) * s.Dir > 0) inner = x;
                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > y0) Visit(i - w);
                if (y < s.H - 1) Visit(i + w);
            }
            return true;

            void Visit(int i)
            {
                if (!s.On[i] || seen[i] == y0 + 1) return;
                seen[i] = y0 + 1;
                stack.Push(i);
            }
        }

        /// <summary>꼬리와 등으로 막힌 틈에 남은 흰색·회색 배경을 강아지에서 뺌. 위아래가 모두 강아지인 덩어리만
        /// (꼬리 바깥 가장자리의 흰 털은 그대로). 털이 희거나 회색인 강아지는 구분이 안 되므로 하지 않음</summary>
        static void ClearLeftoverBackground(byte[] rgba, Side s)
        {
            int w = s.W, h = s.H, total = w * h;
            var on = s.On;
            var inside = Shrink(on, w, h, 3); // 가장자리 섞인 색은 빼고 털 색을 봄
            var pale = new bool[total];
            long inner = 0, innerPale = 0;
            for (int i = 0; i < total; i++)
            {
                bool p = IsPale(rgba, i, PaleChroma, PaleMin);
                if (inside[i]) { inner++; if (p) innerPale++; }
                pale[i] = on[i] && p;
            }
            if (inner == 0 || innerPale >= inner * (PaleFurPercent / 100.0)) return;

            // 위로 강아지 털이 몸 높이의 4% 이상, 아래로 이어서 10% 이상인 세로 구간만
            int above = s.Height * 4 / 100, under = s.Height * 10 / 100;
            var enclosed = new bool[total];
            for (int x = 0; x < w; x++)
            {
                int fur = 0;
                for (int y = 0; y < h; y++)
                {
                    int i = y * w + x;
                    if (pale[i] && fur >= above)
                    {
                        int e = y, n = 0;
                        while (e < h && pale[e * w + x]) e++;
                        for (int z = e; z < h && on[z * w + x]; z++) n++;
                        if (n >= under) for (int z = y; z < e; z++) enclosed[z * w + x] = true;
                        y = e - 1;
                    }
                    else if (!on[i]) fur = 0;
                    else if (!pale[i]) fur++;
                }
            }

            var clear = KeepBlobs(enclosed, w, h, s.Height * s.Height / 6000);
            // 배경과 털 사이의 섞인 색 가장자리까지 조금 넓힘
            for (int t = 0; t < GrowTimes; t++)
            {
                var before = (bool[])clear.Clone();
                for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    if (before[i] || !on[i] || !(before[i - 1] || before[i + 1] || before[i - w] || before[i + w])) continue;
                    if (IsPale(rgba, i, GrowChroma, GrowMin)) clear[i] = true;
                }
            }
            for (int i = 0; i < total; i++) if (clear[i]) on[i] = false;
        }

        /// <summary>색 차이가 작고(흰색·회색) 밝은 픽셀</summary>
        static bool IsPale(byte[] rgba, int i, int chroma, int min)
        {
            int p = i * 4;
            int hi = Math.Max(rgba[p], Math.Max(rgba[p + 1], rgba[p + 2])), lo = Math.Min(rgba[p], Math.Min(rgba[p + 1], rgba[p + 2]));
            return hi - lo <= chroma && lo >= min;
        }

        /// <summary>가장자리를 times px 깎음 (상하좌우)</summary>
        static bool[] Shrink(bool[] mask, int w, int h, int times)
        {
            var o = (bool[])mask.Clone();
            for (int t = 0; t < times; t++)
            {
                var c = (bool[])o.Clone();
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (c[i] && (x == 0 || y == 0 || x == w - 1 || y == h - 1 || !c[i - 1] || !c[i + 1] || !c[i - w] || !c[i + w])) o[i] = false;
                }
            }
            return o;
        }

        /// <summary>8방향으로 이어진 덩어리 중 minSize px 이상인 것만 남김</summary>
        static bool[] KeepBlobs(bool[] mask, int w, int h, int minSize)
        {
            var keep = new bool[mask.Length];
            var seen = new bool[mask.Length];
            var stack = new Stack<int>();
            var blob = new List<int>();
            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || seen[start]) continue;
                blob.Clear();
                stack.Push(start);
                seen[start] = true;
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), cx = c % w, cy = c / w;
                    blob.Add(c);
                    for (int y = Math.Max(0, cy - 1); y <= Math.Min(h - 1, cy + 1); y++)
                    for (int x = Math.Max(0, cx - 1); x <= Math.Min(w - 1, cx + 1); x++)
                    {
                        int i = y * w + x;
                        if (!mask[i] || seen[i]) continue;
                        seen[i] = true;
                        stack.Push(i);
                    }
                }
                if (blob.Count >= minSize) foreach (var i in blob) keep[i] = true;
            }
            return keep;
        }
    }
}
