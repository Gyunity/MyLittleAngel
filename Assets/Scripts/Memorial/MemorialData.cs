// 28일차: 우리 아이 방에 저장하는 값 (이름, 테마, 물건 목록). 파이프라인이 쓰는 job.json과 따로 둔다.
// job 폴더의 모델은 같은 폴더의 memorial.json, 그 밖의 모델은 GLB 옆 {이름}.memorial.json.
// 모르는 종류의 물건과 모르는 칸도 읽은 그대로 다시 저장한다 (새 버전에서 만든 방을 예전 버전이 망가뜨리지 않게).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Scripting;

[Preserve]
public class MemorialItem
{
    /// <summary>물건 종류 (MemorialItems에 만드는 코드가 있음)</summary>
    [JsonProperty("type")] public string Type;
    /// <summary>방 안의 자리 이름 (RoomSlots)</summary>
    [JsonProperty("slot")] public string Slot;
    /// <summary>사진 등 파일. memorial.json이 있는 폴더 기준 상대 경로</summary>
    [JsonProperty("file", NullValueHandling = NullValueHandling.Ignore)] public string File;
    /// <summary>사진을 시계 방향으로 돌린 각도 (0, 90, 180, 270). 파일은 그대로 둔다</summary>
    [JsonProperty("rotate", DefaultValueHandling = DefaultValueHandling.Ignore)] public int Rotate;
    /// <summary>돌린 뒤의 사진에서 보이는 부분 [x, y, 폭, 높이] (0~1, 왼쪽 위 원점). 없으면 전체</summary>
    [JsonProperty("crop", NullValueHandling = NullValueHandling.Ignore)] public float[] Crop;
    [JsonExtensionData] public IDictionary<string, JToken> Extra;
}

[Preserve]
public class MemorialData
{
    [JsonProperty("version")] public int Version = 1;
    /// <summary>이름표에 쓰는 이름. 없으면 기본 문구</summary>
    [JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)] public string Name;
    [JsonProperty("theme")] public string Theme = RoomTheme.DefaultId;
    [JsonProperty("items")] public List<MemorialItem> Items = new();
    [JsonExtensionData] public IDictionary<string, JToken> Extra;

    /// <summary>File의 기준 폴더 (저장하지 않음)</summary>
    [JsonIgnore] public string Dir { get; private set; }

    public static string PathFor(string modelPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(modelPath));
        return File.Exists(Path.Combine(dir, DogCreationJob.FileName))
            ? Path.Combine(dir, "memorial.json")
            : Path.ChangeExtension(Path.GetFullPath(modelPath), ".memorial.json");
    }

    /// <summary>저장된 방. 없거나 읽지 못하면 기본 방 (만들 때 쓴 첫 사진 + 이름표). 파일은 만들지 않는다</summary>
    public static MemorialData Load(string modelPath)
    {
        var file = PathFor(modelPath);
        MemorialData data = null;
        bool broken = false;
        try
        {
            if (File.Exists(file)) data = JsonConvert.DeserializeObject<MemorialData>(File.ReadAllText(file));
        }
        catch (Exception e)
        {
            broken = true;
            Debug.LogWarning($"[MemorialData] 방을 읽지 못해 기본 방으로 보여 줍니다 ({file}): {e.Message}");
        }
        data ??= Default(modelPath);
        data.Items ??= new();
        data.Dir = Path.GetDirectoryName(file);
        data.broken = broken;
        return data;
    }

    /// <summary>만들 때 쓴 첫 사진의 상대 경로. 없으면 null</summary>
    public static string CreationPhoto(string modelPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(modelPath));
        if (!File.Exists(Path.Combine(dir, DogCreationJob.FileName)) || !Directory.Exists(Path.Combine(dir, "input"))) return null;
        return Directory.GetFiles(Path.Combine(dir, "input"), "photo_*.jpg").OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => "input/" + Path.GetFileName(p)).FirstOrDefault();
    }

    static MemorialData Default(string modelPath)
    {
        return new MemorialData
        {
            Items =
            {
                new MemorialItem { Type = MemorialItems.Photo, Slot = RoomSlots.Photo1, File = CreationPhoto(modelPath) },
                new MemorialItem { Type = MemorialItems.NamePlate, Slot = RoomSlots.NamePlate },
            }
        };
    }

    bool broken;   // 읽지 못한 파일이 있음 → 덮어쓰기 전에 남겨 둔다

    public void Save(string modelPath)
    {
        var file = PathFor(modelPath);
        if (broken && File.Exists(file)) File.Copy(file, $"{file}.{DateTime.Now:yyyyMMdd-HHmmss}.bak", true);
        AtomicFile.WriteAllText(file, JsonConvert.SerializeObject(this, Formatting.Indented));
        broken = false;
    }
}