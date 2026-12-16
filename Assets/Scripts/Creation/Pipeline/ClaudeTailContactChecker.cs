#if UNITY_EDITOR // 키를 프로젝트 루트 .env에서 읽으므로 에디터 전용. 출시 단계에서는 서버 프록시로 옮김 (Docs/day6-plan.md)
// 6일차: Claude Haiku 5.5로 꼬리 붙음 판단. 정면·옆·뒤 이미지를 한 요청에 보내고 JSON {touching, reason}으로 받음.
// 유료 호출: 이 클래스를 만들기만 해서는 호출하지 않음. CheckAsync를 부를 때만 1회 요청 (자동 재시도 없음).
// 모델·가격 출처 (12/16 확인): https://platform.claude.com/docs/en/models/haiku-5-5/overview
// 요청 형식 출처: https://platform.claude.com/docs/en/build-with-claude/structured-outputs , .../build-with-claude/vision
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace MyLittleAngel.Creation.Pipeline
{
    /// <summary>판단 실패 (키 없음, HTTP 오류, 거절, 형식 오류). 파이프라인은 이 예외를 기록하고 수정 없이 진행</summary>
    public sealed class TailCheckException : Exception
    {
        public readonly int Status;
        public TailCheckException(string message, int status = 0) : base(message) => Status = status;
    }

    /// <summary>1회 판단의 상세 (시험 도구용): 결과 + 실제 토큰·비용</summary>
    public sealed class TailCheckOutcome
    {
        public TailContactResult Result;
        public long InputTokens, OutputTokens;
        public double CostUsd;
        public string StopReason;
        public string RawText;
        public double Seconds;
    }

    public sealed class ClaudeTailContactChecker : ITailContactChecker
    {
        // ---------- 모델·가격 (공식 문서 값, 12/16) ----------
        public const string Model = "claude-haiku-5-5";
        public const string ApiUrl = "https://api.anthropic.com/v1/messages";
        public const string ApiVersion = "2026-10-21";
        public const string KeyName = "ANTHROPIC_API_KEY";
        /// <summary>$ / 1M 토큰. 프롬프트 10만 토큰 이하 구간 (판단 1회는 수천 토큰)</summary>
        public const double InputUsdPerMTok = 0.10, OutputUsdPerMTok = 0.50;
        /// <summary>Haiku 5.5 기본값도 medium이지만 명시 (기본값이 바뀌어도 결과가 흔들리지 않게)</summary>
        public const string Effort = "medium";
        /// <summary>생각(adaptive thinking) + JSON 답이 들어갈 여유</summary>
        public const int MaxTokens = 4096;
        public const int TimeoutSec = 120;

        // ---------- 판단 프롬프트 (원문은 Docs/day6-plan.md에도 있음. 바꾸면 PromptVersion도 올리고 문서도 같이) ----------
        public const string PromptVersion = "tc-v1";

        public const string SystemPrompt =
"You inspect reference images of a dog before they are turned into a rigged 3D model. " +
"Report only one defect: whether the tail touches the body. Ignore everything else (style, colors, anatomy, background).";

        public const string QuestionPrompt =
@"The images above show the same dog from different angles (front, side, back; the order may vary).

Question: in any of the images, does the tail, or any hair or fur of the tail, touch or lie on the dog's back, hips or hind legs?

- touching = true if, in at least one image, some part of the tail (including its long fur or plume) has no visible background between it and the back, hips or hind legs.
- touching = false if, in every image where the tail is visible, the background is clearly visible between the whole tail, fur included, and the body.
- The base of the tail, where it grows out of the body, does not count as touching.
- If the tail is hidden behind the body in one image, judge from the images where it is visible.

reason: one short sentence in Korean that names the image and the part, for example ""옆 이미지에서 꼬리 털 끝이 엉덩이에 닿음"" or ""모든 이미지에서 꼬리와 등 사이에 틈이 보임"".";

        static readonly JObject OutputSchema = JObject.Parse(@"{
  ""type"": ""object"",
  ""properties"": {
    ""touching"": { ""type"": ""boolean"" },
    ""reason"": { ""type"": ""string"" }
  },
  ""required"": [""touching"", ""reason""],
  ""additionalProperties"": false
}");

        public string Name => Model;

        /// <summary>요청·응답 한 줄 로그 (키와 이미지 데이터는 남기지 않음)</summary>
        public bool Verbose = true;

        // ---------- 키 ----------

        public static string EnvPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".env"));

        /// <summary>루트 .env의 ANTHROPIC_API_KEY. 호출하지 않고 있는지만 확인할 때도 씀</summary>
        public static bool TryGetKey(out string key, out string error)
        {
            key = null;
            var path = EnvPath;
            if (!File.Exists(path))
            {
                error = $"API 키 없음: 프로젝트 루트 .env 파일이 없습니다 ({path}). .env에 {KeyName}=... 한 줄을 넣어 주세요 (커밋하지 않음).";
                return false;
            }
            var re = new Regex(@"^\s*" + KeyName + @"\s*=\s*(.*)\s*$");
            foreach (var raw in File.ReadAllLines(path))
            {
                var m = re.Match(raw.TrimStart('﻿'));
                if (!m.Success) continue;
                key = m.Groups[1].Value.Trim().Trim('"', '\'').Trim();
                break;
            }
            if (string.IsNullOrEmpty(key))
            {
                error = $"API 키 없음: .env에 {KeyName}가 없거나 비어 있습니다 ({path}). {KeyName}=... 한 줄을 넣어 주세요.";
                return false;
            }
            error = null;
            return true;
        }

        // ---------- 판단 ----------

        public async Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
            => (await CheckDetailedAsync(imagePaths, ct)).Result;

        /// <summary>유료 호출 1회. 실패하면 TailCheckException</summary>
        public async Task<TailCheckOutcome> CheckDetailedAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
        {
            if (imagePaths == null || imagePaths.Count == 0) throw new TailCheckException("이미지가 없습니다.");
            if (!TryGetKey(out var key, out var keyError)) throw new TailCheckException(keyError, 401);

            var body = BuildRequest(imagePaths);
            var payload = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));

            var sw = Stopwatch.StartNew();
            using var req = new UnityWebRequest(ApiUrl, "POST");
            req.uploadHandler = new UploadHandlerRaw(payload) { contentType = "application/json" };
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("x-api-key", key);
            req.SetRequestHeader("anthropic-version", ApiVersion);
            req.timeout = TimeoutSec;

            if (Verbose) Debug.Log($"[TailCheck] POST {Model} 이미지 {imagePaths.Count}장 ({payload.Length / 1024}KB), 프롬프트 {PromptVersion}");
            using (ct.Register(() => { try { req.Abort(); } catch { /* 이미 끝남 */ } }))
                await req.SendWebRequest();
            ct.ThrowIfCancellationRequested();

            var status = (int)req.responseCode;
            var text = req.downloadHandler?.text;
            if (req.result == UnityWebRequest.Result.ConnectionError || status == 0)
                throw new TailCheckException($"전송 오류: {req.error}");
            if (status < 200 || status >= 300)
                throw new TailCheckException(DescribeHttpError(status, text), status);

            var outcome = ParseResponse(text);
            outcome.Seconds = sw.Elapsed.TotalSeconds;
            if (Verbose)
                Debug.Log($"[TailCheck] → {outcome.Result} (입력 {outcome.InputTokens}, 출력 {outcome.OutputTokens}토큰, ${outcome.CostUsd:0.00000}, {outcome.Seconds:0.0}s)");
            return outcome;
        }

        static JObject BuildRequest(IReadOnlyList<string> imagePaths)
        {
            var content = new JArray();
            for (int i = 0; i < imagePaths.Count; i++)
            {
                var path = imagePaths[i];
                if (!File.Exists(path)) throw new TailCheckException($"이미지 파일 없음: {path}");
                // 이미지마다 앞에 이름표 (vision 문서: 여러 장일 때 Image 1:, Image 2: 로 구분)
                content.Add(new JObject { ["type"] = "text", ["text"] = $"Image {i + 1}:" });
                content.Add(new JObject
                {
                    ["type"] = "image",
                    ["source"] = new JObject
                    {
                        ["type"] = "base64",
                        ["media_type"] = MediaType(path),
                        ["data"] = Convert.ToBase64String(File.ReadAllBytes(path)),
                    },
                });
            }
            content.Add(new JObject { ["type"] = "text", ["text"] = QuestionPrompt });

            // temperature·top_p·top_k는 보내지 않음 (Haiku 5.5 문서: Omit). thinking은 기본 adaptive
            return new JObject
            {
                ["model"] = Model,
                ["max_tokens"] = MaxTokens,
                ["system"] = SystemPrompt,
                ["messages"] = new JArray { new JObject { ["role"] = "user", ["content"] = content } },
                ["output_config"] = new JObject
                {
                    ["effort"] = Effort,
                    ["format"] = new JObject { ["type"] = "json_schema", ["schema"] = OutputSchema.DeepClone() },
                },
            };
        }

        static TailCheckOutcome ParseResponse(string text)
        {
            JObject o;
            try { o = JObject.Parse(text); }
            catch (Exception e) { throw new TailCheckException($"응답이 JSON이 아님: {e.Message}"); }

            var outcome = new TailCheckOutcome
            {
                StopReason = (string)o["stop_reason"],
                InputTokens = (long?)o["usage"]?["input_tokens"] ?? 0,
                OutputTokens = (long?)o["usage"]?["output_tokens"] ?? 0,
            };
            outcome.CostUsd = Cost(outcome.InputTokens, outcome.OutputTokens);

            // 답 텍스트 (thinking 블록은 건너뜀)
            var sb = new StringBuilder();
            foreach (var block in o["content"] as JArray ?? new JArray())
                if ((string)block["type"] == "text") sb.Append((string)block["text"]);
            outcome.RawText = sb.ToString();

            if (outcome.StopReason == "refusal")
                throw new TailCheckException($"모델이 답을 거절함 (refusal, {(string)o["stop_details"]?["category"] ?? "분류 없음"})");
            if (outcome.StopReason == "max_tokens")
                throw new TailCheckException($"답이 max_tokens({MaxTokens})에서 잘림");

            JObject answer;
            try { answer = JObject.Parse(outcome.RawText); }
            catch (Exception e) { throw new TailCheckException($"답이 JSON이 아님 ({e.Message}): {Truncate(outcome.RawText, 200)}"); }
            if (answer["touching"]?.Type != JTokenType.Boolean)
                throw new TailCheckException($"답에 touching(true/false)이 없음: {Truncate(outcome.RawText, 200)}");

            outcome.Result = new TailContactResult
            {
                Touching = (bool)answer["touching"],
                Reason = ((string)answer["reason"] ?? "").Replace('\n', ' ').Trim(),
            };
            return outcome;
        }

        static string DescribeHttpError(int status, string body)
        {
            string type = null, message = null;
            try
            {
                var e = JObject.Parse(body ?? "{}")["error"];
                type = (string)e?["type"];
                message = (string)e?["message"];
            }
            catch { /* 본문이 JSON이 아님 */ }
            var hint = status switch
            {
                401 => " → .env의 ANTHROPIC_API_KEY가 맞는지 확인",
                403 => " → 키의 권한·워크스페이스 확인",
                400 when (message ?? "").IndexOf("credit", StringComparison.OrdinalIgnoreCase) >= 0 => " → Console의 크레딧 잔액 확인",
                429 => " → 요청 한도. 잠시 뒤 다시",
                529 => " → 서버 과부하. 잠시 뒤 다시",
                _ => "",
            };
            return $"HTTP {status} {type}: {Truncate(message ?? body, 300)}{hint}";
        }

        // ---------- 비용 ----------

        public static double Cost(long inputTokens, long outputTokens)
            => inputTokens * InputUsdPerMTok / 1_000_000 + outputTokens * OutputUsdPerMTok / 1_000_000;

        /// <summary>호출 전 예상 비용용 토큰 추정 (실제 값은 응답 usage).
        /// 이미지: ⌈w/28⌉ × ⌈h/28⌉ (vision 문서). Haiku 5.5는 긴 변 2,576px까지 줄이지 않고 1장 최대 4,784토큰.
        /// 텍스트: 프롬프트 + 구조화 출력이 붙이는 시스템 프롬프트 ≈ 800. 출력: 생각 + JSON ≈ 1,500 (넉넉히)</summary>
        public const int EstTextTokens = 800, EstOutputTokens = 1500;
        const int UnknownImageTokens = 1600, MaxLongSide = 2576, MaxImageTokens = 4784;

        public static long EstimateImageTokens(string path)
        {
            if (!TryReadSize(path, out var w, out var h)) return UnknownImageTokens;
            var longSide = Math.Max(w, h);
            if (longSide > MaxLongSide)
            {
                var s = (double)MaxLongSide / longSide;
                w = (int)Math.Round(w * s);
                h = (int)Math.Round(h * s);
            }
            long t = (long)Math.Ceiling(w / 28.0) * (long)Math.Ceiling(h / 28.0);
            return Math.Min(t, MaxImageTokens);
        }

        public static double EstimateCost(IReadOnlyList<string> imagePaths, out long inputTokens, out long outputTokens)
        {
            inputTokens = EstTextTokens;
            foreach (var p in imagePaths) inputTokens += EstimateImageTokens(p);
            outputTokens = EstOutputTokens;
            return Cost(inputTokens, outputTokens);
        }

        /// <summary>PNG·JPEG 헤더에서 크기만 읽음 (텍스처를 만들지 않음)</summary>
        public static bool TryReadSize(string path, out int w, out int h)
        {
            w = h = 0;
            try
            {
                using var f = File.OpenRead(path);
                var head = new byte[24];
                if (f.Read(head, 0, 24) < 24) return false;
                if (head[0] == 0x89 && head[1] == 'P' && head[2] == 'N' && head[3] == 'G')
                {
                    w = BigEndian(head, 16);
                    h = BigEndian(head, 20);
                    return w > 0 && h > 0;
                }
                if (head[0] == 0xFF && head[1] == 0xD8)
                {
                    f.Position = 2;
                    var b = new byte[7];
                    while (f.Position < f.Length)
                    {
                        if (f.ReadByte() != 0xFF) continue;
                        int marker = f.ReadByte();
                        while (marker == 0xFF) marker = f.ReadByte();
                        if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                        if (f.Read(b, 0, 2) < 2) return false;
                        int len = (b[0] << 8) | b[1];
                        bool sof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                        if (sof)
                        {
                            if (f.Read(b, 0, 5) < 5) return false;
                            h = (b[1] << 8) | b[2];
                            w = (b[3] << 8) | b[4];
                            return w > 0 && h > 0;
                        }
                        f.Position += len - 2;
                    }
                }
            }
            catch { /* 읽기 실패 → 모름 */ }
            return false;
        }

        static int BigEndian(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];

        static string MediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            var ext => throw new TailCheckException($"지원하지 않는 이미지 형식: {ext} ({path})"),
        };

        static string Truncate(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n) + "…";
    }
}
#endif
