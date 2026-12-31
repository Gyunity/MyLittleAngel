// 꼬리 한계를 잴 자세들을 뼈 행렬로 담는다 (서기·걷기·흔들기·섞이는 자세. 엎드리기는 묶음을 하나 더 만든다).
// 담을 때만 Transform을 읽는다. 담은 뒤에는 값만 있어 뼈가 움직이거나 모델이 바뀌어도 그대로고, 다른 스레드에서 읽어도 된다.
// 자세를 만드는 일(클립 고르기, 섞기)은 부르는 쪽이 한다. 좌표는 측정 기준(DogRoot) 로컬.
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class DogPoseSet
{
    public sealed class Pose
    {
        public string Name;
        public float IdleWeight, IdleTime;    // 코드 idle이 섞인 비중. 0이면 흔들기와 관계없음
        public Matrix4x4[][] Bones;           // 스킨별 뼈 → 기준 좌표 (바인드포즈를 곱하기 전). 없는 뼈는 0 행렬
        public Matrix4x4 TailParent;          // 꼬리 첫 뼈의 부모 → 기준 좌표
        public Vector3[] TailPos, TailScale;  // 꼬리 뼈들의 로컬 값 (TailNodes 순서)
        public Quaternion[] TailRot;          // idle이 섞였으면 걷기 쪽 회전
    }

    private readonly Transform[][] skinBones;
    private readonly List<Pose> poses = new();

    /// <summary>꼬리 첫 뼈와 자손 전체 (부모가 먼저)</summary>
    public Transform[] TailNodes { get; }
    public IReadOnlyList<Pose> Poses => poses;

    /// <param name="skinBones">스킨별 뼈 목록</param>
    public DogPoseSet(Transform[][] skinBones, Transform tailRoot)
    {
        this.skinBones = skinBones;
        TailNodes = tailRoot.GetComponentsInChildren<Transform>(true);   // 부모가 항상 먼저 나온다
    }

    /// <summary>지금 뼈 자세(부위 조절 전)를 담는다</summary>
    /// <param name="idleWeight">코드 idle이 섞인 비중. 이때 walkTail은 걷기 쪽 꼬리 회전 (TailNodes 순서)</param>
    public void Add(string name, Matrix4x4 toFrame, float idleWeight = 0f, float idleTime = 0f, Quaternion[] walkTail = null)
    {
        poses.Add(new Pose
        {
            Name = name, IdleWeight = idleWeight, IdleTime = idleTime,
            Bones = Array.ConvertAll(skinBones, bones => Array.ConvertAll(bones, b => b != null ? toFrame * b.localToWorldMatrix : default)),
            TailParent = toFrame * TailNodes[0].parent.localToWorldMatrix,
            TailPos = Array.ConvertAll(TailNodes, t => t.localPosition),
            TailScale = Array.ConvertAll(TailNodes, t => t.localScale),
            TailRot = walkTail ?? TailRotations(),
        });
    }

    /// <summary>지금 꼬리 뼈들의 로컬 회전 (Add의 walkTail용)</summary>
    public Quaternion[] TailRotations() => Array.ConvertAll(TailNodes, t => t.localRotation);
}
