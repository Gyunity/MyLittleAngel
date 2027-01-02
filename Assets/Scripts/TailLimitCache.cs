// 29일차: TailLimitSolver가 미리 구한 들기별 최대 말림을 강아지 폴더에 남겨, 다음에 Adjust를 열 때 바로 쓴다.
// 파일은 tail-limits.json (자리와 읽기·쓰기는 TailModelFile).
// 모델 파일 내용이나 계산 기준(안전 거리, 흔들기, 걷기·멈춤 설정 등)이 다르면 쓰지 않고 새로 구한다. 지워도 다시 만들어진다.
// 파일 읽기와 쓰기는 모두 뒤에서(다른 스레드) 부른다.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class TailLimitCache
{
    /// <summary>꼬리 한계를 구하는 방법(코드)을 바꾸면 1 올린다. 저장된 값을 모두 다시 구하게 된다</summary>
    private const int Rules = 1;

    [Preserve]
    private class Saved
    {
        [JsonProperty("model")] public string Model;
        [JsonProperty("basis")] public string Basis;
        /// <summary>[들기 칸, 길이 칸, 들기, 말림, 길이]</summary>
        [JsonProperty("cells")] public List<float[]> Cells;
    }

    private const string FileName = "tail-limits";

    private readonly string basis;
    private readonly TailModelFile file;

    public string FilePath => file.FilePath;

    /// <param name="basis">계산에 쓰는 모든 설정을 적은 글. 하나라도 다르면 저장된 값을 쓰지 않는다</param>
    public TailLimitCache(string modelPath, string basis)
    {
        this.basis = $"rules {Rules}; {basis}";
        file = new TailModelFile(modelPath, FileName);
    }

    public static string PathFor(string modelPath) => TailModelFile.PathFor(modelPath, FileName);

    /// <summary>저장된 칸. 없거나 기준이 다르거나 읽지 못하면 빈 목록</summary>
    public Dictionary<(int lift, int length), TailAdjust> Load()
    {
        var cells = new Dictionary<(int, int), TailAdjust>();
        try
        {
            file.HashModel();
            if (file.Read() is not { } text) return cells;
            var saved = JsonConvert.DeserializeObject<Saved>(text);
            if (saved?.Cells == null || saved.Model != file.ModelHash || saved.Basis != basis)
            {
                Debug.Log("[TailLimitCache] 모델이나 계산 기준이 바뀌어 꼬리 한계를 새로 구합니다");
                return cells;
            }
            foreach (var c in saved.Cells)
                if (c is { Length: 5 } && Array.TrueForAll(c, float.IsFinite))
                    cells[((int)c[0], (int)c[1])] = new TailAdjust(c[2], c[3], c[4]);
            Debug.Log($"[TailLimitCache] 저장된 꼬리 한계 {cells.Count}칸을 씁니다: {FilePath}");
        }
        catch (Exception e)
        {
            cells.Clear();
            Debug.LogWarning($"[TailLimitCache] 저장된 꼬리 한계를 읽지 못해 새로 구합니다: {e.Message}");
        }
        return cells;
    }

    public void Save(Dictionary<(int lift, int length), TailAdjust> cells)
    {
        try
        {
            if (file.ModelHash == null) return;
            var saved = new Saved { Model = file.ModelHash, Basis = basis, Cells = new() };
            foreach (var (key, v) in cells)
                saved.Cells.Add(new[] { key.lift, key.length, v.Lift, v.Curl, v.Length });
            file.Write(JsonConvert.SerializeObject(saved));
        }
        catch (Exception e) { Debug.LogWarning($"[TailLimitCache] 꼬리 한계를 저장하지 못했습니다 (다음에 다시 구함): {e.Message}"); }
    }
}
