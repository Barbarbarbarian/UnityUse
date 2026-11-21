#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 编译沉降闸门：run_tests/scan_test 等待本包发起的编译请求沉降。
    /// 请求按 task_id 归属，聚合 IsSettling 视图继续服务既有测试命令。
    /// </summary>
    internal static class EditorCompileGate
    {
        private const string LegacyRequestId = "";
        private static readonly Dictionary<string, Stopwatch> _requests = new();

        private static readonly TimeSpan RequestStaleAfter = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan DeferTimeout = TimeSpan.FromSeconds(120);

        static EditorCompileGate()
        {
            CompilationPipeline.compilationFinished += _ =>
            {
                var finished = _requests.ToArray();
                _requests.Clear();
                foreach (var request in finished)
                {
                    if (request.Key.Length == 0) continue;
                    UnityEngine.Debug.Log(
                        $"[UnityUse] script compile completed in {request.Value.ElapsedMilliseconds}ms " +
                        $"id={request.Key} (compile requested)");
                }

                var taskIds = finished.Select(r => r.Key).Where(id => id.Length > 0).ToArray();
                if (taskIds.Length > 0)
                    RefreshTaskCoordinator.OnCompilationFinished(taskIds);
            };
        }

        /// <summary>旧调用方的聚合请求标记；新异步任务应传 task_id。</summary>
        public static void MarkRequested() => MarkRequested(LegacyRequestId);

        /// <summary>在调用 CompilationPipeline.RequestScriptCompilation 之前打标。</summary>
        public static void MarkRequested(string taskId)
        {
            _requests[taskId] = Stopwatch.StartNew();
        }

        public static void ClearRequest(string taskId) => _requests.Remove(taskId);

        public static bool RequestPending => _requests.Count > 0;

        public static bool RequestPendingFor(string taskId) => _requests.ContainsKey(taskId);

        public static bool RequestUnansweredForAtLeast(TimeSpan after) =>
            !EditorApplication.isCompiling &&
            !EditorApplication.isUpdating &&
            _requests.Values.Any(age => age.Elapsed >= after);

        public static bool RequestUnansweredForAtLeast(string taskId, TimeSpan after) =>
            _requests.TryGetValue(taskId, out var age) &&
            !EditorApplication.isCompiling &&
            !EditorApplication.isUpdating &&
            age.Elapsed >= after;

        /// <summary>编译/导入/任一尚未老化的编译请求存在时为 true。</summary>
        public static bool IsSettling =>
            EditorApplication.isCompiling ||
            EditorApplication.isUpdating ||
            _requests.Values.Any(age => age.Elapsed < RequestStaleAfter);

        /// <summary>沉降后执行 action；超时后按原契约尽最大努力继续。</summary>
        public static void RunWhenSettled(Action action, Action? onTimeout = null)
        {
            if (!IsSettling)
            {
                action();
                return;
            }

            var waited = Stopwatch.StartNew();
            EditorApplication.CallbackFunction? tick = null;
            tick = () =>
            {
                if (IsSettling && waited.Elapsed < DeferTimeout) return;

                EditorApplication.update -= tick;
                if (IsSettling)
                {
                    UnityEngine.Debug.LogWarning(
                        "[UnityUse] deferred action waited >120s for compilation to settle; proceeding anyway");
                    (onTimeout ?? action)();
                    return;
                }

                action();
            };
            EditorApplication.update += tick;
        }

        public static void ClearForTest() => _requests.Clear();
    }
}
