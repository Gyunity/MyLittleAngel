// 추억의 장소: 사진 파일을 배경 그림으로 읽는다. 바로 세우기(EXIF)와 줄이기는 PhotoPreprocessor가 맡는다 (액자와 같음).
using System;
using MyLittleAngel.Creation;
using UnityEngine;
using Object = UnityEngine.Object;

public static class PlacePhoto
{
    public const string TextureName = "PlacePhoto";
    const int SmallestSide = 1024;   // 에디터의 작은 화면에서 읽은 뒤 창을 키워도 지나치게 흐리지 않게

    /// <summary>화면에 꽉 차게 보일 때 필요한 긴 변 (px). 폰을 돌려도 되게 화면의 긴 쪽을 쓴다</summary>
    public static int SideFor(int screenWidth, int screenHeight) =>
        Mathf.Clamp(Mathf.Max(screenWidth, screenHeight), SmallestSide, PhotoPreprocessor.MaxSide);

    /// <summary>읽지 못하면 예외. 다 쓴 그림은 부른 쪽이 지운다</summary>
    public static Texture2D Load(string path, int maxSide)
    {
        var jpeg = PhotoPreprocessor.FromFile(path, maxSide).Jpeg;
        // 가로 사진은 세로 화면에서 작게 보이므로 밉맵을 둔다. 읽은 뒤에는 CPU 쪽 사본을 남기지 않는다
        var texture = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = TextureName, wrapMode = TextureWrapMode.Clamp };
        if (texture.LoadImage(jpeg, true)) return texture;
        if (Application.isPlaying) Object.Destroy(texture);
        else Object.DestroyImmediate(texture);
        throw new ArgumentException("이미지를 읽지 못함");
    }
}
