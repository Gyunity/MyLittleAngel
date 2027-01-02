// 28일차: AR ↔ 우리 아이 방 씬 이동과 걸린 시간 로그.
// AR 세션은 씬을 떠날 때 ARSession이 스스로 멈추고(카메라도 꺼짐), 돌아오면 찾아 둔 바닥을 이어서 쓴다 (AR Foundation 기본 동작).
using MyLittleAngel.Creation.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SpaceNavigator
{
    public const string ArScene = "ARTest";
    public const string RoomScene = "MemorialSpace";
    public const string PlaceScene = "PlaceSpace";

    static float startTime, sceneTime;
    static GlbRuntimeLoader waitingFor;

    public static bool IsMoving { get; private set; }
    /// <summary>마지막 이동에 걸린 시간 (초): 씬, 강아지 불러오기</summary>
    public static (float scene, float dog) LastTimes { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Clear()
    {
        IsMoving = false;
        waitingFor = null;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    /// <summary>강아지를 만들거나 불러오는 중에는 옮기지 않는다 (하던 작업이 끊기지 않게)</summary>
    public static bool CanGo(GlbRuntimeLoader dog) =>
        !IsMoving && !DogCreationUI.IsBusy && (dog == null || !dog.IsLoading);

    /// <summary>지금 강아지를 데리고 옮긴다. 옮길 수 없으면 false</summary>
    public static bool Go(string scene, GlbRuntimeLoader dog)
    {
        if (!CanGo(dog)) return false;
        SelectedDog.Capture(dog);
        return Load(scene);
    }

    /// <summary>방금 만든 강아지(아직 불러오지 않음)를 데리고 옮긴다</summary>
    public static bool Go(string scene, string modelPath, float shoulderCm)
    {
        if (!CanGo(null)) return false;
        SelectedDog.Set(modelPath, shoulderCm);
        return Load(scene);
    }

    static bool Load(string scene)
    {
        if (!Application.CanStreamedLevelBeLoaded(scene))
        {
            Debug.LogError($"[SpaceNavigator] '{scene}' 씬이 Build Settings에 없습니다");
            return false;
        }
        IsMoving = true;
        startTime = Time.realtimeSinceStartup;
        // 방에서 올린 값. AR에서는 ARSession이 카메라에 맞춰 다시 정한다
        Application.targetFrameRate = -1;
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.LoadSceneAsync(scene);
        return true;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        IsMoving = false;
        sceneTime = Time.realtimeSinceStartup;
        // 강아지는 GlbRuntimeLoader.Start에서 불러오기 시작하므로 여기서 기다리면 놓치지 않는다
        waitingFor = Object.FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
        if (waitingFor != null) waitingFor.Loaded += OnDogLoaded;
    }

    static void OnDogLoaded()
    {
        if (waitingFor != null) waitingFor.Loaded -= OnDogLoaded;
        waitingFor = null;
        float now = Time.realtimeSinceStartup;
        LastTimes = (sceneTime - startTime, now - sceneTime);
        Debug.Log($"[SpaceNavigator] {SceneManager.GetActiveScene().name}(으)로 이동: 씬 {LastTimes.scene:0.00}초 + 강아지 {LastTimes.dog:0.00}초 = {now - startTime:0.00}초");
    }
}