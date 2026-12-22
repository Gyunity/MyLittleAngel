// 12/22: 꼬리 수정(tail-detach)·이미지 프롬프트(v3h) 시험 세트.
// Meshy Debug 단계별 탭에서 만든 image-to-image 결과를 persistentDataPath/trials/{폴더}/view_n.png + trial.json으로 저장.
// 파이프라인 job 폴더(dogs/)는 건드리지 않음. 저장할 때 정답표(Docs/tail-check-answers.csv)에 정답 빈 후보 줄을 덧붙임.
// Tail Check Test 창이 trial/{폴더} 세트로 읽고, 원본과 나란히 보여 주며, 사용자 판정을 trial.json에 적음.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace MyLittleAngel.Creation.EditorTools
{
    /// <summary>trial.json. 판정 칸은 사용자가 Tail Check Test 창에서 고름 (빈 문자열 = 아직 안 봄)</summary>
    [Serializable]
    public class TailTrial
    {
        public const string KindRegen = "regen";   // job 사진으로 리깅용 이미지를 새로 만듦 (v3f 재생성, v3h 등)
        public const string KindEdit = "edit";     // 이전 image-to-image 작업을 고침 (input_task_id, tail-detach 등)

        [JsonProperty("created")] public string Created;
        [JsonProperty("kind")] public string Kind;
        [JsonProperty("sourceJob")] public string SourceJob;          // 사진을 가져온 job (dogs/{id})
        [JsonProperty("prompt")] public string Prompt;                // 리깅용 프롬프트 또는 수정 프롬프트 버전
        [JsonProperty("imageModel")] public string ImageModel;
        [JsonProperty("taskId")] public string TaskId;
        [JsonProperty("inputTaskId")] public string InputTaskId;      // edit만
        [JsonProperty("baseTrial")] public string BaseTrial;          // edit의 입력이 된 trial 폴더 이름 (있으면)
        [JsonProperty("photos")] public List<string> Photos;          // regen만: 보낸 사진 (job 기준 상대 경로)
        [JsonProperty("images")] public List<string> Images = new();  // 이 폴더 안 파일 이름 (view_1.png …)

        // ---- 사용자 판정 (Tail Check Test 창에서 고름) ----
        /// <summary>regen: 이 이미지의 꼬리가 몸에 닿았나 ("닿음" / "안 닿음")</summary>
        [JsonProperty("verdictTouching")] public string VerdictTouching = "";
        /// <summary>edit: 수정 뒤 꼬리 모양 ("유지" / "변형")</summary>
        [JsonProperty("verdictShape")] public string VerdictShape = "";
        /// <summary>edit: 수정 뒤 꼬리가 몸에서 ("떨어짐" / "안 떨어짐")</summary>
        [JsonProperty("verdictSeparated")] public string VerdictSeparated = "";
        [JsonProperty("verdictNote")] public string VerdictNote = "";

        [JsonIgnore] public string Dir;
        [JsonIgnore] public string Folder => Path.GetFileName(Dir);
        [JsonIgnore] public string SetName => TailTrials.SetPrefix + Folder;
        [JsonIgnore] public bool IsEdit => Kind == KindEdit;
        /// <summary>정답표·시험 창 prompt 칸 (예: "v3f 재생성", "tail-detach")</summary>
        [JsonIgnore] public string PromptLabel => IsEdit ? Prompt : $"{Prompt} 재생성";
    }

    public static class TailTrials
    {
        public const string SetPrefix = "trial/";
        public const string FileName = "trial.json";
        public static string Root => Path.Combine(Application.persistentDataPath, "trials");
        static string AnswersPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Docs", "tail-check-answers.csv"));

        /// <summary>새 폴더 이름: {시각}_{job}_{프롬프트}</summary>
        public static string NewDir(string sourceJob, string prompt)
        {
            var name = $"{DateTime.Now:yyyyMMdd-HHmmss}_{sourceJob}_{prompt}";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            return Path.Combine(Root, name);
        }

        public static void Save(TailTrial t)
        {
            Directory.CreateDirectory(t.Dir);
            File.WriteAllText(Path.Combine(t.Dir, FileName), JsonConvert.SerializeObject(t, Formatting.Indented), new UTF8Encoding(false));
        }

        public static TailTrial Load(string dir)
        {
            var path = Path.Combine(dir, FileName);
            if (!File.Exists(path)) return null;
            try
            {
                var t = JsonConvert.DeserializeObject<TailTrial>(File.ReadAllText(path));
                if (t == null) return null;
                t.Dir = dir;
                t.Images ??= new();
                t.VerdictTouching ??= "";
                t.VerdictShape ??= "";
                t.VerdictSeparated ??= "";
                t.VerdictNote ??= "";
                return t;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TailTrial] {path} 읽기 실패: {e.Message}");
                return null;
            }
        }

        public static List<TailTrial> All()
        {
            if (!Directory.Exists(Root)) return new();
            return Directory.GetDirectories(Root).OrderBy(d => d).Select(Load).Where(t => t != null).ToList();
        }

        public static TailTrial Find(string folder) =>
            string.IsNullOrEmpty(folder) ? null : Load(Path.Combine(Root, folder));

        /// <summary>시험 창·정답표 이미지 경로 (persistentDataPath 기준)</summary>
        public static List<string> RelImages(TailTrial t) => t.Images.Select(n => $"trials/{t.Folder}/{n}").ToList();

        /// <summary>정답표에 정답 빈 후보 줄을 덧붙임 (같은 set이 있으면 그대로). 다른 줄은 건드리지 않고 BOM 유지</summary>
        public static void AppendAnswerCandidate(TailTrial t)
        {
            try
            {
                var set = t.SetName;
                string text = File.Exists(AnswersPath) ? File.ReadAllText(AnswersPath, Encoding.UTF8).TrimStart('\uFEFF') : "set,dog,prompt,answer,note,images\r\n";
                var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                if (lines.Skip(1).Any(l => l.StartsWith(set + ",", StringComparison.Ordinal))) return;
                var dog = DogOf(lines, t.SourceJob);
                var note = t.IsEdit
                    ? $"후보 ({DateTime.Now:MM/dd}): {t.SourceJob} {(t.BaseTrial != null ? $"trial {t.BaseTrial}" : $"작업 {t.InputTaskId}")}에 {t.Prompt}"
                    : $"후보 ({DateTime.Now:MM/dd}): {t.SourceJob} 사진으로 {t.Prompt} 재생성";
                var row = string.Join(",", new[] { set, dog, t.PromptLabel, "", note, string.Join(";", RelImages(t)) }.Select(Csv));
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var body = text.TrimEnd('\r', '\n') + nl + row + nl;
                File.WriteAllText(AnswersPath, body, new UTF8Encoding(true));
            }
            catch (IOException e)
            {
                Debug.LogWarning($"[TailTrial] 정답표 후보 줄 추가 실패 ({e.Message}). 엑셀에서 열어 두었으면 닫고 Tail Check Test의 '정답표에 없는 세트 추가'를 누르면 됨");
            }
        }

        /// <summary>정답표에서 원본 job의 dog 칸</summary>
        static string DogOf(string[] lines, string job)
        {
            foreach (var l in lines.Skip(1))
            {
                if (!l.StartsWith(job + ",", StringComparison.Ordinal)) continue;
                var f = l.Split(',');
                return f.Length > 1 ? f[1].Trim('"') : "";
            }
            return "";
        }

        static string Csv(string s)
        {
            s ??= "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }
}
