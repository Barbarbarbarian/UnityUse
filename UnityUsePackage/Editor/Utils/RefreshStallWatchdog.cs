#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Utils
{
    /// <summary>按 task_id 归属的 D18 停滞警报；终态与超时收口由 RefreshTaskCoordinator 负责。</summary>
    internal static class RefreshStallWatchdog
    {
        private static readonly TimeSpan AlarmAfter = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan RepeatEvery = TimeSpan.FromSeconds(60);
        private static readonly Dictionary<string, DateTime> _lastAlarmUtc = new();
        private static bool _subscribed;

        public static void Arm(string taskId)
        {
            if (!_lastAlarmUtc.ContainsKey(taskId))
                _lastAlarmUtc[taskId] = DateTime.MinValue;
            if (_subscribed) return;
            _subscribed = true;
            EditorApplication.update += Tick;
        }

        public static void Disarm(string taskId)
        {
            _lastAlarmUtc.Remove(taskId);
            if (_lastAlarmUtc.Count > 0 || !_subscribed) return;
            EditorApplication.update -= Tick;
            _subscribed = false;
        }

        private static void Tick()
        {
            foreach (var taskId in _lastAlarmUtc.Keys.ToArray())
            {
                var record = TaskRegistry.Get(taskId);
                if (record == null || record.status != TaskRegistry.StatusWorking ||
                    !EditorCompileGate.RequestPendingFor(taskId))
                {
                    Disarm(taskId);
                    continue;
                }

                if (!EditorCompileGate.RequestUnansweredForAtLeast(taskId, AlarmAfter)) continue;
                if (DateTime.UtcNow - _lastAlarmUtc[taskId] < RepeatEvery) continue;

                var stale = Commands.TestCommands.FindStaleAssemblies(null);
                var message = EvaluateAlarm(stale);
                if (message == null) continue;

                _lastAlarmUtc[taskId] = DateTime.UtcNow;
                Debug.LogError($"{message} task_id={taskId}");
            }
        }

        /// <summary>警报判定保持纯函数，headless 单测锁定。</summary>
        internal static string? EvaluateAlarm(List<string> staleAssemblies)
        {
            if (staleAssemblies.Count == 0) return null;
            var first = staleAssemblies[0];
            var more = staleAssemblies.Count > 1 ? $" (+{staleAssemblies.Count - 1} more)" : "";
            return
                $"[UnityUse] refresh_assets DEGRADED: compilation was requested but has NOT started within " +
                $"{(int)AlarmAfter.TotalSeconds}s, and {staleAssemblies.Count} assemblies have sources newer than their " +
                $"compiled dlls ({first}{more}). The editor main loop or compilation pipeline may be stalled " +
                $"(modal dialog / synchronous import / compile or assembly-reload lock). 'no compile errors' " +
                $"is EMPTY, not clean. Check the refresh task phase, editor update heartbeat, import/compile " +
                $"state and assembly-reload locks; verify the dll mtime (Library/ScriptAssemblies) before " +
                $"trusting console silence.";
        }

        public static void ClearForTest()
        {
            foreach (var id in _lastAlarmUtc.Keys.ToArray()) Disarm(id);
        }
    }
}
