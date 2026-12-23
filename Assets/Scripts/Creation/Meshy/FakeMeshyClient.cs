#if UNITY_EDITOR
// 4일차: 크레딧 없이 파이프라인을 시험하는 가짜 Meshy 서버 (IMeshyClient).
// - 서버 상태(작업, 잔액, 호출 횟수, 시나리오)를 Temp/MeshyFake/state.json에 저장 → 도메인 리로드·에디터 재시작 뒤에도 같은 작업 id가 살아 있음.
// - 작업 진행은 시간 기반 (생성 시각부터 StageSeconds). 앱이 꺼져 있는 동안에도 "서버"에서는 진행됨.
// - 결과 URL은 file:// (이미지는 코드로 만든 PNG, GLB는 StreamingAssets 모델) → 실제 다운로드 코드를 그대로 탐.
// - 시나리오로 실패·응답 없음·402·422·riggable=false·URL 만료를 주입함.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.Meshy
{
    /// <summary>작업 type 값 (파이프라인 StageNames와 같음)</summary>
    public static class FakeTypes
    {
        public const string ImageToImage = "image-to-image";
        public const string MultiImageTo3D = "multi-image-to-3d";
        public const string Remesh = "remesh";
        public const string RigCheck = "rig-check";
        public const string Rig = "rig";
    }

    public class FakeScenario
    {
        /// <summary>작업 하나가 끝나는 데 걸리는 시간</summary>
        public float StageSeconds = 5f;
        public int RetryAfterSec = 1;
        public int LatencyMs = 50;

        /// <summary>type → task_error.type (server_error, timeout, service_unavailable, invalid_input ...). 다음 생성 1번만</summary>
        public Dictionary<string, string> FailOnce = new();
        /// <summary>type → task_error.type. 계속</summary>
        public Dictionary<string, string> FailAlways = new();
        /// <summary>type → 서버에는 작업이 만들어졌는지. POST 응답 없음(PossiblyCreated) 1번</summary>
        public Dictionary<string, bool> PostNoResponse = new();
        /// <summary>이 type의 다음 POST 1번이 402</summary>
        public HashSet<string> Http402Once = new();
        /// <summary>리깅 확인(rig-check) 결과가 riggable=false. 파이프라인은 12/23부터 확인을 안 하므로 예전 job 흉내에만. 리깅 실패는 FailAlways["rig"]</summary>
        public bool NotRiggable;
        /// <summary>리깅 POST가 422 (포즈 추정 실패)</summary>
        public bool RigPoseFailed422;
        /// <summary>이 type의 결과 URL이 깨져 있음 (서명 URL 만료 흉내). null이면 없음</summary>
        public string BrokenUrlType;
        /// <summary>false: 첫 GET 결과만 깨짐 (다시 GET하면 정상), true: 계속 깨짐</summary>
        public bool BrokenUrlAlways;
        /// <summary>다음 목록 조회 1번이 네트워크 오류 (중복 확인 도중 앱이 꺼진 경우 흉내)</summary>
        public bool ListFailOnce;

        // 6일차: 꼬리 자동 처리(tail-detach, v3h 재생성 = 요청의 IsTailFix 또는 input_task_id)에만 주입. 원래 이미지 생성에는 영향 없음
        /// <summary>수정 작업의 task_error.type. 계속 (null이면 성공)</summary>
        public string TailFixFail;
        /// <summary>수정 POST 응답 없음 1번. 값은 서버에 작업이 만들어졌는지</summary>
        public bool? TailFixNoResponse;
    }

    public class FakeStats
    {
        public Dictionary<string, int> Posts = new();
        public int Gets;
        public int Lists;
        public int Balances;
        /// <summary>image-to-image POST 중 꼬리 자동 처리 (tail-detach, v3h 재생성). Posts["image-to-image"]에도 들어감</summary>
        public int TailFixPosts;

        [JsonIgnore] public int TotalPosts => Posts.Values.Sum();
        public int PostsOf(string type) => Posts.TryGetValue(type, out var n) ? n : 0;

        public override string ToString() =>
            $"POST {TotalPosts} [{string.Join(", ", Posts.Select(p => $"{p.Key} {p.Value}"))}{(TailFixPosts > 0 ? $", 그중 꼬리 수정 {TailFixPosts}" : "")}], GET {Gets}, 목록 {Lists}";
    }

    public class FakeMeshyClient : IMeshyClient
    {
        class FakeTask
        {
            public string Id, Type, InputTaskId, Outcome;   // Outcome: null이면 성공, 아니면 task_error.type
            public long CreatedMs, DurationMs;
            public int Cost;
            public long? ExpiresOverrideMs;
            public int OutputGets;
            public bool Refunded;
            /// <summary>파이프라인 꼬리 처리 요청으로 만든 작업 (tail-detach 또는 v3h 재생성)</summary>
            public bool IsFix;
        }

        class FakeState
        {
            public int Balance = 977;
            public List<FakeTask> Tasks = new();
            public FakeScenario Scenario = new();
            public FakeStats Stats = new();
        }

        public static string DefaultStatePath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "MeshyFake", "state.json"));

        readonly string statePath;
        FakeState s;

        public bool IsFake => true;
        public FakeScenario Scenario => s.Scenario;
        public FakeStats Stats => s.Stats;
        public int Balance
        {
            get => s.Balance;
            set { s.Balance = value; Save(); }
        }
        public int TaskCount => s.Tasks.Count;
        string Dir => Path.GetDirectoryName(statePath);

        public FakeMeshyClient(string statePath = null)
        {
            this.statePath = statePath ?? DefaultStatePath;
            s = Load() ?? new FakeState();
        }

        /// <summary>가짜 서버를 비움 (작업, 호출 횟수). 시나리오와 잔액은 새로 설정</summary>
        public void Reset(FakeScenario scenario = null, int balance = 977)
        {
            s = new FakeState { Balance = balance, Scenario = scenario ?? new FakeScenario() };
            Save();
        }

        /// <summary>시나리오를 바꾼 뒤 저장 (도메인 리로드 뒤에도 유지)</summary>
        public void Save()
        {
            Pipeline.AtomicFile.WriteAllText(statePath, JsonConvert.SerializeObject(s, Formatting.Indented));
        }

        FakeState Load()
        {
            try
            {
                return File.Exists(statePath) ? JsonConvert.DeserializeObject<FakeState>(File.ReadAllText(statePath)) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FakeMeshy] {statePath} 읽기 실패, 새로 시작: {e.Message}");
                return null;
            }
        }

        /// <summary>결과 만료 흉내: expires_at을 과거로</summary>
        public void ExpireTask(string id)
        {
            var t = s.Tasks.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"가짜 작업 없음: {id}");
            t.ExpiresOverrideMs = Now - 1000;
            Save();
        }

        /// <summary>점검 전용: 아직 안 끝난 작업이 지금부터 ms 뒤에 끝나게 늘림 (이어하기 점검이 시간에 따라 갈리지 않게).
        /// 이미 끝난 작업이면 false (바꾸지 않음)</summary>
        public bool HoldTask(string id, long ms)
        {
            var t = s.Tasks.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"가짜 작업 없음: {id}");
            var elapsed = Now - t.CreatedMs;
            if (elapsed >= t.DurationMs) return false;
            t.DurationMs = elapsed + ms;
            Save();
            return true;
        }

        /// <summary>이 type의 가장 최근 작업을 만료시킴. 없으면 null</summary>
        public string ExpireLatest(string type)
        {
            var t = s.Tasks.Where(x => x.Type == type).OrderByDescending(x => x.CreatedMs).FirstOrDefault();
            if (t == null) return null;
            ExpireTask(t.Id);
            return t.Id;
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // ---------- 생성 ----------
        /// <summary>input_task_id가 있으면 이전 이미지 고치기 (꼬리 자동 수정): 입력이 성공한 image-to-image인지 확인</summary>
        /// <summary>12/22: 파이프라인 꼬리 처리는 req.IsTailFix로 알아봄 (tail-detach는 input_task_id, v3h 재생성은 사진이라 input_task_id 없음).
        /// IsTailFix 없이 input_task_id만 있는 요청(디버그 창 고치기)도 예전처럼 꼬리 수정으로 셈</summary>
        public Task<MeshyCreateResult> CreateImageToImage(ImageToImageRequest req, CancellationToken ct = default) =>
            req.InputTaskId != null
                ? Create(FakeTypes.ImageToImage, "image-to-image", req.InputTaskId, FakeTypes.ImageToImage, ct, isFix: true)
                : Create(FakeTypes.ImageToImage, "image-to-image", null, null, ct, isFix: req.IsTailFix);

        /// <summary>점검용: 이 작업을 만든 요청이 꼬리 처리였는지</summary>
        public bool IsTailFixTask(string taskId) => s.Tasks.FirstOrDefault(t => t.Id == taskId)?.IsFix ?? false;

        /// <summary>이 작업의 input_task_id (점검용: 3D 생성이 수정본에서 이어졌는지)</summary>
        public string InputOf(string taskId) => s.Tasks.FirstOrDefault(t => t.Id == taskId)?.InputTaskId;
        public Task<MeshyCreateResult> CreateMultiImageTo3D(MultiImageTo3DRequest req, CancellationToken ct = default) =>
            Create(FakeTypes.MultiImageTo3D, "multi-image-to-3d", req.InputTaskId, FakeTypes.ImageToImage, ct);
        public Task<MeshyCreateResult> CreateRemesh(RemeshRequest req, CancellationToken ct = default) =>
            Create(FakeTypes.Remesh, "remesh", req.InputTaskId, FakeTypes.MultiImageTo3D, ct);
        public Task<MeshyCreateResult> CreateRigCheck(RigCheckRequest req, CancellationToken ct = default) =>
            Create(FakeTypes.RigCheck, "rigging/check", req.InputTaskId, FakeTypes.Remesh, ct);
        public Task<MeshyCreateResult> CreateRig(RigRequest req, CancellationToken ct = default) =>
            Create(FakeTypes.Rig, "rigging", req.InputTaskId, FakeTypes.Remesh, ct);

        async Task<MeshyCreateResult> Create(string type, string endpoint, string inputTaskId, string inputType, CancellationToken ct, bool isFix = false)
        {
            await Latency(ct);
            var sc = s.Scenario;
            s.Stats.Posts[type] = s.Stats.PostsOf(type) + 1;
            if (isFix) s.Stats.TailFixPosts++;
            Save();

            if (sc.Http402Once.Remove(type))
            {
                Save();
                throw MeshyErrorClassifier.FromHttp(402, "{\"type\":\"payment_required\",\"code\":\"insufficient_credits\",\"message\":\"fake 402\"}", endpoint);
            }
            if (type == FakeTypes.Rig && sc.RigPoseFailed422)
                throw MeshyErrorClassifier.FromHttp(422, "{\"type\":\"unprocessable\",\"code\":\"pose_estimation_failed\",\"message\":\"fake 422\"}", endpoint);

            // 입력 작업 확인 (파이프라인 연결 오류를 잡기 위해)
            if (inputType != null)
            {
                var input = s.Tasks.FirstOrDefault(t => t.Id == inputTaskId);
                var inputTask = input != null ? Build(input, false) : null;
                if (inputTask == null || input.Type != inputType || inputTask.Status != MeshyTaskStatus.Succeeded || inputTask.IsExpired(DateTimeOffset.UtcNow))
                    throw MeshyErrorClassifier.FromHttp(400,
                        $"{{\"type\":\"bad_request\",\"code\":\"invalid_input_task\",\"message\":\"fake: input_task_id {inputTaskId} 는 성공한 {inputType} 작업이 아님 ({inputTask?.StatusRaw ?? "없음"})\"}}",
                        endpoint);
            }

            var cost = CostOf(type);
            if (s.Balance < cost)
                throw MeshyErrorClassifier.FromHttp(402, "{\"type\":\"payment_required\",\"code\":\"insufficient_credits\",\"message\":\"fake 잔액 부족\"}", endpoint);

            string outcome = null;
            bool noResponse, createdOnServer;
            if (isFix)
            {
                outcome = sc.TailFixFail;
                noResponse = sc.TailFixNoResponse.HasValue;
                createdOnServer = sc.TailFixNoResponse ?? false;
                sc.TailFixNoResponse = null;
            }
            else
            {
                if (sc.FailAlways.TryGetValue(type, out var always)) outcome = always;
                else if (sc.FailOnce.Remove(type, out var once)) outcome = once;
                noResponse = sc.PostNoResponse.Remove(type, out createdOnServer);
            }
            FakeTask ft = null;
            if (!noResponse || createdOnServer)
            {
                ft = new FakeTask
                {
                    Id = "fake-" + Guid.NewGuid().ToString("N").Substring(0, 12),
                    Type = type,
                    InputTaskId = inputTaskId,
                    Outcome = outcome,
                    CreatedMs = Now,
                    DurationMs = (long)(sc.StageSeconds * 1000),
                    Cost = cost,
                    IsFix = isFix,
                };
                s.Tasks.Add(ft);
                s.Balance -= cost;
            }
            Save();

            if (noResponse)
            {
                Debug.LogWarning($"[FakeMeshy] POST /{endpoint} 응답 없음 흉내 (서버 생성: {createdOnServer}{(ft != null ? " " + ft.Id : "")})");
                throw new MeshyException(MeshyErrorKind.Network, $"POST /{endpoint} 전송 오류: fake 응답 없음", endpoint: endpoint, possiblyCreated: true);
            }
            Debug.Log($"[FakeMeshy] POST /{endpoint} → {ft.Id}{(outcome != null ? $" (실패 예정: {outcome})" : "")}");
            return new MeshyCreateResult { TaskId = ft.Id, RetryAfterSec = sc.RetryAfterSec, RawJson = new JObject { ["id"] = ft.Id }.ToString(Formatting.None) };
        }

        static int CostOf(string type) => type switch
        {
            FakeTypes.ImageToImage => MeshyDefaults.ImageToImageCost(MeshyDefaults.ImageModel),
            FakeTypes.MultiImageTo3D => MeshyDefaults.MultiImageTo3DCost,
            FakeTypes.Remesh => MeshyDefaults.RemeshCost,
            FakeTypes.RigCheck => MeshyDefaults.RigCheckCost,
            FakeTypes.Rig => MeshyDefaults.RigCost,
            _ => 0,
        };

        // ---------- 조회 ----------
        public async Task<MeshyGetResult> GetTask(string taskId, CancellationToken ct = default)
        {
            await Latency(ct);
            s.Stats.Gets++;
            var ft = s.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (ft == null)
            {
                throw MeshyErrorClassifier.FromHttp(404, "{\"type\":\"not_found\",\"message\":\"fake: task not found\"}", $"tasks/{taskId}");
            }
            var task = Build(ft, true);
            // 저장할 상태(결과 URL 조회 횟수, 환불)는 끝난 작업에서만 바뀜. 폴링마다 쓰지 않음 (GET 횟수는 메모리에서만 셈)
            if (task.IsTerminal) Save();
            return new MeshyGetResult { Task = task, RetryAfterSec = s.Scenario.RetryAfterSec };
        }

        public async Task<MeshyTaskList> ListTasks(string type, int pageSize = 10, CancellationToken ct = default)
        {
            await Latency(ct);
            s.Stats.Lists++;
            if (s.Scenario.ListFailOnce)
            {
                s.Scenario.ListFailOnce = false;
                Save();
                throw new MeshyException(MeshyErrorKind.Network, "GET /tasks 전송 오류: fake 목록 실패", endpoint: "tasks");
            }
            var tasks = s.Tasks
                .Where(t => string.IsNullOrEmpty(type) || t.Type == type)
                .OrderByDescending(t => t.CreatedMs)
                .ToList();
            var page = tasks.Take(pageSize).Select(t => Build(t, false)).ToList();
            Save();
            var raw = new JObject
            {
                ["data"] = new JArray(page.Select(t => JObject.Parse(t.RawJson))),
                ["has_more"] = tasks.Count > pageSize,
            };
            return new MeshyTaskList { Tasks = page, RawJson = raw.ToString(Formatting.None) };
        }

        public async Task<MeshyBalance> GetBalance(CancellationToken ct = default)
        {
            await Latency(ct);
            s.Stats.Balances++;
            return new MeshyBalance { Balance = s.Balance };
        }

        Task Latency(CancellationToken ct) => s.Scenario.LatencyMs > 0 ? Task.Delay(s.Scenario.LatencyMs, ct) : Task.CompletedTask;

        // ---------- 작업 객체 ----------
        MeshyTask Build(FakeTask ft, bool countOutputGet)
        {
            var now = Now;
            var elapsed = now - ft.CreatedMs;
            var dur = Math.Max(1, ft.DurationMs);
            var t = new MeshyTask { Id = ft.Id, Type = ft.Type, CreatedAt = ft.CreatedMs };

            if (elapsed < dur * 0.15)
            {
                t.StatusRaw = "PENDING";
                t.Progress = 0;
                t.PrecedingTasks = 1;
            }
            else if (elapsed < dur)
            {
                t.StatusRaw = "IN_PROGRESS";
                t.Progress = Mathf.Clamp((int)(elapsed * 100 / dur), 1, 99);
                t.StartedAt = ft.CreatedMs + (long)(dur * 0.15);
            }
            else
            {
                var finished = ft.CreatedMs + dur;
                t.StartedAt = ft.CreatedMs + (long)(dur * 0.15);
                t.FinishedAt = finished;
                t.ExpiresAt = ft.ExpiresOverrideMs ?? finished + 3L * 24 * 3600 * 1000;
                t.Progress = 100;
                if (ft.Outcome == null)
                {
                    t.StatusRaw = "SUCCEEDED";
                    t.ConsumedCredits = ft.Cost;
                    t.Output = MakeOutput(ft, countOutputGet);
                }
                else
                {
                    t.StatusRaw = "FAILED";
                    t.ConsumedCredits = 0;
                    t.TaskError = new MeshyTaskError { Type = ft.Outcome, Code = ft.Outcome, Message = $"fake {ft.Outcome}" };
                    if (!ft.Refunded)
                    {
                        ft.Refunded = true;
                        s.Balance += ft.Cost; // 실패한 작업은 환불
                    }
                }
            }
            t.RawJson = JsonConvert.SerializeObject(t, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            return t;
        }

        MeshyTaskOutput MakeOutput(FakeTask ft, bool countOutputGet)
        {
            var sc = s.Scenario;
            bool broken = sc.BrokenUrlType == ft.Type && (sc.BrokenUrlAlways || ft.OutputGets == 0);
            if (countOutputGet) ft.OutputGets++;
            string Url(string file) => broken
                ? new Uri(Path.Combine(Dir, "missing", $"{ft.Id}_{Path.GetFileName(file)}")).AbsoluteUri
                : new Uri(file).AbsoluteUri;

            var o = new MeshyTaskOutput();
            switch (ft.Type)
            {
                case FakeTypes.ImageToImage:
                    o.ImageUrls = Enumerable.Range(1, 3).Select(i => Url(FakeImage(ft.Id, i))).ToList();
                    break;
                case FakeTypes.MultiImageTo3D:
                case FakeTypes.Remesh:
                    o.ModelUrls = new MeshyModelUrls { Glb = Url(SampleGlb("dog_quad15k.glb")) };
                    break;
                case FakeTypes.RigCheck:
                    o.Riggable = !sc.NotRiggable;
                    o.Animatable = !sc.NotRiggable;
                    o.AnimationType = "quadruped";
                    o.Reasons = sc.NotRiggable
                        ? new List<MeshyRigReason> { new() { Code = "limbs_not_separated", Message = "fake: legs are not separated" } }
                        : new List<MeshyRigReason>();
                    break;
                case FakeTypes.Rig:
                    var walk = SampleGlb("dog_walk.glb");
                    o.RiggedCharacterGlbUrl = Url(walk);
                    o.BasicAnimations = new MeshyBasicAnimations { WalkingGlbUrl = Url(walk), RunningGlbUrl = Url(walk) };
                    break;
            }
            return o;
        }

        /// <summary>StreamingAssets의 GLB. 없으면 가짜 바이트 파일</summary>
        string SampleGlb(string name)
        {
            var p = Path.Combine(Application.streamingAssetsPath, name);
            if (File.Exists(p)) return p;
            var dummy = Path.Combine(Dir, "dummy_" + name);
            if (!File.Exists(dummy))
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllBytes(dummy, new byte[] { 0x67, 0x6C, 0x54, 0x46 }); // "glTF"
            }
            return dummy;
        }

        /// <summary>리깅용 이미지 대신 쓸 색 PNG (작업마다 색이 다름)</summary>
        string FakeImage(string taskId, int index)
        {
            var path = Path.Combine(Dir, "img", $"{taskId}_{index}.png");
            if (File.Exists(path)) return path;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var hue = (Math.Abs(taskId.GetHashCode()) % 360) / 360f;
            var bg = Color.HSVToRGB(hue, 0.35f, 0.95f);
            var fg = Color.HSVToRGB(hue, 0.8f, 0.5f);
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // 보기 번호만큼 막대를 그림 (정면 1, 측면 2, 후면 3)
                    bool bar = y > 40 && y < 216 && Enumerable.Range(0, index).Any(b => x > 60 + b * 50 && x < 90 + b * 50);
                    px[y * size + x] = bar ? fg : bg;
                }
                tex.SetPixels32(px);
                tex.Apply(false);
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
            return path;
        }
    }
}
#endif
