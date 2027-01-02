// 28일차: 방과 추억의 장소 씬이 Build Settings에 없으면 넣는다 (없으면 폰 빌드에 씬이 빠져 이동 버튼이 동작하지 않음).
// 목록에 있지만 꺼 둔 경우는 그대로 둔다.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class MemorialSceneRegistration
{
    static readonly string[] Scenes = { SpaceNavigator.RoomScene, SpaceNavigator.PlaceScene };

    static MemorialSceneRegistration() => EditorApplication.delayCall += Register;

    static void Register()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        foreach (var name in Scenes)
        {
            var path = $"Assets/Scenes/{name}.unity";
            var scenes = EditorBuildSettings.scenes;
            if (!File.Exists(path) || scenes.Any(s => s.path == path)) continue;
            EditorBuildSettings.scenes = scenes.Append(new EditorBuildSettingsScene(path, true)).ToArray();
            Debug.Log($"[MemorialSceneRegistration] Build Settings에 {path} 추가");
        }
    }
}
