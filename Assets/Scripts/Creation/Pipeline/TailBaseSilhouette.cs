// 12/23: 옆모습 윤곽으로 꼬리 뿌리 위치를 잼 (AI 호출 없음, 무료). 재생성본(v3i5)만 봄 (Docs/day6-plan.md "꼬리 뿌리 위치 코드 검사").
// 왜: b907/fix(등 중간에서 솟은 꼬리)를 tc-v5 Haiku·Sonnet, tc-v5s Sonnet 모두 "엉덩이 끝"으로 봄 → AI 판단기로는 못 잡음.
// 재는 것: 엉덩이 끝에서 머리 쪽으로 가면서 윗선(꼬리 윗선)이 등의 가장 낮은 곳보다 솟아 있는 구간의 길이 ÷ 몸 길이 (%).
//   꼬리가 엉덩이 끝에서 뒤로 뻗으면 0에 가깝고, 등 중간에서 솟으면 커짐.
// 여기는 계산만 (Unity 없이도 돌아감). 파일 읽기와 옆모습 찾기는 TailBaseMeter.cs.
using System;

namespace MyLittleAngel.Creation.Pipeline
{
    public static class TailBaseSilhouette
    {
        /// <summary>이 값(몸 길이 대비 %) 이상이면 꼬리 뿌리 위치 실패. 12/23: b907/fix 37%, 통과 6세트 최대 14% → 25 (포메 두 마리로만 정함, 나중에 조정)</summary>
        public const float FailPercent = 25f;
        /// <summary>윗선이 등의 가장 낮은 곳보다 몸 높이의 이만큼(%) 이상 높으면 솟은 것으로 봄 (털 결 때문에 생기는 작은 요철은 뺌)</summary>
        public const float RisePercent = 4f;

        /// <summary>엉덩이 끝·가슴 끝을 찾는 높이 (위에서부터 몸 높이의 %). 뒤로 뻗은 꼬리보다 아래, 다리 갈라지는 곳보다 위</summary>
        const int BodyRowFrom = 50, BodyRowTo = 60;
        /// <summary>등의 가장 낮은 곳을 찾는 범위: 엉덩이 끝에서 몸 길이의 이만큼(%)부터 이만큼까지.
        /// 앞쪽을 빼는 이유: 꼬리가 엉덩이 밖으로 나오지 않으면(말린 꼬리) 둥근 엉덩이 모서리가 가장 낮게 잡혀 b907 원본이 0%로 나왔음 (5~15 어디든 결과 같음).
        /// 뒤쪽을 빼는 이유: 더 가면 목·머리</summary>
        const int BackFrom = 10, BackTo = 65;
        /// <summary>머리 쪽 찾기: 위쪽 이만큼(% 높이)에서 좌우 넓이를 비교해 한쪽이 HeadAreaRatio배 이상이면 그쪽이 머리.
        /// 비슷하면(털 많은 말린 꼬리) 가장 높은 곳(귀)이 있는 쪽. 가장 높은 곳만 보면 치켜든 가는 꼬리(닥스훈트)를 머리로 봄. 기존 옆모습 43장 모두 맞음</summary>
        const int HeadRowsPercent = 30;
        const float HeadAreaRatio = 1.25f;
        /// <summary>배경이 투명한 픽셀이 이만큼(%)도 없으면 투명 배경이 아닌 이미지로 보고 흰색을 배경으로</summary>
        const int MinTransparentPercent = 5;
        const byte AlphaOn = 128, NearWhite = 247;

        public struct Result
        {
            /// <summary>솟아 있는 구간 ÷ 몸 길이 (%, 소수 첫째 자리까지)</summary>
            public float Percent;
            public bool HeadRight;
            /// <summary>엉덩이 끝, 가슴 끝, 등의 가장 낮은 곳의 x (px)</summary>
            public int RumpX, ChestX, SaddleX;
        }

        /// <summary>이 값이면 실패인지 (반올림한 값으로 비교: 기록에 남는 값과 판정이 어긋나지 않게)</summary>
        public static bool IsPass(float percent) => percent < FailPercent;

        /// <param name="rgba">픽셀마다 R,G,B,A 4바이트, 맨 윗줄부터</param>
        /// <param name="why">false일 때 못 잰 이유</param>
        public static bool TryMeasure(byte[] rgba, int w, int h, out Result r, out string why)
        {
            r = default;
            if (rgba == null || w < 16 || h < 16 || rgba.Length < w * h * 4) { why = $"이미지가 비었거나 너무 작음 ({w}x{h})"; return false; }

            var dog = Mask(rgba, w, h, out var share);
            if (share < 0.05f || share > 0.9f) { why = $"배경과 강아지를 나누지 못함 (강아지로 본 넓이 {share * 100:0}%)"; return false; }

            Bounds(dog, w, h, out int top, out int bottom);
            int height = bottom - top;

            // 열마다 윗선
            var edge = new int[w];
            int peak = 0;
            for (int x = 0; x < w; x++)
            {
                int y = 0;
                while (y < h && !dog[y * w + x]) y++;
                edge[x] = y;
                if (edge[x] < edge[peak]) peak = x;
            }

            long leftArea = 0, rightArea = 0;
            for (int y = top; y < top + height * HeadRowsPercent / 100; y++)
                for (int x = 0; x < w; x++)
                    if (dog[y * w + x]) { if (x < w / 2) leftArea++; else rightArea++; }
            r.HeadRight = rightArea >= leftArea * HeadAreaRatio || (leftArea < rightArea * HeadAreaRatio && peak > w / 2);

            int left = w, right = -1;
            for (int y = top + height * BodyRowFrom / 100; y <= top + height * BodyRowTo / 100; y++)
            {
                int a = 0, b = w - 1;
                while (a < w && !dog[y * w + a]) a++;
                while (b >= 0 && !dog[y * w + b]) b--;
                if (a < left) left = a;
                if (b > right) right = b;
            }
            int length = right - left;
            if (length < w / 4) { why = $"몸통을 찾지 못함 (몸 길이 {length}px, 이미지 폭 {w}px)"; return false; }
            r.RumpX = r.HeadRight ? left : right;
            r.ChestX = r.HeadRight ? right : left;
            int dir = r.HeadRight ? 1 : -1;

            // 등의 가장 낮은 곳
            int saddle = length * BackFrom / 100;
            for (int k = saddle; k <= length * BackTo / 100; k++)
            {
                int e = edge[r.RumpX + dir * k];
                if (e >= h) { why = "등 윤곽이 끊김"; return false; }
                if (e > edge[r.RumpX + dir * saddle]) saddle = k;
            }
            r.SaddleX = r.RumpX + dir * saddle;

            // 엉덩이 끝에서 가장 낮은 곳까지 가면서, 솟아 있는 마지막 지점 = 꼬리 윗선이 등선과 만나는 곳
            int last = 0;
            for (int k = 0; k < saddle; k++) // 엉덩이 모서리(빈 열 포함)는 낮으므로 세지 않음
                if (edge[r.SaddleX] - edge[r.RumpX + dir * k] >= height * RisePercent / 100f) last = k;
            r.Percent = (float)Math.Round(100.0 * last / length, 1);
            why = null;
            return true;
        }

        /// <summary>강아지의 맨 윗줄과 맨 아랫줄. 픽셀이 몇 개뿐인 줄(털 한 올)은 뺌</summary>
        internal static void Bounds(bool[] dog, int w, int h, out int top, out int bottom)
        {
            top = bottom = -1;
            for (int y = 0; y < h; y++)
            {
                int n = 0;
                for (int x = 0; x < w && n <= 3; x++) if (dog[y * w + x]) n++;
                if (n <= 3) continue;
                if (top < 0) top = y;
                bottom = y;
            }
        }

        /// <summary>강아지인 픽셀. 투명 배경이면 alpha, 아니면 흰색이 아닌 곳 (TailGapSilhouette도 씀)</summary>
        internal static bool[] Mask(byte[] rgba, int w, int h, out float share)
        {
            int total = w * h, clear = 0;
            for (int i = 0; i < total; i++) if (rgba[i * 4 + 3] < AlphaOn) clear++;
            bool alpha = clear > (long)total * MinTransparentPercent / 100;
            var dog = new bool[total];
            int on = 0;
            for (int i = 0; i < total; i++)
            {
                int p = i * 4;
                dog[i] = alpha ? rgba[p + 3] >= AlphaOn : !(rgba[p] > NearWhite && rgba[p + 1] > NearWhite && rgba[p + 2] > NearWhite);
                if (dog[i]) on++;
            }
            share = (float)on / total;
            return dog;
        }
    }
}
