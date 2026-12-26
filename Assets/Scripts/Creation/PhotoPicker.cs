// 29일차: 사진 한 장 고르기. 첫 화면 "사진 추가"와 방의 액자가 같이 쓴다.
// 에디터는 파일 창, 폰은 갤러리 (NativeGallery 플러그인, MIT). 플러그인은 여기에서만 부른다.
using System;
using System.IO;
using UnityEngine;

namespace MyLittleAngel.Creation
{
    public static class PhotoPicker
    {
#if UNITY_EDITOR
        public static bool Available => true;

        /// <summary>고른 사진(jpg, png)의 경로. 취소하거나 읽지 못하면 null</summary>
        public static void Pick(Action<string> done)
        {
            var path = UnityEditor.EditorUtility.OpenFilePanelWithFilters("사진 선택", "", new[] { "이미지", "jpg,jpeg,png" });
            done(string.IsNullOrEmpty(path) ? null : path);
        }
#elif UNITY_ANDROID || UNITY_IOS
        public static bool Available => true;

        public static void Pick(Action<string> done) => NativeGallery.GetImageFromGallery(path =>
        {
            string copy = null;
            try { copy = Keep(path); }
            catch (Exception e) { Debug.LogWarning($"[PhotoPicker] 고른 사진을 읽지 못했습니다: {e.Message}"); }
            done(copy);
        }, "사진 선택");

        // 플러그인이 주는 임시 파일은 다음에 고를 때 덮어쓰이므로 이름을 달리해 옮겨 둔다. HEIC·WebP는 JPEG로 바꾼다
        static string Keep(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var ext = PhotoPreprocessor.IsSupported(path) ? Path.GetExtension(path) : ".jpg";
            var copy = Path.Combine(Application.temporaryCachePath, $"picked-{Guid.NewGuid():N}{ext}");
            if (PhotoPreprocessor.IsSupported(path))
            {
                File.Copy(path, copy);
                return copy;
            }
            var texture = NativeGallery.LoadImageAtPath(path, PhotoPreprocessor.MaxSide, false, false);
            if (texture == null) return null;
            File.WriteAllBytes(copy, texture.EncodeToJPG(95));
            UnityEngine.Object.Destroy(texture);
            return copy;
        }
#else
        public static bool Available => false;
        public static void Pick(Action<string> done) => done(null);
#endif
    }
}
