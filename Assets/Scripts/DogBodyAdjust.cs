// 27일차: 강아지 부위 조절값과 저장.
// job 폴더(같은 폴더에 job.json이 있음)의 모델은 job.json "bodyAdjust"에, 그 밖의 모델은 GLB 옆 {이름}.adjust.json에 저장한다.
using System;
using System.IO;
using MyLittleAngel.Creation.Pipeline;
using Newtonsoft.Json;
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

    /// <summary>말린 꼬리 추천값. 곧은 꼬리는 들기 40·말림 123 (12/24 포메 6c5c에서 고름)이고, 이미 위로 올라간 꼬리일수록
    /// 비율대로 줄여 60도부터는 원래 모양 그대로 둔다. 몸에 닿는 만큼은 거리 한계가 더 줄인다</summary>
    /// <param name="tailElevation">조절 전 꼬리 방향 (도, 0 = 뒤, 90 = 위, 음수 = 아래)</param>
    public static DogBodyAdjust Recommended(float tailElevation)
    {
        float k = 1f - Mathf.Clamp01(tailElevation / 60f);
        return new() { TailLift = Mathf.Round(40f * k), TailCurl = Mathf.Round(123f * k) };
    }

    public DogBodyAdjust Clone() => (DogBodyAdjust)MemberwiseClone();

    public bool SameAs(DogBodyAdjust o) =>
        TailLift.Equals(o.TailLift) && TailCurl.Equals(o.TailCurl) && TailLength.Equals(o.TailLength);
}

/// <summary>꼬리 뼈 수로 정하는 꼬리 조절 제한</summary>
public readonly struct DogTailLimits
{
    public const float MinLift = -20f, MaxLift = 60f;
    public const float MaxCurlTotal = 135f;
    public const float MinLength = 0.7f, MaxLength = 1.3f;

    public readonly int BoneCount;
    /// <summary>뼈 하나에 걸 수 있는 최대 말림 (도)</summary>
    public readonly float CurlPerBone;

    public DogTailLimits(int boneCount)
    {
        BoneCount = boneCount;
        CurlPerBone = boneCount >= 3 ? 45f : boneCount == 2 ? 30f : 0f;
    }

    public bool CanLift => BoneCount >= 1;
    public bool CanCurl => BoneCount >= 2;
    public bool CanLength => BoneCount >= 2;   // 뼈 사이 간격이 있어야 함
    public float MaxCurl => Mathf.Min(MaxCurlTotal, CurlPerBone * BoneCount);

    public float Lift(DogBodyAdjust a) => CanLift ? Clamp(a.TailLift, MinLift, MaxLift, 0f) : 0f;
    public float Curl(DogBodyAdjust a) => CanCurl ? Clamp(a.TailCurl, 0f, MaxCurl, 0f) : 0f;
    public float Length(DogBodyAdjust a) => CanLength ? Clamp(a.TailLength, MinLength, MaxLength, 1f) : 1f;

    // 파일에 NaN이 들어 있어도 뼈가 깨지지 않게 기본값으로
    static float Clamp(float v, float min, float max, float fallback) =>
        float.IsNaN(v) ? fallback : Mathf.Clamp(v, min, max);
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
