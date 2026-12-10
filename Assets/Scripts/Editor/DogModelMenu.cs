// 5일차: 에디터 Play 중에 씬의 GlbRuntimeLoader로 모델을 다시 불러오는 메뉴 (다시 불러오기 왕복 시험용)
using System.IO;
using MyLittleAngel.Creation.Pipeline;
using UnityEditor;
using UnityEngine;

public static class DogModelMenu
{
    private const string LatestMenu = "Tools/Dog/마지막으로 만든 강아지 불러오기";
    private const string DefaultMenu = "Tools/Dog/기본 모델 다시 불러오기";

    [MenuItem(LatestMenu)]
    private static void LoadLatestDog()
    {
        var job = FindLatestDoneJob(Application.persistentDataPath);
        if (job == null)
        {
            Debug.LogWarning($"[DogModelMenu] State=Done이고 model.glb가 있는 job이 없습니다 ({DogCreationJob.DogsDir(Application.persistentDataPath)})");
            return;
        }
        Debug.Log($"[DogModelMenu] 마지막 강아지: {job.DogId} (프롬프트 {job.PromptVersion})");
        Load(job.ModelFile);
    }

    [MenuItem(DefaultMenu)]
    private static void LoadDefault()
    {
        var loader = FindLoader();
        if (loader != null) Load(loader.DefaultModelPath);
    }

    [MenuItem(LatestMenu, true)]
    [MenuItem(DefaultMenu, true)]
    private static bool CanLoad() => EditorApplication.isPlaying;

    /// <summary>DogId 내림차순(최근 것부터)에서 Done이고 model.glb가 있는 첫 job</summary>
    public static DogCreationJob FindLatestDoneJob(string baseDir)
    {
        foreach (var job in DogCreationJob.ListAll(baseDir))
            if (job.State == JobState.Done && File.Exists(job.ModelFile)) return job;
        return null;
    }

    /// <summary>씬의 GlbRuntimeLoader로 불러온다 (Play 중에만). Meshy Debug 창 등에서도 사용</summary>
    public static async void Load(string path)
    {
        if (!EditorApplication.isPlaying)
        {
            Debug.LogWarning("[DogModelMenu] Play 중에만 불러올 수 있습니다");
            return;
        }
        var loader = FindLoader();
        if (loader == null) return;
        try
        {
            bool ok = await loader.LoadAsync(path);
            Debug.Log($"[DogModelMenu] {(ok ? "불러오기 성공" : "불러오기 실패 (이전 모델 유지 또는 무시)")}: {path}");
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
    }

    private static GlbRuntimeLoader FindLoader()
    {
        // 배치 전에는 DogRoot가 꺼져 있으므로 꺼진 오브젝트도 찾는다
        var loader = Object.FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
        if (loader == null) Debug.LogWarning("[DogModelMenu] 씬에 GlbRuntimeLoader가 없습니다");
        return loader;
    }
}
