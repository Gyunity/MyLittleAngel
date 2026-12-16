// 6일차: 버튼 글자를 한 줄에 맞춤. 폭이 모자라면 글자 크기를 MaxSize에서 MinSize까지 줄임.
// MinSize로도 안 들어가면 그때만 줄바꿈하고 넘치는 줄은 잘라서 버튼 밖으로 나가지 않게 함.
// (Text의 Best Fit은 줄바꿈을 먼저 해서 두 줄이 되므로 직접 계산)
using UnityEngine;
using UnityEngine.UI;

namespace MyLittleAngel.Creation.UI
{
    [RequireComponent(typeof(Text))]
    public class OneLineText : MonoBehaviour
    {
        public int MaxSize = 40;
        public int MinSize = 22;
        /// <summary>좌우 여백 (각각)</summary>
        public float Padding = 16f;

        Text text;
        string lastText;
        float lastWidth = -1f;

        void Awake() => text = GetComponent<Text>();

        void LateUpdate()
        {
            var width = ((RectTransform)transform).rect.width - Padding * 2f;
            if (width <= 0f) return; // 아직 레이아웃 전
            if (text.text == lastText && Mathf.Approximately(width, lastWidth)) return;
            lastText = text.text;
            lastWidth = width;

            var gen = text.cachedTextGeneratorForLayout;
            var settings = text.GetGenerationSettings(new Vector2(float.MaxValue, float.MaxValue));
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            for (int size = MaxSize; size >= MinSize; size--)
            {
                settings.fontSize = size;
                if (gen.GetPreferredWidth(text.text, settings) / text.pixelsPerUnit <= width)
                {
                    text.fontSize = size;
                    text.horizontalOverflow = HorizontalWrapMode.Overflow;
                    text.verticalOverflow = VerticalWrapMode.Overflow;
                    return;
                }
            }
            text.fontSize = MinSize;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
        }
    }
}
