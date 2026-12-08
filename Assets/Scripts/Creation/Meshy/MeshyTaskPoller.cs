// run.js pollTask를 옮김: 첫 대기 → GET → 다음 대기는 Retry-After, 없으면 5초 → 종료 상태까지.
// 실패 시 1회 다시 생성, resume은 파이프라인(4일차)이 담당.
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace MyLittleAngel.Creation.Meshy
{
    public static class MeshyTaskPoller
    {
        /// <param name="firstWaitSec">생성 응답의 Retry-After (없으면 5). 이어서 폴링할 때는 0</param>
        /// <param name="progress">GET 응답마다 호출 (상태, progress, preceding_tasks)</param>
        /// <returns>SUCCEEDED/FAILED/CANCELED 작업. 실패 여부는 MeshyErrorClassifier.FromTask로 확인</returns>
        public static async Task<MeshyTask> PollUntilTerminal(IMeshyClient client, string taskId, int firstWaitSec,
            IProgress<MeshyTask> progress = null, CancellationToken ct = default)
        {
            var wait = Math.Max(0, firstWaitSec);
            string lastLine = null;
            var t0 = Time.realtimeSinceStartup;
            while (true)
            {
                if (wait > 0) await Task.Delay(wait * 1000, ct);
                var r = await client.GetTask(taskId, ct);
                var task = r.Task;
                wait = r.RetryAfterSec ?? MeshyDefaults.DefaultPollSec;
                progress?.Report(task);

                var queue = task.Status == MeshyTaskStatus.Pending && task.PrecedingTasks > 0 ? $" (대기열 {task.PrecedingTasks})" : "";
                var line = $"{task.StatusRaw} {task.Progress ?? 0}%{queue}";
                if (line != lastLine) Debug.Log($"[Meshy] {taskId} [{Time.realtimeSinceStartup - t0:0}s] {line}");
                lastLine = line;

                if (task.IsTerminal) return task;
            }
        }
    }
}
