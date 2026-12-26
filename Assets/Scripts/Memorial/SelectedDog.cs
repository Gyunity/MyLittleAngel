// 28일차: 씬(AR ↔ 우리 아이 방)을 옮길 때 넘기는 강아지. 모델 경로와 입력한 어깨 높이만 넘기고,
// 꾸미기 값은 옮기기 전에 저장해 새 씬에서 파일로 다시 읽는다. 앱을 끄면 잊는다.
using System.IO;
using UnityEngine;

public static class SelectedDog
{
    static DogBodyAdjust unsaved;   // 저장하지 못한 꾸미기 값 (저장 실패 때만)

    public static string ModelPath { get; private set; }
    /// <summary>입력한 어깨 높이 (cm). 0이면 기본 크기</summary>
    public static float ShoulderCm { get; private set; }
    public static bool Exists => !string.IsNullOrEmpty(ModelPath) && File.Exists(ModelPath);

    // 에디터는 Play 때 도메인을 다시 읽지 않으므로 이전 Play의 값을 지운다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Clear() => Set(null, 0f);

    public static void Set(string modelPath, float shoulderCm)
    {
        ModelPath = modelPath;
        ShoulderCm = shoulderCm;
        unsaved = null;
    }

    /// <summary>지금 불러와 있는 강아지를 고르고, 저장하지 않은 꾸미기 값을 저장한다</summary>
    public static void Capture(GlbRuntimeLoader dog)
    {
        if (dog == null || !dog.IsLoaded) return;
        Set(dog.LoadedPath, dog.InputShoulderHeightCm);
        if (!dog.Adjuster.HasUnsavedChanges) return;
        try { dog.SaveAdjust(); }
        catch (System.Exception e)
        {
            Debug.LogException(e);
            unsaved = dog.Adjuster.Values.Clone();
        }
    }

    /// <summary>저장하지 못하고 넘어온 꾸미기 값. 없으면 null</summary>
    public static DogBodyAdjust TakeUnsaved(string modelPath)
    {
        if (unsaved == null || modelPath != ModelPath) return null;
        var v = unsaved;
        unsaved = null;
        return v;
    }
}