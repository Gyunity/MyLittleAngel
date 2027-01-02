// 마지막으로 정확히 계산한 꼬리 결과 하나를 강아지 폴더에 남겨, 다음에 불러올 때 계산을 기다리지 않는다.
// 파일은 tail-result.json (자리와 읽기·쓰기는 TailModelFile).
// 모델 파일 내용, 계산 기준, 고른 꼬리 값, 몸 모양(TailLimitBody.Key의 글)이 모두 같을 때만 쓴다. 하나라도 다르거나 깨졌으면 버리고 새로 계산한다.
// 몸 모양은 글로만 견주므로 몸을 바꾸는 부위가 늘어도 이 파일은 고치지 않는다. 숫자는 폰의 언어 설정과 관계없는 글로 적는다 (무한대도 적을 수 있음).
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class TailResultCache
{
    /// <summary>결과를 구하는 방법이나 아래 형식을 바꾸면 1 올린다. 꼬리 한계 자체를 바꾸면 TailLimitCache.Rules를 올린다 (이 파일도 함께 버려진다)</summary>
    private const int Rules = 1;

    [Preserve]
    private class Saved
    {
        [JsonProperty("model")] public string Model;
        [JsonProperty("basis")] public string Basis;
        /// <summary>고른 꼬리 값 (들기 말림 길이)</summary>
        [JsonProperty("tail")] public string Tail;
        /// <summary>몸 모양. 원래와 다른 값만 적은 글 (TailLimitBody.Key)</summary>
        [JsonProperty("body")] public string Body;
        /// <summary>안 닿게 줄인 꼬리 값</summary>
        [JsonProperty("value")] public string Value;
        [JsonProperty("wagScale")] public string WagScale;
        [JsonProperty("ratio")] public string Ratio;
        [JsonProperty("legTooClose")] public bool LegTooClose;
        [JsonProperty("closest")] public SavedHit Closest;
        [JsonProperty("blocked")] public SavedHit Blocked;
        /// <summary>위 내용 전체의 해시. 고쳐졌거나 깨졌는지 본다</summary>
        [JsonProperty("check")] public string Check;
    }

    [Preserve]
    private class SavedHit
    {
        [JsonProperty("pose")] public string Pose;
        [JsonProperty("distance")] public string Distance;
        [JsonProperty("at")] public int[] At;   // 꼬리 스킨, 꼬리 정점, 몸 스킨, 몸 정점
    }

    private readonly string basis;
    private readonly TailModelFile file;
    private readonly object gate = new();
    private Saved next;          // 아직 쓰지 않은 가장 새 결과
    private bool writing;

    public string FilePath => file.FilePath;
    public bool Exists => System.IO.File.Exists(FilePath);
    /// <summary>뒤에서 쓰는 중</summary>
    public bool IsWriting { get { lock (gate) return writing; } }

    /// <param name="basis">계산에 쓰는 모든 설정을 적은 글</param>
    public TailResultCache(string modelPath, string basis)
    {
        this.basis = $"rules {TailLimitCache.Rules}/{Rules}; {basis}";
        file = new TailModelFile(modelPath, "tail-result");
    }

    /// <summary>이 값과 몸으로 계산해 둔 결과. 없거나 다르거나 깨졌으면 null. 뒤에서 부른다</summary>
    public (TailLimitSolver.Result result, bool legTooClose)? Find(TailAdjust tail, string body)
    {
        try
        {
            if (file.Read() is not { } text) return null;
            var s = JsonConvert.DeserializeObject<Saved>(text);
            if (s == null || s.Check != CheckOf(s)) throw new FormatException("내용이 맞지 않습니다");
            if (s.Basis != basis || s.Body != body || s.Tail != Write(tail)) return null;
            if (file.ModelHash == null) file.HashModel();   // 큰 파일을 읽으므로 다른 것이 모두 같을 때만
            if (s.Model != file.ModelHash) return null;
            var result = new TailLimitSolver.Result
            {
                Value = ReadTail(s.Value), WagScale = Read(s.WagScale), Ratio = Read(s.Ratio), Closest = ReadHit(s.Closest), Blocked = ReadHit(s.Blocked),
            };
            if (!(result.WagScale is >= 0f and <= 1f) || !(result.Ratio >= 0f)) throw new FormatException("값이 범위를 벗어났습니다");
            Debug.Log($"[TailResultCache] 저장된 꼬리 결과를 씁니다: {FilePath}");
            return (result, s.LegTooClose);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TailResultCache] 저장된 꼬리 결과를 쓸 수 없어 새로 구합니다: {e.Message}");
            return null;
        }
    }

    /// <summary>뒤에서 저장한다. 쓰는 동안 여러 번 부르면 마지막 것만 남는다</summary>
    public void Save(TailAdjust tail, string body, TailLimitSolver.Result r, bool legTooClose)
    {
        var s = new Saved
        {
            Basis = basis, Tail = Write(tail), Body = body, Value = Write(r.Value), WagScale = Write(r.WagScale), Ratio = Write(r.Ratio),
            LegTooClose = legTooClose, Closest = Write(r.Closest), Blocked = Write(r.Blocked),
        };
        lock (gate)
        {
            next = s;
            if (writing) return;
            writing = true;
        }
        Task.Run(WriteLatest);
    }

    private void WriteLatest()
    {
        while (true)
        {
            Saved s;
            lock (gate)
            {
                (s, next) = (next, null);
                if (s == null) { writing = false; return; }
            }
            try
            {
                if (file.ModelHash == null) file.HashModel();
                s.Model = file.ModelHash;
                s.Check = CheckOf(s);
                file.Write(JsonConvert.SerializeObject(s));
            }
            catch (Exception e) { Debug.LogWarning($"[TailResultCache] 꼬리 결과를 저장하지 못했습니다 (다음에 다시 구함): {e.Message}"); }
        }
    }

    private static string CheckOf(Saved s)
    {
        string check = s.Check;
        s.Check = null;
        var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(s));
        s.Check = check;
        using var md5 = MD5.Create();
        return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "");
    }

    // G9: 다시 읽었을 때 비트까지 같은 값이 나오는 자릿수
    private static string Write(float v) => v.ToString("G9", CultureInfo.InvariantCulture);
    private static float Read(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Write(TailAdjust v) => $"{Write(v.Lift)} {Write(v.Curl)} {Write(v.Length)}";

    private static TailAdjust ReadTail(string s)
    {
        var v = Array.ConvertAll(s.Split(' '), Read);
        if (v.Length != 3 || !Array.TrueForAll(v, float.IsFinite)) throw new FormatException("꼬리 값이 아닙니다");
        return new TailAdjust(v[0], v[1], v[2]);
    }

    private static SavedHit Write(DogTailClearance.Hit h) => new()
    {
        Pose = h.Pose, Distance = Write(h.Distance), At = new[] { h.Tail.skin, h.Tail.index, h.Body.skin, h.Body.index },
    };

    private static DogTailClearance.Hit ReadHit(SavedHit h) => new()
    {
        Pose = h.Pose, Distance = Read(h.Distance), Tail = (h.At[0], h.At[1]), Body = (h.At[2], h.At[3]),
    };
}
