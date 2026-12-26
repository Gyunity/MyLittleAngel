// 29일차: 안드로이드 빌드 때 NativeGallery가 넣는 권한을 사진 고르기에 필요한 만큼만 남긴다 (플러그인 파일은 고치지 않음).
//   WRITE_EXTERNAL_STORAGE, requestLegacyExternalStorage: 갤러리에 저장할 때나 파일을 직접 열 때만 쓰므로 뺀다.
//     직접 열지 못하면 플러그인이 고른 사진만 임시 폴더로 복사해 준다.
//   READ_EXTERNAL_STORAGE: 안드로이드 12 이하에서는 플러그인이 이 권한을 확인하고 갤러리를 열므로 그 버전에만 남긴다.
// 갤러리에 저장하는 기능(NativeGallery.SaveImageToGallery)을 쓰게 되면 다시 볼 것.
#if UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;

public class GalleryManifest : IPostGenerateGradleAndroidProject
{
    const string Android = "http://schemas.android.com/apk/res/android", Tools = "http://schemas.android.com/tools";

    public int callbackOrder => 100;

    /// <param name="path">unityLibrary 폴더</param>
    public void OnPostGenerateGradleAndroidProject(string path)
    {
        var file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        var doc = new XmlDocument();
        doc.Load(file);
        var manifest = doc.DocumentElement;
        manifest.SetAttribute("xmlns:tools", Tools);

        Permission(manifest, "android.permission.WRITE_EXTERNAL_STORAGE").SetAttribute("node", Tools, "remove");
        var read = Permission(manifest, "android.permission.READ_EXTERNAL_STORAGE");
        read.SetAttribute("maxSdkVersion", Android, "32");
        read.SetAttribute("node", Tools, "replace");

        var application = (XmlElement)manifest.SelectSingleNode("application");
        application.RemoveAttribute("requestLegacyExternalStorage", Android);
        const string legacy = "android:requestLegacyExternalStorage";
        var remove = application.GetAttribute("remove", Tools);
        if (!remove.Contains(legacy)) application.SetAttribute("remove", Tools, remove.Length > 0 ? remove + "," + legacy : legacy);
        doc.Save(file);
    }

    static XmlElement Permission(XmlElement manifest, string name)
    {
        foreach (XmlNode node in manifest.SelectNodes("uses-permission"))
            if (node is XmlElement e && e.GetAttribute("name", Android) == name) return e;
        var added = manifest.OwnerDocument.CreateElement("uses-permission");
        added.SetAttribute("name", Android, name);
        manifest.AppendChild(added);
        return added;
    }
}
#endif
