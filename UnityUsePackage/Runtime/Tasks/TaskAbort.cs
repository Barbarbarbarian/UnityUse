#nullable enable
using System;
using Newtonsoft.Json;
using UnityUse.Usl;

namespace UnityUse.Runtime.Tasks
{
    /// <summary>
    /// abort 命令（2026-11-10，品味与一致性批次）：用户面对任意任务的中止入口，对象是
    /// task_id——与 status --task-id / task completed marker 同一票据体系，与 MCP tasks/cancel、
    /// 宿主 TaskStop 同构。取代领域命名的 usl_abort。能力分级、如实报告（"沉默即歧义"）：
    /// run_usl 真中止（下一帧边界 + 释放按住输入）；尚未开始的排队意图摘除 + cancelled 终态
    /// + abort marker（Editor 侧 PAQ 注入）；已在执行且 Unity 无公开取消途径的（编译/测试/
    /// 截图/同步脚本）拒绝并说明它会自然跑完。无 task_id 调用 = 中止当前运行中的 USL
    /// （single-flight 保证唯一，usl_abort 无参形态的直系继任）。
    /// </summary>
    public static class TaskAbort
    {
        /// <summary>Editor 侧注入的排队意图取消（PendingActionQueue.TryCancel）。null（Player）= 无排队概念。</summary>
        public static Func<string, bool>? TryCancelQueuedIntent;

        // USL 分派的测试注入（UslScheduler 是交互编辑器真单例，headless 不可造）
        internal static Func<string, bool>? UslAbortForTest;
        internal static Func<string?>? CurrentUslTaskIdForTest;

        public static object Abort(string? parametersJson)
        {
            string? taskId = null;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var p = JsonConvert.DeserializeObject<AbortParams>(parametersJson);
                    taskId = p?.task_id;
                }
                catch (Exception ex)
                {
                    return new AbortResult
                    {
                        success = false, status = "invalid_parameters",
                        message = $"invalid abort parameters: {ex.Message}",
                    };
                }
                if (taskId != null && taskId.Length == 0) taskId = null;
            }

            if (taskId == null)
            {
                // 无参便利形态：当前运行中的 USL（usl_abort 的直系继任）
                var running = CurrentUslTaskId();
                if (running == null)
                    return new AbortResult
                    {
                        success = true, status = "no_abortable_task",
                        message = "no running USL to abort. Pass a task_id (status --tasks lists tasks and states); " +
                                  "queued tasks are cancellable, mid-flight compiles/tests/screenshot runs are not.",
                    };
                taskId = running;
            }

            var record = TaskRegistry.Get(taskId);
            if (record == null)
                return new AbortResult
                {
                    success = false, status = "not_found", task_id = taskId,
                    message = $"no task with id '{taskId}'. status --tasks lists known tasks.",
                };
            if (TaskRegistry.IsTerminal(record.status))
                return new AbortResult
                {
                    success = true, status = $"already_{record.status}", task_id = taskId,
                    message = $"task already reached '{record.status}' — nothing to abort.",
                };

            // working：
            if (record.kind == "run_usl")
            {
                if (AbortUslRun(taskId))
                    return new AbortResult
                    {
                        success = true, status = "abort_requested", task_id = taskId,
                        message = "abort requested; takes effect at the next frame boundary (held inputs released)",
                    };
                return new AbortResult
                {
                    // USL 任务 working 但调度器空闲（刚跨过终态尚未同步的窗口）——如实报告
                    success = false, status = "not_cancellable", task_id = taskId,
                    message = "the USL run is no longer active; re-check with status --task-id.",
                };
            }

            if (TryCancelQueuedIntent?.Invoke(taskId) == true)
                return new AbortResult
                {
                    success = true, status = "cancelled", task_id = taskId,
                    message = "removed from the queue before it started; terminal state is 'cancelled' " +
                              "(error.type=aborted_by_user) and an abort marker names this task.",
                };

            return new AbortResult
            {
                success = false, status = "not_cancellable", task_id = taskId,
                message = $"a '{record.kind}' task already in flight cannot be cancelled — Unity exposes no way to " +
                          $"abort it mid-run (compile/test/screenshot); it will finish on its own. Await " +
                          $"\"task completed id={taskId}\" for its real outcome instead of re-submitting.",
            };
        }

        private static string? CurrentUslTaskId()
        {
            if (CurrentUslTaskIdForTest != null) return CurrentUslTaskIdForTest();
            var scheduler = UslScheduler.Instance;
            return scheduler.IsRunning ? scheduler.Snapshot.task_id : null;
        }

        private static bool AbortUslRun(string taskId)
        {
            if (UslAbortForTest != null) return UslAbortForTest(taskId);
            var scheduler = UslScheduler.Instance;
            if (!scheduler.IsRunning || scheduler.Snapshot.task_id != taskId) return false;
            scheduler.RequestAbort();
            return true;
        }

        [Serializable]
        private sealed class AbortParams
        {
            public string? task_id;
        }
    }

    /// <summary>abort 响应（Newtonsoft 物理字段名，wire snake_case 惯例）。</summary>
    [Serializable]
    public sealed class AbortResult
    {
        public bool success;
        public string status = "";
        public string task_id = "";
        public string? message;
    }
}
