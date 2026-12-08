// run.js download를 옮김: {path}.part에 받은 뒤 이름 변경, 최대 3회.
// 결과 URL은 서명된 주소라 만료될 수 있으므로 두 번째 시도부터는 GET /tasks/{id}로 새 주소를 받아서 씀.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace MyLittleAngel.Creation.Pipeline
{
    public class DownloadException : Exception
    {
        public DownloadException(string message, Exception inner = null) : base(message, inner) { }
    }

    public static class GlbDownloader
    {
        public const int TimeoutSec = 300;

        /// <param name="firstUrl">처음 쓸 URL (작업 output에서 받은 것)</param>
        /// <param name="refreshUrl">재시도 때 새 URL을 받는 함수 (GET /tasks/{id}). null이면 같은 URL로 재시도</param>
        /// <param name="backoffSec">n번째 재시도 전 backoffSec × n초 대기 (run.js 2초 × n)</param>
        public static async Task DownloadAsync(string firstUrl, Func<CancellationToken, Task<string>> refreshUrl, string path,
            int attempts, float backoffSec, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var part = path + ".part";
            var name = Path.GetFileName(path);
            var url = firstUrl;
            Exception last = null;

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (attempt > 1)
                {
                    var wait = Mathf.Max(0f, backoffSec * (attempt - 1));
                    if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), ct);
                    if (refreshUrl != null)
                    {
                        try { url = await refreshUrl(ct); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception e)
                        {
                            last = e;
                            Debug.LogWarning($"[Pipeline] {name} 새 URL 받기 실패 ({attempt}/{attempts}): {e.Message}");
                            continue;
                        }
                    }
                }

                if (string.IsNullOrEmpty(url))
                {
                    last = new DownloadException("URL 없음");
                    Debug.LogWarning($"[Pipeline] {name} URL 없음 ({attempt}/{attempts})");
                    continue;
                }

                DeleteQuietly(part);
                try
                {
                    using (var req = new UnityWebRequest(url, "GET"))
                    {
                        req.downloadHandler = new DownloadHandlerFile(part) { removeFileOnAbort = true };
                        req.timeout = TimeoutSec;
                        using (ct.Register(() => { try { req.Abort(); } catch { /* 이미 끝남 */ } }))
                            await req.SendWebRequest();
                        ct.ThrowIfCancellationRequested();
                        if (req.result != UnityWebRequest.Result.Success)
                            throw new DownloadException($"HTTP {req.responseCode} {req.error}");
                    }
                    if (!File.Exists(part)) throw new DownloadException("받은 파일 없음");

                    if (File.Exists(path)) File.Delete(path);
                    File.Move(part, path);
                    Debug.Log($"[Pipeline] 저장: {path} ({new FileInfo(path).Length / 1e6:0.0}MB)");
                    return;
                }
                catch (OperationCanceledException)
                {
                    DeleteQuietly(part);
                    throw;
                }
                catch (Exception e) when (e is DownloadException or IOException)
                {
                    last = e;
                    DeleteQuietly(part);
                    Debug.LogWarning($"[Pipeline] {name} 다운로드 실패 ({attempt}/{attempts}): {e.Message}");
                }
            }
            throw new DownloadException($"{name} 다운로드 {attempts}회 실패: {last?.Message}", last);
        }

        static void DeleteQuietly(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception e) { Debug.LogWarning($"[Pipeline] {file} 삭제 실패: {e.Message}"); }
        }
    }
}
