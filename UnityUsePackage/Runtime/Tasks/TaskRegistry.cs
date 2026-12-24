#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace UnityUse.Runtime.Tasks
{
    /// <summary>Agent 可见的异步任务记录。只放公开状态与小型结果，内部执行 payload 留在 PAQ。</summary>
    [Serializable]
    internal sealed class TaskRecord
    {
        public string task_id = "";
        public string kind = "";
        public string status = TaskRegistry.StatusWorking;
        public string phase = TaskRegistry.PhaseScheduled;
        public int attempt = 1;
        public string scheduled_at = "";
        public string? started_at;
        public string? completed_at;
        public bool survives_reload = TaskRegistry.DefaultSurvivesReload;
        public bool survives_editor_restart = false;
        public JToken? result;
        public JToken? error;
    }

    /// <summary>
    /// Editor 以 SessionState 跨 domain reload 保存任务；Player 仅保存进程内存。
    /// 两种宿主都不承诺进程重启恢复。
    /// </summary>
#if UNITY_EDITOR
    [InitializeOnLoad]
#endif
    internal static class TaskRegistry
    {
        public const string StatusWorking = "working";
        public const string StatusCompleted = "completed";
        public const string StatusFailed = "failed";
        public const string StatusCancelled = "cancelled";

        public const string PhaseScheduled = "scheduled";
        public const string PhaseStarted = "started";
        public const string PhaseDone = "done";

        public const bool DefaultSurvivesReload =
#if UNITY_EDITOR
            true;
#else
            false;
#endif

        private const string SessionStateKey = "UnityUse.TaskRegistry.v1";
        private const string LogPrefix = "[UnityUse]";
        private const int MaxCompletedTasks = 100;

        private static readonly Dictionary<string, TaskRecord> _tasks = new();
        private static readonly object _lock = new();

        [Serializable]
        private sealed class Snapshot
        {
            public int version = 1;
            public List<TaskRecord> tasks = new();
        }

        /// <summary>Editor 程序集注入的 PAQ 清理钩子；Runtime 不设置。</summary>
        private static Action<string>? _completePendingIntent;

        /// <summary>
        /// Editor 程序集注入的任务日志发射器（Editor 的 LogCommands.LogCaptured：发完核对
        /// 是否真进了日志环）；Runtime 不设置，直接 Debug.Log。任务标记（task completed id=…）
        /// 是 agent await_log 的锚点，而退出 Play 的过渡窗口里 Unity 不派发日志回调——
        /// 经发射器走直达路径，标记才不依赖事件派发。
        /// </summary>
        private static Action<string>? _logEmitter;

        static TaskRegistry()
        {
#if UNITY_EDITOR
            if (IsSubprocess()) return;
            Restore();
#endif
        }

        public static void SetPendingIntentCompleter(Action<string>? completer) => _completePendingIntent = completer;

        public static void SetLogEmitter(Action<string>? emitter) => _logEmitter = emitter;

        private static void EmitLog(string message)
        {
            if (_logEmitter != null) _logEmitter(message);
            else Debug.Log(message);
        }

        private static bool IsSubprocess()
        {
#if UNITY_EDITOR
            foreach (var arg in Environment.GetCommandLineArgs())
                if (arg == "-batchMode" || arg == "-adb2") return true;
            return false;
#else
            return false;
#endif
        }

        /// <summary>登记任务并持久化后才允许调用方把 task_id 写入 stub 响应。</summary>
        public static string Schedule(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) throw new ArgumentException("Task kind is required", nameof(kind));

            TaskRecord record;
            lock (_lock)
            {
                var id = NextIdLocked(kind);
                record = new TaskRecord
                {
                    task_id = id,
                    kind = kind,
                    scheduled_at = Now(),
                };
                _tasks.Add(id, record);
                PersistLocked();
            }

            EmitLog($"{LogPrefix} task scheduled id={record.task_id} kind={kind}");
            return record.task_id;
        }

        /// <summary>标记实际开始执行。未登记的任务 ID 是旧 PAQ 意图，静默忽略。</summary>
        public static void Start(string taskId)
        {
            TaskRecord? record;
            var emit = false;
            lock (_lock)
            {
                if (!_tasks.TryGetValue(taskId, out record) || record.status != StatusWorking) return;
                if (record.phase != PhaseScheduled) return;

                record.phase = PhaseStarted;
                record.started_at ??= Now();
                PersistLocked();
                emit = true;
            }

            if (emit)
                EmitLog($"{LogPrefix} task started id={record.task_id} kind={record.kind} attempt={record.attempt}");
        }

        public static void SetPhase(string taskId, string phase)
        {
            TaskRecord? record;
            var emit = false;
            lock (_lock)
            {
                if (!_tasks.TryGetValue(taskId, out record) || record.status != StatusWorking) return;
                if (record.phase == phase) return;

                record.phase = phase;
                PersistLocked();
                emit = true;
            }

            if (emit)
                EmitLog($"{LogPrefix} task phase id={record.task_id} kind={record.kind} phase={phase}");
        }

        /// <summary>写入唯一终态。重复或迟到完成不改变记录，也不重复发 marker。</summary>
        public static bool Complete(
            string taskId,
            string status,
            object? result = null,
            string? errorType = null,
            string? errorMessage = null)
        {
            if (status != StatusCompleted && status != StatusFailed && status != StatusCancelled)
                throw new ArgumentException($"Invalid terminal task status: {status}", nameof(status));

            TaskRecord? record;
            lock (_lock)
            {
                if (!_tasks.TryGetValue(taskId, out record) || record.status != StatusWorking) return false;

                record.status = status;
                record.phase = PhaseDone;
                record.completed_at = Now();
                record.result = ToToken(result);
                record.error = status == StatusCompleted
                    ? null
                    : new JObject
                    {
                        ["type"] = errorType ?? "task_failed",
                        ["message"] = errorMessage ?? "Task did not complete successfully.",
                    };
                TrimCompletedLocked();
                PersistLocked();
            }

            // Registry 先落终态：即使后面的日志被 reload 截断，pull 仍能恢复真值。
            _completePendingIntent?.Invoke(taskId);
            var json = JsonConvert.SerializeObject(record, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
            });
            EmitLog($"{LogPrefix} task completed id={record.task_id} kind={record.kind} status={record.status}: {json}");
            return true;
        }

        public static TaskRecord? Get(string taskId)
        {
            lock (_lock)
            {
                return _tasks.TryGetValue(taskId, out var record) ? Clone(record) : null;
            }
        }

        public static bool HasWorking(string taskId)
        {
            lock (_lock)
                return _tasks.TryGetValue(taskId, out var record) && record.status == StatusWorking;
        }

        public static bool HasActiveKind(string kind)
        {
            lock (_lock)
                return _tasks.Values.Any(r => r.kind == kind && r.status == StatusWorking);
        }

        /// <summary>活跃任务全部保留；完成历史用于响应丢失后的恢复与中途加入查询。</summary>
        public static List<TaskRecord> ListActiveAndRecent()
        {
            lock (_lock)
            {
                return _tasks.Values
                    .OrderByDescending(r => r.scheduled_at, StringComparer.Ordinal)
                    .Select(Clone)
                    .ToList();
            }
        }

        public static bool IsTerminal(string status) =>
            status == StatusCompleted || status == StatusFailed || status == StatusCancelled;

        private static string NextIdLocked(string kind)
        {
            var candidate = UtcNowOverride?.Invoke() ?? DateTime.UtcNow;
            while (true)
            {
                var stamp = candidate.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
                var id = $"{kind}_{stamp}";
                if (!_tasks.ContainsKey(id)) return id;
                candidate = candidate.AddMilliseconds(1);
            }
        }

        private static void TrimCompletedLocked()
        {
            var completed = _tasks.Values
                .Where(r => IsTerminal(r.status))
                .OrderByDescending(r => r.completed_at, StringComparer.Ordinal)
                .ToList();
            foreach (var stale in completed.Skip(MaxCompletedTasks))
                _tasks.Remove(stale.task_id);
        }

        private static void Restore()
        {
            lock (_lock)
            {
                _tasks.Clear();
#if UNITY_EDITOR
                try
                {
                    var json = SessionState.GetString(SessionStateKey, "");
                    if (string.IsNullOrEmpty(json)) return;
                    var snapshot = JsonConvert.DeserializeObject<Snapshot>(json);
                    if (snapshot?.tasks == null) return;
                    foreach (var record in snapshot.tasks)
                    {
                        if (!string.IsNullOrEmpty(record.task_id))
                            _tasks[record.task_id] = record;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"{LogPrefix} failed to restore task registry: {ex.Message}");
                    _tasks.Clear();
                }
#endif
            }
        }

        private static void PersistLocked()
        {
#if UNITY_EDITOR
            try
            {
                var snapshot = new Snapshot { tasks = _tasks.Values.ToList() };
                SessionState.SetString(SessionStateKey, JsonConvert.SerializeObject(snapshot));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} failed to persist task registry: {ex.Message}");
            }
#endif
        }

        private static TaskRecord Clone(TaskRecord record) => new()
        {
            task_id = record.task_id,
            kind = record.kind,
            status = record.status,
            phase = record.phase,
            attempt = record.attempt,
            scheduled_at = record.scheduled_at,
            started_at = record.started_at,
            completed_at = record.completed_at,
            survives_reload = record.survives_reload,
            survives_editor_restart = record.survives_editor_restart,
            result = record.result?.DeepClone(),
            error = record.error?.DeepClone(),
        };

        private static JToken? ToToken(object? value)
        {
            if (value == null) return null;
            if (value is JToken token) return token.DeepClone();
            return JToken.FromObject(value);
        }

        private static string Now() => DateTime.Now.ToString("o");

        // ── 测试辅助 ──
        public static string PersistKey => SessionStateKey;
        public static int Count { get { lock (_lock) return _tasks.Count; } }
        public static Func<DateTime>? UtcNowOverride;
        public static Action<string>? LogEmitterForTest => _logEmitter;
        public static void RestoreForTest() => Restore();
        public static void ClearMemoryForTest() => ClearRecordsForTest(persist: false);

        public static void ClearForTest() => ClearRecordsForTest(persist: true);

        private static void ClearRecordsForTest(bool persist)
        {
            lock (_lock)
            {
                // NUnit 夹具会清空全局状态来隔离自己；正在执行这些夹具的 run_tests Task
                // 必须幸存，否则外层任务在 RunFinished 时已经无从登记。
                var activeRunTests = _tasks.Values
                    .Where(r => r.kind == "run_tests" && r.status == StatusWorking)
                    .ToList();
                _tasks.Clear();
                foreach (var task in activeRunTests) _tasks[task.task_id] = task;
                UtcNowOverride = null;
                if (persist) PersistLocked();
            }
        }
    }
}
