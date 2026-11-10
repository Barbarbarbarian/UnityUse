#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 挂起动作队列：统一管理"登记后立即返回、主循环异步执行"的命令意图，
    /// 并通过 SessionState 在域重载（编译/进 Play 触发的"黑障"）后恢复。
    ///
    /// 恢复矩阵（域重载后新域 [InitializeOnLoad] 时执行）：
    ///   queued  + rerun        → 重新执行（还没轮到它，意图仍然有效）
    ///   started + rerun        → 丢弃（重载多半是它自己引发的，完成 marker 已发出）
    ///   *       + preserve     → 保留意图与载荷，由对应 Task 的续办器在新域收口
    ///   *       + abort-marker → 输出与正常完成同名的 marker 日志（success=false），
    ///                          让 get_logs --since/--filter 轮询立即拿到明确终态
    ///   *       + ignore       → 静默丢弃
    ///
    /// 执行器由各命令类在自己的静态构造里 RegisterExecutor 自注册；
    /// [InitializeOnLoad] 各类执行顺序不定，但所有静态构造都先于首次 update Tick，
    /// 因此恢复只入队，分发发生在 Tick。
    /// </summary>
    [InitializeOnLoad]
    public static class PendingActionQueue
    {
        public const string PolicyRerun = "rerun";
        public const string PolicyPreserve = "preserve";
        public const string PolicyAbortMarker = "abort-marker";
        public const string PolicyIgnore = "ignore";

        public const string StatusQueued = "queued";
        public const string StatusStarted = "started";

        private const string SessionStateKey = "UnityUse.PendingActionQueue";
        private const string LogPrefix = "[UnityUse]";

        [Serializable]
        public class PendingIntent
        {
            public string id = "";
            public string kind = "";
            public string? payloadJson;
            public string enqueuedAt = "";
            public string status = StatusQueued;
            public string resumePolicy = PolicyAbortMarker;
            public string? markerName;
        }

        private static readonly List<PendingIntent> _pending = new();
        private static readonly Dictionary<string, Func<PendingIntent, bool>> _executors = new();
        private static readonly object _lock = new();
        private static bool _recovered;
        internal static bool? EditorBusyOverrideForTest;

        /// <summary>恢复时产生的 abort marker 日志（测试可订阅观察）。</summary>
        public static event Action<PendingIntent>? OnAbortMarker;

        static PendingActionQueue()
        {
            TaskRegistry.SetPendingIntentCompleter(Complete);
            EditorApplication.update += Tick;
            // 用户面任务取消（abort 命令）的 Editor 半边：排队意图可撤，已开始/不可达
            UnityUse.Runtime.Tasks.TaskAbort.TryCancelQueuedIntent = TryCancel;
            // 注意：恢复不在静态构造里做，推迟到首次 Tick——
            // 1) LogCommands 的日志订阅在域加载期间完成，恢复时的 abort marker 才能进日志缓冲；
            // 2) 各命令类经 [InitializeOnLoadMethod] 注册执行器，首次 update 前必然就绪，
            //    恢复的 rerun 意图才不会落入"无执行器"分支被误 abort。
        }

        /// <summary>
        /// 用户面取消（abort 命令）：摘除尚未开始的排队意图，落 cancelled 终态并补发 abort
        /// marker（与域重载取消同形，error.type=aborted_by_user）。已开始的返回 false——
        /// 执行器已持有它，取消不可达；不在队列同样 false。
        /// </summary>
        public static bool TryCancel(string id)
        {
            PendingIntent? removed;
            lock (_lock)
            {
                var intent = _pending.FirstOrDefault(i => i.id == id);
                if (intent == null || intent.status != StatusQueued) return false;
                _pending.Remove(intent);
                removed = intent;
            }

            var first = TaskRegistry.Get(removed.id) == null ||
                TaskRegistry.Complete(removed.id, TaskRegistry.StatusCancelled,
                    new { kind = removed.kind, reason = "aborted_by_user" }, "aborted_by_user",
                    "cancelled by abort before it started");
            if (first)
            {
                OnAbortMarker?.Invoke(removed);
                EmitLegacyTerminalMarker(removed, "cancelled by abort");
            }
            return true;
        }

        /// <summary>
        /// 注册某类意图的执行器（供各命令类的 [InitializeOnLoadMethod] 调用）。
        /// 返回值约定：true = 意图保持挂起（异步工作进行中，完成后由执行器自行 Complete(id)，
        /// 域重载时按 resumePolicy 处理）；false = 同步完成，Tick 自动移除。
        /// </summary>
        public static void RegisterExecutor(string kind, Func<PendingIntent, bool> executor)
        {
            lock (_lock)
            {
                _executors[kind] = executor;
            }
        }

        /// <summary>登记一个未接入 TaskRegistry 的意图，返回内部 id。</summary>
        public static string Enqueue(string kind, string? payloadJson, string resumePolicy, string? markerName) =>
            Enqueue(Guid.NewGuid().ToString("N"), kind, payloadJson, resumePolicy, markerName);

        /// <summary>以既有 task_id 登记意图；TaskRegistry 与 PAQ 由此共享同一身份。</summary>
        public static string Enqueue(string taskId, string kind, string? payloadJson, string resumePolicy, string? markerName)
        {
            var intent = new PendingIntent
            {
                id = taskId,
                kind = kind,
                payloadJson = payloadJson,
                enqueuedAt = DateTime.Now.ToString("o"),
                status = StatusQueued,
                resumePolicy = resumePolicy,
                markerName = markerName,
            };
            lock (_lock)
            {
                _pending.Add(intent);
                Persist();
            }
            return intent.id;
        }

        /// <summary>标记意图已完成（正常路径发出 marker 后调用），从队列移除。</summary>
        public static void Complete(string id)
        {
            lock (_lock)
            {
                _pending.RemoveAll(i => i.id == id);
                Persist();
            }
        }

        /// <summary>
        /// 更新意图载荷并落盘。长生命周期执行器(多帧/跨重跑)用它把执行中产生的状态
        /// 写回载荷——局部变量活不过域重载,载荷可以(screenshot_scene_target 的
        /// 原始相机状态还原是首个用户)。
        /// </summary>
        public static void UpdatePayload(string id, string payloadJson)
        {
            lock (_lock)
            {
                var intent = _pending.FirstOrDefault(i => i.id == id);
                if (intent == null) return;
                intent.payloadJson = payloadJson;
                Persist();
            }
        }

        /// <summary>读取执行意图（主线程续办器用）；调用方修改 payload 后仍需 UpdatePayload 持久化。</summary>
        internal static PendingIntent? GetIntent(string id)
        {
            lock (_lock) return _pending.FirstOrDefault(i => i.id == id);
        }

        /// <summary>主循环驱动：首次 Tick 先恢复域重载前的意图，之后空闲时执行所有 queued 意图。</summary>
        private static void Tick()
        {
            if (!_recovered)
            {
                _recovered = true;
                RecoverFromSessionState();
            }

            // PAQ 先恢复 intent，再由任务续办器收口 started 状态，最后才允许新 dispatch。
            RefreshTaskCoordinator.BeforePendingTick();
            PlayModeTaskCoordinator.BeforePendingTick();

            List<PendingIntent> batch;
            lock (_lock)
            {
                if (_pending.Count == 0) return;
                if (EditorBusyOverrideForTest ?? (EditorApplication.isCompiling || EditorApplication.isUpdating)) return;

                batch = new List<PendingIntent>();
                foreach (var intent in _pending)
                {
                    if (intent.status == StatusQueued) batch.Add(intent);
                }
                if (batch.Count == 0) return;
            }

            foreach (var intent in batch)
            {
                Func<PendingIntent, bool>? executor;
                lock (_lock)
                {
                    // 分发前复查状态（可能已被 Complete/其他路径移除）
                    if (!_pending.Contains(intent) || intent.status != StatusQueued) continue;

                    if (!_executors.TryGetValue(intent.kind, out executor))
                    {
                        // 无执行器的种类（如旧版本残留）：明确失败，不能只出队留下 working Task。
                        _pending.Remove(intent);
                        Persist();
                        FailTask(intent, "executor_missing", $"No executor registered for '{intent.kind}'.");
                        continue;
                    }

                    intent.status = StatusStarted;
                    Persist();
                }

                TaskRegistry.Start(intent.id);

                // keepPending=true 表示异步工作进行中（执行器稍后自行 Complete(id)），
                // 域重载时按 resumePolicy 处理；false/异常都视为终结，防止卡死队列
                var keepPending = false;
                try
                {
                    keepPending = executor(intent);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix} pending action '{intent.kind}' failed: {ex}");
                    // TaskRegistry 是已接入任务的唯一终态口；旧命令继续沿用私有 marker。
                    FailTask(intent, "executor_exception", ex.Message);
                }

                if (!keepPending)
                {
                    if (TaskRegistry.HasWorking(intent.id))
                        FailTask(intent, "executor_ended_early", "The executor returned without reaching a task terminal state.");
                    else
                        Complete(intent.id);
                }
            }
        }

        /// <summary>域重载后恢复：按恢复矩阵处理 SessionState 中的残留意图。</summary>
        private static void RecoverFromSessionState()
        {
            List<PendingIntent>? restored = null;
            try
            {
                var json = SessionState.GetString(SessionStateKey, "");
                if (!string.IsNullOrEmpty(json))
                {
                    restored = JsonConvert.DeserializeObject<List<PendingIntent>>(json);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} failed to restore pending actions: {ex.Message}");
            }
            SessionState.EraseString(SessionStateKey);

            if (restored == null || restored.Count == 0) return;

            lock (_lock)
            {
                foreach (var intent in restored)
                {
                    // 逐意图防护:一个意图的处理异常不能吞掉其余意图的终态
                    // (此前 EmitAbortMarker 的订阅者抛异常会让剩余意图既不恢复也无 marker)
                    try
                    {
                        switch (intent.resumePolicy)
                        {
                            case PolicyPreserve:
                                // queued 继续等待执行；started 保持原阶段，由任务续办器读取 payload 收口。
                                _pending.Add(intent);
                                break;
                            case PolicyRerun when intent.status == StatusQueued:
                                // 重新排队等 Tick 执行
                                intent.status = StatusQueued;
                                _pending.Add(intent);
                                break;
                            case PolicyRerun:
                                // started + rerun 不重放；已登记 Task 即使无旧 marker 也必须终结。
                                if (TaskRegistry.Get(intent.id) != null || !string.IsNullOrEmpty(intent.markerName))
                                    EmitAbortMarker(intent);
                                break;
                            case PolicyAbortMarker:
                                EmitAbortMarker(intent);
                                break;
                            case PolicyIgnore when TaskRegistry.Get(intent.id) != null:
                                EmitAbortMarker(intent);
                                break;
                            // 未登记的 ignore：保持静默丢弃
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"{LogPrefix} recovery of pending action '{intent.kind}' failed: {ex}");
                    }
                }
                // 恢复出的 queued 意图需要重新落盘（供再次重载时恢复）
                if (_pending.Count > 0) Persist();
            }
        }

        /// <summary>domain reload 的统一取消口；旧 marker 只在首次终态时补发。</summary>
        private static void EmitAbortMarker(PendingIntent intent)
        {
            var first = TaskRegistry.Get(intent.id) == null ||
                TaskRegistry.Complete(intent.id, TaskRegistry.StatusCancelled,
                    new { kind = intent.kind, reason = "domain_reload" }, "domain_reload", "aborted by domain reload");
            if (!first) return;

            OnAbortMarker?.Invoke(intent);
            EmitLegacyTerminalMarker(intent, "aborted by domain reload");
        }

        private static void FailTask(PendingIntent intent, string errorType, string message)
        {
            var first = TaskRegistry.Get(intent.id) == null ||
                TaskRegistry.Complete(intent.id, TaskRegistry.StatusFailed,
                    new { kind = intent.kind }, errorType, message);
            if (first) EmitLegacyTerminalMarker(intent, message);
        }

        private static void EmitLegacyTerminalMarker(PendingIntent intent, string error)
        {
            if (string.IsNullOrEmpty(intent.markerName)) return;
            var payload = JsonConvert.SerializeObject(new
            {
                success = false,
                error,
                kind = intent.kind,
                task_id = intent.id,
                enqueued_at = intent.enqueuedAt,
                aborted_at = DateTime.Now.ToString("o"),
            });
            Debug.Log($"{LogPrefix} ===== {intent.markerName}: {payload} =====");
        }

        /// <summary>把当前队列镜像到 SessionState（跨域重载存活）。</summary>
        private static void Persist()
        {
            try
            {
                SessionState.SetString(SessionStateKey, JsonConvert.SerializeObject(_pending));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} failed to persist pending actions: {ex.Message}");
            }
        }

        // ── 测试辅助 ──

        /// <summary>当前挂起数量（测试断言用）。</summary>
        public static int PendingCount
        {
            get { lock (_lock) { return _pending.Count; } }
        }

        /// <summary>测试用：SessionState 键名（供测试直接构造恢复场景）。</summary>
        public static string PersistKey => SessionStateKey;

        /// <summary>测试用：手动触发恢复流程（模拟域重载后的恢复）。</summary>
        public static void RecoverForTest() => RecoverFromSessionState();
        public static void MarkRecoveredForTest() => _recovered = true;
        public static void TickForTest() => Tick();

        /// <summary>只清内存、保留 SessionState，用于模拟 domain reload。</summary>
        public static void ClearMemoryForTest() { lock (_lock) _pending.Clear(); }

        /// <summary>清空队列与 SessionState（测试隔离用）。</summary>
        public static void ClearForTest()
        {
            lock (_lock)
            {
                _pending.Clear();
                _recovered = false;
                EditorBusyOverrideForTest = null;
                Persist();
            }
        }
    }
}
