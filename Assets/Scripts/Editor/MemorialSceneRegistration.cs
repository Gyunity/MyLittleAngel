// 28일차: 우리 아이 방 씬이 Build Settings에 없으면 넣는다 (없으면 폰 빌드에 씬이 빠져 이동 버튼이 동작하지 않음).
// 목록에 있지만 꺼 둔 경우는 그대로 둔다.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class MemorialSceneRegistration
{
    const string ScenePath = "Assets/Scenes/" + SpaceNavigator.RoomScene + ".unity";

    static MemorialSceneRegistration() => EditorApplication.delayCall += Register;

    static void Register()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(ScenePath)) return;
        var scenes = EditorBuildSettings.scenes;
        if (scenes.Any(s => s.path == ScenePath)) return;
        EditorBuildSettings.scenes = scenes.Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
        Debug.Log($"[MemorialSceneRegistration] Build Settings에 {ScenePath} 추가");
    }
}