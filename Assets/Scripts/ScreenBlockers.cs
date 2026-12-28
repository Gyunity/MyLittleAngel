// "화면이 터치를 가렸나"를 한곳에서 답한다. 버튼·패널·전체 화면은 켜질 때 등록하고 꺼질 때 해제한다.
// 새 화면은 IScreenBlocker를 구현해 등록만 하면 된다 (바닥 터치, 방 카메라, 디버그 패널 쪽은 고치지 않음).
// 인스펙터로 연결하지 않는 이유: 실행 중에 만들어지는 패널과 버튼이 많아 연결하기 어렵다.
//   그래서 각 화면이 켜질 때 씬에서 한 번 찾고, 없으면 만든다. 씬에 속하므로 씬이 바뀌면 등록도 함께 사라진다.
using System.Collections.Generic;
using UnityEngine;

public interface IScreenBlocker
{
    /// <summary>이 자리의 터치를 가림. screenPos는 Input System 좌표(왼쪽 아래 원점)</summary>
    bool Blocks(Vector2 screenPos) => false;
    /// <summary>지금 화면 전체를 덮고 있음 (어디를 눌러도 가림. 디버그 패널은 이때 숨는다)</summary>
    bool IsFullScreen => false;
}

public class ScreenBlockers : MonoBehaviour
{
    readonly List<IScreenBlocker> blockers = new();

    /// <summary>켜질 때(Awake, OnEnable)만 부르고 결과를 저장해 쓴다. 꺼질 때 부르면 닫히는 씬에 새 오브젝트가 생긴다</summary>
    public static ScreenBlockers FindOrCreate()
    {
        var found = FindAnyObjectByType<ScreenBlockers>();
        return found != null ? found : new GameObject("ScreenBlockers").AddComponent<ScreenBlockers>();
    }

    public void Register(IScreenBlocker blocker)
    {
        if (!blockers.Contains(blocker)) blockers.Add(blocker);
    }

    public void Unregister(IScreenBlocker blocker) => blockers.Remove(blocker);

    public bool IsFullScreenOpen
    {
        get
        {
            foreach (var b in blockers)
                if (b.IsFullScreen) return true;
            return false;
        }
    }

    public bool IsBlocked(Vector2 screenPos)
    {
        foreach (var b in blockers)
            if (b.IsFullScreen || b.Blocks(screenPos)) return true;
        return false;
    }
}
