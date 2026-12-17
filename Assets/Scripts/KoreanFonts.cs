// 12/17: 기기에서 한글이 깨지던 문제. 모든 화면(uGUI 생성 화면, IMGUI 패널)이 같은 한글 폰트를 씀.
// 폰트 파일: Assets/Resources/Fonts/NotoSansKR-*.ttf (Google Fonts, OFL 라이선스 → 같은 폴더 OFL.txt).
// Resources 폴더에 있어야 씬에서 참조하지 않아도 빌드에 들어감.
using UnityEngine;

public static class KoreanFonts
{
    const string RegularPath = "Fonts/NotoSansKR-Regular";
    const string BoldPath = "Fonts/NotoSansKR-Bold";

    static Font regular, bold;

    /// <summary>본문용. 파일이 없으면 OS 한글 폰트(맑은 고딕 등)로 대신함</summary>
    public static Font Regular
    {
        get
        {
            if (regular == null) regular = Resources.Load<Font>(RegularPath);
            if (regular == null)
            {
                Debug.LogWarning($"[KoreanFonts] Resources/{RegularPath} 없음 → OS 폰트 사용 (기기에서 한글이 깨질 수 있음)");
                regular = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR", "Arial" }, 32);
            }
            return regular;
        }
    }

    /// <summary>제목·큰 버튼용. 파일이 없으면 Regular</summary>
    public static Font Bold
    {
        get
        {
            if (bold == null) bold = Resources.Load<Font>(BoldPath);
            return bold != null ? bold : Regular;
        }
    }

    /// <summary>IMGUI: OnGUI 처음에 부름. 스킨의 기본 폰트를 한글 폰트로 (글자 크기·배치는 그대로)</summary>
    public static void ApplyToGUISkin()
    {
        var f = Regular;
        if (GUI.skin.font != f) GUI.skin.font = f;
    }
}
