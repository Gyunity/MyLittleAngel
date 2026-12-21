#if UNITY_EDITOR || MESHY_DIRECT_CLIENT // 기기 개발 빌드는 Player Settings에 MESHY_DIRECT_CLIENT 추가 (DEVELOPMENT_BUILD는 Unity 6.6에서 deprecated)
// 개발용: 앱이 Meshy 키로 직접 호출. 릴리스 빌드에는 컴파일되지 않음.
// 재시도 규칙은 Tools/meshy-test/run.js request()를 그대로 옮김.
using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine; // UnityWebRequestAsyncOperation await 확장
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace MyLittleAngel.Creation.Meshy
{
    public class MeshyDirectClient : IMeshyClient
    {
        static readonly JsonSerializerSettings JsonSettings = new() { NullValueHandling = NullValueHandling.Ignore };

        readonly IMeshyKeyProvider keyProvider;
        readonly string apiBase;
        /// <summary>요청·응답 한 줄 로그 (키와 data URI 원문은 남기지 않음)</summary>
        public bool Verbose = true;

        public bool IsFake => false;

        public MeshyDirectClient(IMeshyKeyProvider keyProvider, string apiBase = MeshyDefaults.ApiBase)
        {
            this.keyProvider = keyProvider;
            this.apiBase = apiBase.TrimEnd('/');
        }

        // ---------- 생성 ----------
        public Task<MeshyCreateResult> CreateImageToImage(ImageToImageRequest req, CancellationToken ct = default) => Create("image-to-image", req, ct);
        public Task<MeshyCreateResult> CreateMultiImageTo3D(MultiImageTo3DRequest req, CancellationToken ct = default) => Create("multi-image-to-3d", req, ct);
        public Task<MeshyCreateResult> CreateRemesh(RemeshRequest req, CancellationToken ct = default) => Create("remesh", req, ct);
        public Task<MeshyCreateResult> CreateRigCheck(RigCheckRequest req, CancellationToken ct = default) => Create("rigging/check", req, ct);
        public Task<MeshyCreateResult> CreateRig(RigRequest req, CancellationToken ct = default) => Create("rigging", req, ct);

        async Task<MeshyCreateResult> Create(string endpoint, object body, CancellationToken ct)
        {
            var r = await SendAsync("POST", endpoint, body, ct);
            var id = (string)JObject.Parse(r.Body)["id"];
            if (string.IsNullOrEmpty(id))
                throw new MeshyException(MeshyErrorKind.BadRequest, $"POST /{endpoint} 응답에 id 없음: {MeshyErrorClassifier.Truncate(r.Body, 300)}",
                    (int)r.Status, endpoint);
            return new MeshyCreateResult { TaskId = id, RetryAfterSec = r.RetryAfter, RawJson = r.Body };
        }

        // ---------- 조회 (무료) ----------
        public async Task<MeshyGetResult> GetTask(string taskId, CancellationToken ct = default)
        {
            var r = await SendAsync("GET", $"tasks/{Uri.EscapeDataString(taskId)}", null, ct);
            var task = JsonConvert.DeserializeObject<MeshyTask>(r.Body);
            task.RawJson = r.Body;
            return new MeshyGetResult { Task = task, RetryAfterSec = r.RetryAfter };
        }

        public async Task<MeshyTaskList> ListTasks(string type, int pageSize = 10, CancellationToken ct = default)
        {
            var q = $"tasks?sort_by=-created_at&page_size={pageSize}";
            if (!string.IsNullOrEmpty(type)) q += $"&type={Uri.EscapeDataString(type)}";
            var r = await SendAsync("GET", q, null, ct);
            return MeshyTaskList.Parse(r.Body);
        }

        public async Task<MeshyBalance> GetBalance(CancellationToken ct = default)
        {
            var r = await SendAsync("GET", "balance", null, ct);
            return JsonConvert.DeserializeObject<MeshyBalance>(r.Body);
        }

        // ---------- 공통 ----------
        struct Response
        {
            public long Status;
            public string Body;
            public int? RetryAfter;
        }

        async Task<Response> SendAsync(string method, string endpoint, object body, CancellationToken ct)
        {
            if (!keyProvider.TryGetKey(out var key, out var source))
                throw new MeshyException(MeshyErrorKind.Auth, $"API 키 없음 ({source})", endpoint: endpoint);

            var url = $"{apiBase}/{endpoint}";
            var json = body != null ? JsonConvert.SerializeObject(body, JsonSettings) : null;
            var payload = json != null ? Encoding.UTF8.GetBytes(json) : null;
            var path = endpoint.Split('?')[0];

            for (int attempt = 1; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var sw = Stopwatch.StartNew();
                using var req = new UnityWebRequest(url, method);
                req.downloadHandler = new DownloadHandlerBuffer();
                if (payload != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(payload) { contentType = "application/json" };
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                req.SetRequestHeader("Authorization", "Bearer " + key);
                req.timeout = method == "GET" ? MeshyDefaults.GetTimeoutSec : MeshyDefaults.PostTimeoutSec;

                if (Verbose && attempt == 1 && json != null)
                    Debug.Log($"[Meshy] {method} /{path} body {Redact(json)}");

                using (ct.Register(() => { try { req.Abort(); } catch { /* 이미 끝남 */ } }))
                    await req.SendWebRequest();
                ct.ThrowIfCancellationRequested();

                var status = req.responseCode;
                var text = req.downloadHandler?.text;
                var retryAfter = int.TryParse(req.GetResponseHeader("Retry-After"), out var ra) ? ra : (int?)null;

                // 전송 오류 (응답 없음)
                if (req.result == UnityWebRequest.Result.ConnectionError || (status == 0 && req.result != UnityWebRequest.Result.Success))
                {
                    // POST는 응답을 못 받으면 작업이 이미 만들어졌을 수 있으니 재시도하지 않음 (이중 과금 방지)
                    if (method == "POST" || attempt >= MeshyDefaults.MaxAttempts)
                        throw new MeshyException(MeshyErrorKind.Network, $"{method} /{path} 전송 오류: {req.error}",
                            endpoint: path, possiblyCreated: method == "POST");
                    var wait = Backoff(attempt);
                    Debug.LogWarning($"[Meshy] 네트워크 오류, {wait}초 후 재시도 ({attempt}): {req.error}");
                    await Task.Delay(wait * 1000, ct);
                    continue;
                }

                if (Verbose) Debug.Log($"[Meshy] {method} /{path} → {status} ({sw.Elapsed.TotalSeconds:0.0}s)");

                // 429, GET 5xx, 503은 대기 후 재시도
                if (status == 429 || (status >= 500 && method == "GET") || status == 503)
                {
                    if (attempt >= MeshyDefaults.MaxAttempts)
                        throw MeshyErrorClassifier.FromHttp((int)status, text, path);
                    var wait = status == 429 && (text ?? "").IndexOf("NoMorePendingTasks", StringComparison.OrdinalIgnoreCase) >= 0
                        ? MeshyDefaults.ConcurrencyWaitSec
                        : retryAfter ?? Backoff(attempt);
                    Debug.LogWarning($"[Meshy] {status}, {wait}초 후 재시도 ({attempt})");
                    await Task.Delay(wait * 1000, ct);
                    continue;
                }

                if (status < 200 || status >= 300)
                    throw MeshyErrorClassifier.FromHttp((int)status, text, path);

                return new Response { Status = status, Body = text, RetryAfter = retryAfter };
            }
        }

        static int Backoff(int attempt) => Math.Min(1 << attempt, MeshyDefaults.MaxBackoffSec); // 2, 4, 8, 16, 30

        /// <summary>로그에 수 MB data URI가 들어가지 않게 줄임 (run.js redactBody)</summary>
        public static string Redact(string json)
        {
            try
            {
                var token = JToken.Parse(json);
                foreach (var v in token.SelectTokens("$..*").ToList())
                    if (v is JValue { Type: JTokenType.String } s && ((string)s.Value).StartsWith("data:"))
                    {
                        var str = (string)s.Value;
                        s.Value = $"{str.Substring(0, Math.Min(30, str.Length))}...({str.Length} chars)";
                    }
                return token.ToString(Formatting.None);
            }
            catch
            {
                return MeshyErrorClassifier.Truncate(json, 200);
            }
        }
    }
}
#endif
