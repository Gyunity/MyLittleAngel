// 다리 비율을 뼈 행렬에 거는 공식. 다리 살을 계산하는 곳은 모두 이것을 쓴다 (화면에 거는 일은 LegPart의 보조 뼈가 한다).
// 계산은 Transform을 읽지 않으므로 담아 둔 자세(DogPoseSet)에도, 다른 스레드에서도 쓸 수 있다. 좌표는 어느 기준이든 행렬과 두 자리가 같으면 된다.
using UnityEngine;

/// <summary>다리에 달린 뼈 하나가 다리 비율에 따라 움직이는 방법 (LegPart.TryLink)</summary>
public struct LegLink
{
    public Transform Joint, Root;   // 따라 움직이는 다리 관절과 다리 뿌리. 자리를 읽을 때만 쓴다
    public float Share;             // 앞다리나 뒷다리의 몫
    public bool Lengthens;          // 다리 뼈 자신이라 살이 늘어남
    public Vector3 Direction;       // 늘어나는 방향 (뼈 로컬)

    /// <summary>다리 비율이 ratio일 때 이 뼈에 붙은 살의 행렬</summary>
    /// <param name="joint">Joint의 자리. bone, legRoot와 같은 기준이어야 한다</param>
    public Matrix4x4 Apply(Matrix4x4 bone, Vector3 joint, Vector3 legRoot, float ratio)
    {
        float scale = LegStretch.Scale(ratio, Share);
        var moved = LegStretch.Move(bone, joint, legRoot, scale);
        return Lengthens ? LegStretch.Lengthen(moved, Direction, scale) : moved;
    }
}

public static class LegStretch
{
    /// <summary>다리 비율이 ratio일 때 이 다리의 배율</summary>
    /// <param name="share">앞다리나 뒷다리의 몫 (LegPart.FrontShare, BackShare)</param>
    public static float Scale(float ratio, float share) => 1f + (ratio - 1f) * share;

    /// <summary>뼈는 다리 뿌리에서 떨어진 만큼 밀린다</summary>
    /// <param name="joint">bone이 달린 다리 관절의 자리 (관절 자신이면 자기 자리)</param>
    public static Matrix4x4 Move(Matrix4x4 bone, Vector3 joint, Vector3 legRoot, float scale) =>
        Matrix4x4.Translate((joint - legRoot) * (scale - 1f)) * bone;

    /// <summary>다리 뼈에 붙은 살은 다음 뼈 쪽으로만 늘어난다 (굵기는 그대로)</summary>
    /// <param name="direction">뼈 로컬에서 다음 뼈 쪽 (길이 1)</param>
    public static Matrix4x4 Lengthen(Matrix4x4 bone, Vector3 direction, float scale)
    {
        float grow = scale - 1f;
        var stretch = Matrix4x4.identity;
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++) stretch[r, c] += grow * direction[r] * direction[c];
        return bone * stretch;
    }
}
