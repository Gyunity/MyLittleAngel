// 28일차: 방 테마. 방의 모양·빛·자리·걷는 영역을 정한다. 새 테마(잔디 정원 등)는 RoomTheme을 상속해 All에 더하면 된다.
// 물건(액자, 이름표)은 자리 이름만 알고 테마는 모르므로, 테마가 바뀌어도 그대로 놓인다.
using System.Collections.Generic;
using UnityEngine;

/// <summary>물건을 놓는 자리 이름. 저장 파일(memorial.json)에 들어가므로 바꾸지 않는다</summary>
public static class RoomSlots
{
    public const string Photo1 = "photo-1", Photo2 = "photo-2", Photo3 = "photo-3";
    public const string NamePlate = "nameplate";
    public const string Statue = "statue";
    public const string Keepsake = "keepsake";
}

public abstract class RoomTheme
{
    public const string DefaultId = "bright-room";

    static readonly Dictionary<string, RoomTheme> All = new()
    {
        [DefaultId] = new BrightRoomTheme(),
    };

    public static RoomTheme Get(string id)
    {
        if (id != null && All.TryGetValue(id, out var theme)) return theme;
        Debug.LogWarning($"[RoomTheme] 모르는 테마 '{id}' → 기본 방으로 보여 줍니다");
        return All[DefaultId];
    }

    public abstract Color Background { get; }
    public abstract Color Ambient { get; }
    public abstract float LightIntensity { get; }
    /// <summary>걸을 수 있는 바닥 (x, z). 높이는 0</summary>
    public abstract Rect Floor { get; }
    /// <summary>자리: 위치와 방향 (forward = 방 안쪽)</summary>
    public abstract IReadOnlyDictionary<string, Pose> Slots { get; }
    public abstract void Build(MemorialRoom room);
}

/// <summary>밝은 실내: 벽 3면, 창문, 러그. 앞쪽(-z)은 트여 있다</summary>
public class BrightRoomTheme : RoomTheme
{
    const float W = 3.6f, D = 3.2f, H = 2.5f;
    const float FrontFloor = 3.5f;   // 트인 앞쪽으로 바닥을 더 깔아 화면 아래가 비지 않게 (걷는 영역은 아님)

    static readonly Color Wall = new(0.96f, 0.93f, 0.87f);
    static readonly Color SideWall = new(0.94f, 0.90f, 0.83f);
    static readonly Color Wood = new(0.80f, 0.66f, 0.50f);
    static readonly Color Trim = new(1f, 0.99f, 0.96f);
    static readonly Color Rug = new(0.90f, 0.80f, 0.72f);
    static readonly Color RugInner = new(0.95f, 0.88f, 0.81f);
    static readonly Color Sky = new(0.80f, 0.91f, 0.97f);

    public override Color Background => new(0.95f, 0.92f, 0.87f);
    public override Color Ambient => new(0.84f, 0.82f, 0.80f);
    public override float LightIntensity => 0.6f;
    public override Rect Floor => new(-W / 2f, -D / 2f, W, D);

    static readonly Quaternion FromBackWall = Quaternion.LookRotation(Vector3.back);
    static readonly Dictionary<string, Pose> slots = new()
    {
        [RoomSlots.Photo1] = new(new Vector3(0f, 1.42f, D / 2f), FromBackWall),
        [RoomSlots.Photo2] = new(new Vector3(-0.85f, 1.42f, D / 2f), FromBackWall),
        [RoomSlots.Photo3] = new(new Vector3(0.85f, 1.42f, D / 2f), FromBackWall),
        [RoomSlots.NamePlate] = new(new Vector3(0f, 0.93f, D / 2f), FromBackWall),
        [RoomSlots.Statue] = new(new Vector3(-1.35f, 0f, 1.15f), FromBackWall),
        [RoomSlots.Keepsake] = new(new Vector3(1.35f, 0f, 1.15f), FromBackWall),
    };
    public override IReadOnlyDictionary<string, Pose> Slots => slots;

    public override void Build(MemorialRoom room)
    {
        // 바닥 높이는 0. 발 그림자(+1mm)와 겹쳐 깜빡이지 않도록 바닥과 러그는 살짝 아래
        var down = Quaternion.Euler(90f, 0f, 0f);
        room.AddQuad("Floor", new Vector3(0f, -0.008f, -FrontFloor / 2f), down, new Vector2(W, D + FrontFloor), Wood);
        room.AddDisc("Rug", new Vector3(0f, -0.005f, 0f), new Vector2(2.3f, 1.7f), Rug);
        room.AddDisc("RugInner", new Vector3(0f, -0.003f, 0f), new Vector2(2.0f, 1.4f), RugInner);

        // 벽은 안쪽에서만 보이는 한 면짜리라, 카메라가 옆으로 돌아 나가도 가리지 않는다
        AddWall(room, "BackWall", new Vector3(0f, 0f, D / 2f), Quaternion.identity, W, Wall);
        AddWall(room, "LeftWall", new Vector3(-W / 2f, 0f, 0f), Quaternion.LookRotation(Vector3.left), D, SideWall);
        AddWall(room, "RightWall", new Vector3(W / 2f, 0f, 0f), Quaternion.LookRotation(Vector3.right), D, SideWall);

        // 왼쪽 벽 창문
        var windowRot = Quaternion.LookRotation(Vector3.left);
        var c = new Vector3(-W / 2f, 1.45f, 0.1f);
        room.AddQuad("WindowFrame", c + new Vector3(0.004f, 0f, 0f), windowRot, new Vector2(1.16f, 1.16f), Trim);
        foreach (int y in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
                room.AddQuad("WindowPane", c + new Vector3(0.008f, y * 0.265f, z * 0.265f), windowRot, new Vector2(0.49f, 0.49f), Sky);
    }

    static void AddWall(MemorialRoom room, string name, Vector3 bottom, Quaternion rot, float width, Color color)
    {
        // 바닥판이 0보다 살짝 아래라 틈이 보이지 않게 벽도 그만큼 내려 묻는다
        bottom.y -= 0.02f;
        room.AddQuad(name, bottom + Vector3.up * (H / 2f), rot, new Vector2(width, H), color);
        room.AddQuad(name + "Trim", bottom + Vector3.up * 0.06f - rot * Vector3.forward * 0.004f, rot, new Vector2(width, 0.12f), Trim);
    }
}