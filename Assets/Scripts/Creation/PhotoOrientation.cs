// 29일차: 사진 방향. 폰 사진은 픽셀을 누인 채 두고 "돌려서 보라"는 EXIF 표시만 남기는데, Unity LoadImage는 그 표시를 무시한다.
// 방향 값은 EXIF 규칙(1~8) 그대로 쓴다: 1 = 그대로, 3 = 180도, 6 = 시계 방향 90도, 8 = 시계 방향 270도, 나머지는 좌우 뒤집힘 포함.
using UnityEngine;

namespace MyLittleAngel.Creation
{
    public static class PhotoOrientation
    {
        /// <summary>JPEG의 EXIF 방향 (1~8). JPEG가 아니거나 표시가 없거나 깨졌으면 1</summary>
        public static int Read(byte[] b)
        {
            if (b == null || b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return 1;
            int i = 2;
            while (i + 4 <= b.Length)
            {
                if (b[i] != 0xFF) return 1;
                int marker = b[i + 1];
                if (marker == 0xFF) { i++; continue; }          // 채움 바이트
                if (marker is 0xDA or 0xD9) return 1;            // 여기부터는 그림 데이터
                int length = b[i + 2] << 8 | b[i + 3];
                int start = i + 4, end = i + 2 + length;
                if (length < 2 || end > b.Length) return 1;
                if (marker == 0xE1 && end - start >= 14 &&
                    b[start] == 'E' && b[start + 1] == 'x' && b[start + 2] == 'i' && b[start + 3] == 'f' && b[start + 4] == 0)
                    return ReadTiff(b, start + 6, end);
                i = end;
            }
            return 1;
        }

        static int ReadTiff(byte[] b, int tiff, int end)
        {
            bool little = b[tiff] == 'I';
            int U16(int p) => little ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1];
            long U32(int p) => little ? (uint)(U16(p) | U16(p + 2) << 16) : (uint)(U16(p) << 16 | U16(p + 2));

            long ifd = tiff + U32(tiff + 4);
            if (ifd < tiff || ifd + 2 > end) return 1;
            int count = U16((int)ifd);
            for (int k = 0; k < count; k++)
            {
                long entry = ifd + 2 + k * 12L;
                if (entry + 12 > end) return 1;
                if (U16((int)entry) != 0x0112) continue;
                int value = U16((int)entry + 8);
                return value is >= 1 and <= 8 ? value : 1;
            }
            return 1;
        }

        /// <summary>시계 방향 각도(90의 배수) → 같은 뜻의 방향 값</summary>
        public static int FromDegrees(int clockwise) => (((clockwise % 360) + 360) % 360) switch { 90 => 6, 180 => 3, 270 => 8, _ => 1 };

        /// <summary>픽셀을 바로 세운다. px는 Unity 순서(아래 줄부터). 5~8이면 가로와 세로가 바뀐다</summary>
        public static Color32[] Apply(Color32[] px, ref int width, ref int height, int orientation)
        {
            if (orientation is < 2 or > 8) return px;
            int w = width, h = height;
            bool swap = orientation >= 5;
            int dw = swap ? h : w, dh = swap ? w : h;
            var result = new Color32[px.Length];
            for (int y = 0; y < dh; y++)            // x, y, sx, sy는 왼쪽 위가 원점
            {
                int row = (dh - 1 - y) * dw;
                for (int x = 0; x < dw; x++)
                {
                    int sx, sy;
                    switch (orientation)
                    {
                        case 2: sx = w - 1 - x; sy = y; break;
                        case 3: sx = w - 1 - x; sy = h - 1 - y; break;
                        case 4: sx = x; sy = h - 1 - y; break;
                        case 5: sx = y; sy = x; break;
                        case 6: sx = y; sy = h - 1 - x; break;
                        case 7: sx = w - 1 - y; sy = h - 1 - x; break;
                        default: sx = w - 1 - y; sy = x; break;
                    }
                    result[row + x] = px[(h - 1 - sy) * w + sx];
                }
            }
            width = dw;
            height = dh;
            return result;
        }
    }
}
