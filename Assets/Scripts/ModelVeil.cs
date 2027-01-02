// 불러온 강아지를 준비가 끝날 때까지 화면에서만 숨긴다. 오브젝트와 애니메이션은 켜져 있어 재는 일에는 영향이 없다.
using System.Collections.Generic;
using UnityEngine;

public sealed class ModelVeil
{
    private readonly List<Renderer> hidden = new();

    /// <summary>root 아래를 모두 숨긴다 (그림자와 어깨 표시선도). 그 뒤에 생긴 것은 다시 불러야 숨는다</summary>
    public void Hide(Transform root)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            hidden.Add(r);
        }
    }

    /// <summary>Hide로 숨긴 것만 다시 보인다. 여러 번 불러도 된다</summary>
    public void Show()
    {
        foreach (var r in hidden) if (r != null) r.forceRenderingOff = false;
        hidden.Clear();
    }
}
