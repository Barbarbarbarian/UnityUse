#nullable enable
using System;
using UnityEditor;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 长脚本的可取消进度条（Editor 侧 OnStatementBoundary 注入；脚本没有墙钟超时，
    /// 2026-11-10 移除——取消进度条是"脚本跑太久"的人工出路，见 ExecutorSettings 头注）。
    /// 首 1 秒静默（短脚本零打扰）；之后在语句边界节流刷新"executing line N"；
    /// 用户点取消 → ScriptRuntimeException 中止（已执行语句不回滚——消息如实披露）。
    /// batchmode/headless（-batchMode）：不注入回调，本类不参与。
    /// </summary>
    internal static class ScriptProgressCancellation
    {
        internal const double ShowAfterMs = 1000;
        internal const double RefreshEveryMs = 400;

        private static double _lastShownMs = -1;

        /// <summary>每次脚本开始（OnContextInitialized 注入点）重置节流状态。</summary>
        internal static void Reset() => _lastShownMs = -1;

        /// <summary>节流决策（纯函数，headless 单测锁定）：未到显示阈值或未到刷新间隔不显示。</summary>
        internal static bool ShouldRefresh(double elapsedMs, double lastShownMs) =>
            elapsedMs >= ShowAfterMs && (lastShownMs < 0 || elapsedMs - lastShownMs >= RefreshEveryMs);

        /// <summary>语句边界回调：节流显示 + 取消检查。返回 true = 用户点了取消。</summary>
        internal static void Check(ExecutionContext ctx)
        {
            var elapsedMs = (DateTime.Now - ctx.StartTime).TotalMilliseconds;
            if (!ShouldRefresh(elapsedMs, _lastShownMs)) return;
            _lastShownMs = elapsedMs;

            var cancelled = EditorUtility.DisplayCancelableProgressBar(
                "UCMD script", $"executing line {ctx.CurrentLine} (cancel to stop; earlier lines already took effect)", -1f);
            if (!cancelled) return;

            Clear();
            throw new ScriptRuntimeException(ctx.CurrentLine, ctx.CurrentColumn,
                "cancelled by user — statements executed before this point already took effect " +
                "and are NOT rolled back; verify the current state instead of re-running");
        }

        internal static void Clear()
        {
            _lastShownMs = -1;
            EditorUtility.ClearProgressBar();
        }
    }
}
