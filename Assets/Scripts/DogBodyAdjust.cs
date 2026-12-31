// 27일차: 강아지 부위 조절값과 저장.
// job 폴더(같은 폴더에 job.json이 있음)의 모델은 job.json "bodyAdjust"에, 그 밖의 모델은 GLB 옆 {이름}.adjust.json에 저장한다.
using System;
using System.IO;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Scripting;

/// <summary>부위 조절값. 사용자가 고른 값을 그대로 담고, 모델별 제한은 쓸 때 DogTailLimits로 건다</summary>
[Preserve]
public class DogBodyAdjust
{
    [JsonProperty("version")] public int Version = 1;
    /// <summary>꼬리 들기 (도, + = 위). 첫 꼬리 뼈 회전</summary>
    [JsonProperty("tailLift")] public float TailLift;
    /// <summary>꼬리 말림 합계 (도, + = 위·앞으로). 꼬리 뼈 전체에 나눠 건다</summary>
    [JsonProperty("tailCurl")] public float TailCurl;
    /// <summary>꼬리 뼈 간격 배율 (1 = 원래)</summary>
    [JsonProperty("tailLength")] public float TailLength = 1f;

    /// <summary>머리 크기 배율 (1 = 원래). 범위는 쓸 때 HeadPart가 건다</summary>
    [JsonProperty("headSize"), JsonConverter(typeof(ScaleConverter))] public float HeadSize = 1f;
    /// <summary>다리 비율 (1 = 원래). 범위와 0.05 단위는 쓸 때 LegPart가 건다</summary>
    [JsonProperty("legRatio"), JsonConverter(typeof(ScaleConverter))] public float LegRatio = 1f;

    /// <summary>꼬리 값만 꺼내거나 바꾼다. 다른 부위의 값은 그대로 (파일에는 위의 세 칸으로 저장)</summary>
    [JsonIgnore]
    public TailAdjust Tail
    {
        get => new(TailLift, TailCurl, TailLength);
        set => (TailLift, TailCurl, TailLength) = (value.Lift, value.Curl, value.Length);
    }

    public DogBodyAdjust Clone() => (DogBodyAdjust)MemberwiseClone();

    /// <summary>모든 부위의 값이 같음 ("저장 안 됨" 표시용). 새 부위의 값을 넣으면 여기에도 넣는다. 꼬리 계산은 TailAdjust.SameAs를 쓴다</summary>
    public bool SameAs(DogBodyAdjust o) => Tail.SameAs(o.Tail) && HeadSize.Equals(o.HeadSize) && LegRatio.Equals(o.LegRatio);
}

/// <summary>배율을 읽는다. 숫자가 아니면 1. 기본 방식은 이 값 하나 때문에 job.json 전체를 읽지 못한다</summary>
[Preserve]
public sealed class ScaleConverter : JsonConverter
{
    [Preserve] public ScaleConverter() { }

    public override bool CanConvert(Type type) => type == typeof(float);

    public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
    {
        var token = JToken.Load(reader);
        if (token.Type is not (JTokenType.Integer or JTokenType.Float)) return 1f;
        float v = (float)token;
        return float.IsNaN(v) || float.IsInfinity(v) ? 1f : v;
    }

    public override bool CanWrite => false;
    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();
}

public static class DogBodyAdjustStore
{
    const string Tag = "[DogBodyAdjust]";

    /// <summary>GLB 옆 파일 경로 (job 폴더 밖 모델용)</summary>
    public static string SidecarPath(string modelPath) => Path.ChangeExtension(modelPath, ".adjust.json");

    static string JobFileFor(string modelPath)
    {
        var file = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath)), DogCreationJob.FileName);
        return File.Exists(file) ? file : null;
    }

    /// <summary>저장된 값. 없거나 읽지 못하면 기본값 (조절 없음)</summary>
    public static DogBodyAdjust Load(string modelPath)
    {
        try
        {
            var jobFile = JobFileFor(modelPath);
            if (jobFile != null) return DogCreationJob.Load(jobFile).BodyAdjust ?? new DogBodyAdjust();
            var sidecar = SidecarPath(modelPath);
            if (File.Exists(sidecar))
                return JsonConvert.DeserializeObject<DogBodyAdjust>(File.ReadAllText(sidecar)) ?? new DogBodyAdjust();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"{Tag} 조절값을 읽지 못해 조절 없이 보여 줍니다 ({modelPath}): {e.Message}");
        }
        return new DogBodyAdjust();
    }

    /// <summary>저장하고 저장한 파일 경로를 돌려준다. 실패하면 예외</summary>
    public static string Save(string modelPath, DogBodyAdjust value)
    {
        var jobFile = JobFileFor(modelPath);
        if (jobFile != null)
        {
            // 다른 값을 덮어쓰지 않도록 지금 파일을 새로 읽어 bodyAdjust만 바꾼다
            var job = DogCreationJob.Load(jobFile);
            job.BodyAdjust = value.Clone();
            job.Save();
            return jobFile;
        }
        var sidecar = SidecarPath(modelPath);
        AtomicFile.WriteAllText(sidecar, JsonConvert.SerializeObject(value, Formatting.Indented));
        return sidecar;
    }
}
