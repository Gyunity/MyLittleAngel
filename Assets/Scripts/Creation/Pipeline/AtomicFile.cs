// 임시 파일에 쓴 뒤 교체. 중간에 앱이 꺼져도 원래 파일이 깨지지 않음.
// Windows에서는 백신·색인이 방금 쓴 파일을 잠깐 잡고 있어 교체가 실패할 수 있으므로
// 임시 파일 이름을 매번 다르게 하고, 실패하면 잠시 기다려 다시 시도함 (최대 약 2초).
using System;
using System.IO;
using System.Threading;

namespace MyLittleAngel.Creation.Pipeline
{
    public static class AtomicFile
    {
        const int MaxAttempts = 40;
        const int WaitMs = 50;

        public static void WriteAllText(string path, string text)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                Retry(() => File.WriteAllText(tmp, text));
                Retry(() =>
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                });
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch { /* 다음 쓰기에 영향 없음 (이름이 매번 다름) */ }
            }
        }

        static void Retry(Action action)
        {
            for (int i = 1; ; i++)
            {
                try
                {
                    action();
                    return;
                }
                catch (IOException) when (i < MaxAttempts) { Thread.Sleep(WaitMs); }
                catch (UnauthorizedAccessException) when (i < MaxAttempts) { Thread.Sleep(WaitMs); }
            }
        }
    }
}
