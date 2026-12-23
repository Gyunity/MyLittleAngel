using System;
using Newtonsoft.Json.Linq;

namespace MyLittleAngel.Creation.Meshy
{
    public enum MeshyErrorKind
    {
        Auth,         // 401, 403: 키 확인. 재시도 없음
        Credits,      // 402: 잔액 부족
        KeyLimit,     // 402 credit_limit_reached: API 키에 걸린 크레딧 한도
        RateLimit,    // 429 (재시도 후에도)
        Concurrency,  // 429 NoMorePendingTasks (재시도 후에도)
        Network,      // 전송 오류, 타임아웃
        Server,       // 5xx
        BadRequest,   // 400 등 기타 4xx
        PoseFailed,   // 422: 리깅 포즈 추정 실패 (과금 없음)
        TaskFailed,   // 작업 status=FAILED
        NotRiggable,  // 리깅 실패로 멈춘 job의 lastError (이유는 job.json rigFailure)
        Expired,      // 404 또는 expires_at 지남
        Canceled,     // 작업 CANCELED 또는 사용자가 취소
    }

    public class MeshyException : Exception
    {
        public MeshyErrorKind Kind { get; }
        public int HttpStatus { get; }
        public string Endpoint { get; }
        public string ErrorType { get; }
        public string ErrorCode { get; }
        public string ServerMessage { get; }
        /// <summary>POST 응답을 못 받아 작업이 이미 만들어졌을 수 있음 (다시 만들기 전에 목록 확인)</summary>
        public bool PossiblyCreated { get; }
        public MeshyTask Task { get; }

        public MeshyException(MeshyErrorKind kind, string message, int httpStatus = 0, string endpoint = null,
            string errorType = null, string errorCode = null, string serverMessage = null,
            bool possiblyCreated = false, MeshyTask task = null, Exception inner = null)
            : base(message, inner)
        {
            Kind = kind;
            HttpStatus = httpStatus;
            Endpoint = endpoint;
            ErrorType = errorType;
            ErrorCode = errorCode;
            ServerMessage = serverMessage;
            PossiblyCreated = possiblyCreated;
            Task = task;
        }

        /// <summary>개발자용 안내 문구</summary>
        public string Hint => Kind switch
        {
            MeshyErrorKind.Auth => "API 키 확인: 에디터는 프로젝트 루트 .env의 MESHY_API_KEY, 기기는 persistentDataPath/meshy.local.json",
            MeshyErrorKind.KeyLimit => "API 키 크레딧 한도 도달: Meshy 사이트에서 키 한도를 올리세요",
            MeshyErrorKind.Credits => "크레딧 부족: 충전 후 이어서 진행",
            MeshyErrorKind.RateLimit => "요청 제한: 잠시 후 다시 시도",
            MeshyErrorKind.Concurrency => "동시 작업 수 초과: 진행 중인 작업이 끝난 뒤 다시 시도",
            MeshyErrorKind.Network => PossiblyCreated
                ? "응답을 못 받음: 작업이 이미 만들어졌을 수 있으니 목록에서 확인 후 다시 요청"
                : "연결 끊김: 네트워크 확인",
            MeshyErrorKind.Server => "Meshy 서버 오류: 잠시 후 다시 시도",
            MeshyErrorKind.PoseFailed => "뼈대 넣기 실패 (포즈 추정 실패, 과금 없음)",
            MeshyErrorKind.TaskFailed => Task?.IsRetryableFailure == true ? "일시적 실패: 같은 요청으로 1회 다시 시도 가능" : "작업 실패: 입력(사진) 확인",
            MeshyErrorKind.NotRiggable => "리깅 실패: job.json rigFailure 확인",
            MeshyErrorKind.Expired => "작업 또는 결과가 만료됨: 앞 단계부터 다시",
            MeshyErrorKind.Canceled => "취소됨",
            _ => "요청 내용 확인",
        };

        public override string ToString() => $"[{Kind}] {Message}";
    }

    public static class MeshyErrorClassifier
    {
        public static MeshyException FromHttp(int status, string body, string endpoint)
        {
            string type = null, code = null, msg = null;
            try
            {
                if (!string.IsNullOrEmpty(body) && JToken.Parse(body) is JObject o)
                {
                    type = (string)o["type"];
                    code = (string)o["code"];
                    msg = (string)o["message"];
                }
            }
            catch { /* JSON이 아닌 본문 */ }

            var kind = status switch
            {
                401 or 403 => MeshyErrorKind.Auth,
                402 => code == "credit_limit_reached" ? MeshyErrorKind.KeyLimit : MeshyErrorKind.Credits,
                429 => (body ?? "").IndexOf("NoMorePendingTasks", StringComparison.OrdinalIgnoreCase) >= 0
                    ? MeshyErrorKind.Concurrency : MeshyErrorKind.RateLimit,
                404 => MeshyErrorKind.Expired,
                422 => MeshyErrorKind.PoseFailed,
                >= 500 => MeshyErrorKind.Server,
                _ => MeshyErrorKind.BadRequest,
            };
            var text = msg ?? Truncate(body, 300);
            return new MeshyException(kind, $"{endpoint} → {status} {type}{(code != null ? "/" + code : "")} {text}",
                status, endpoint, type, code, msg);
        }

        /// <summary>종료된 작업을 확인. 성공이면 null.</summary>
        public static MeshyException FromTask(MeshyTask task)
        {
            return task.Status switch
            {
                MeshyTaskStatus.Failed => new MeshyException(MeshyErrorKind.TaskFailed,
                    $"작업 {task.Id} ({task.Type}) FAILED: {task.TaskError}", errorType: task.TaskError?.Type,
                    errorCode: task.TaskError?.Code, serverMessage: task.TaskError?.Message, task: task),
                MeshyTaskStatus.Canceled => new MeshyException(MeshyErrorKind.Canceled, $"작업 {task.Id} CANCELED", task: task),
                _ => null,
            };
        }

        public static string Truncate(string s, int max) =>
            s == null ? null : s.Length <= max ? s : s.Substring(0, max) + "...";
    }
}
