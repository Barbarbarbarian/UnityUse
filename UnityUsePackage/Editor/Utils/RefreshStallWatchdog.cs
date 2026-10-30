#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// refresh_assets 停滞看门狗（D18，2026-10-30 BioMed 管线停摆事故）：主循环在重导入/
    /// 焦点切换中停摆时，refresh_assets 照样返回成功时间戳、编译从未被调度，agent 把
    /// get_logs "0 errors" 误读为"干净"，30 分钟盲循环（真实事故）。本看门狗在每条
    /// refresh 请求编译后布防，对 D18 的精确签名发出 error 级警报：
    ///
    ///   编译请求 ≥120s 无人接手（既没在编译也没在导入）
    ///   且 存在源文件新于已编译 dll 的程序集（复用 TestCommands.FindStaleAssemblies）
    ///
    /// 合取的两个分支各自排除一类良性场景：无变更的空转 refresh（请求无人接手但 dll
    /// 新鲜）不报警；慢而正常的编译/导入（isCompiling/isUpdating 置位 → 请求已接手）
    /// 不报警。警报措辞只陈述事实（"0 errors 是空洞不是干净"），适用于"确实停滞"和
    /// "导入慢到 2 分钟还没轮到编译"两种情形——两者都要求 agent 停止把静默当干净。
    ///
    /// 生命周期：基于 EditorApplication.update 的 tick；正常路径（编译发生 → 域重载）
    /// 静态委托随域销毁自然解除——看门狗只在"没有重载发生"的停滞路径存活，这正是
    /// 它要守的路径。请求被接手/完成时 tick 自拆。
    /// </summary>
    public static class RefreshStallWatchdog
    {
        /// <summary>请求无人接体的判定窗口（与 EditorCompileGate.DeferTimeout / run_tests 沉降超时对齐）。</summary>
        private static readonly TimeSpan AlarmAfter = TimeSpan.FromSeconds(120);

        /// <summary>警报重复间隔：停滞持续时每 60s 再叫一次（30 分钟静默 → 持续尖叫）。</summary>
        private static readonly TimeSpan RepeatEvery = TimeSpan.FromSeconds(60);

        private static bool _armed;
        private static DateTime _lastAlarmUtc = DateTime.MinValue;

        /// <summary>布防（幂等）。refresh_assets 请求编译后调用。</summary>
        public static void Arm()
        {
            if (_armed) return;
            _armed = true;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            // 请求已被接手并完成（compilationFinished 清标）→ 自拆
            if (!EditorCompileGate.RequestPending)
            {
                Disarm();
                return;
            }

            if (!EditorCompileGate.RequestUnansweredForAtLeast(AlarmAfter)) return;
            if (DateTime.UtcNow - _lastAlarmUtc < RepeatEvery) return;

            var stale = Commands.TestCommands.FindStaleAssemblies(null);
            var message = EvaluateAlarm(stale);
            if (message == null) return;

            _lastAlarmUtc = DateTime.UtcNow;
            Debug.LogError(message);
        }

        private static void Disarm()
        {
            if (!_armed) return;
            _armed = false;
            EditorApplication.update -= Tick;
        }

        /// <summary>
        /// 警报判定（纯函数，单测锁定）：请求未响应 + 存在陈旧程序集 → 警报消息；否则 null。
        /// 签名见类注释——两个分支的良性排除是判定的核心，不是噪音。
        /// </summary>
        internal static string? EvaluateAlarm(List<string> staleAssemblies)
        {
            if (staleAssemblies.Count == 0) return null;
            var first = staleAssemblies[0];
            var more = staleAssemblies.Count > 1 ? $" (+{staleAssemblies.Count - 1} more)" : "";
            return
                $"[UnityUse] refresh_assets DEGRADED: compilation was requested but has NOT started within " +
                $"{(int)AlarmAfter.TotalSeconds}s, and {staleAssemblies.Count} assemblies have sources newer than their " +
                $"compiled dlls ({first}{more}). The editor may be stalled (heavy import / focus throttling) — " +
                $"'no compile errors' is EMPTY, not clean. Foreground the editor or verify the dll mtime " +
                $"(Library/ScriptAssemblies) before trusting console silence.";
        }
    }
}
