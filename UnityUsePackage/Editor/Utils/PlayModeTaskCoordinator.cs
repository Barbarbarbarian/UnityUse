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
    /// play_mode 的跨帧/跨 reload 续办器。切换本身不可重放；只观察最终
    /// Entered 状态是否等于目标，超时或稳定偏航则失败。
    /// </summary>
    [InitializeOnLoad]
    internal static class PlayModeTaskCoordinator
    {
        private static readonly TimeSpan TimeoutAfter = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan WrongStateQuietAfter = TimeSpan.FromSeconds(2);
        private const string SourcePlayModeStateChanged = "play_mode_state_changed";
        private const string SourceStableStatePoll = "stable_state_poll";
        private const string SourceTimeout = "timeout";
        private const string SourceStableWrongState = "stable_wrong_state";
        internal static bool? PlayingOverrideForTest;
        internal static bool? PlayingOrWillChangeOverrideForTest;
        internal static Func<DateTime>? UtcNowOverrideForTest;

        [Serializable]
        private sealed class PlayModeState
        {
            public bool target_playing;
            public long requested_at_ticks;
        }

        static PlayModeTaskCoordinator()
        {
            if (SessionInfo.IsSubprocess()) return;
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        internal static string CreatePayload(bool targetPlaying) => JsonConvert.SerializeObject(new PlayModeState
        {
            target_playing = targetPlaying,
            requested_at_ticks = UtcNow().Ticks,
        });

        /// <summary>PAQ 恢复后、dispatch 前调用；处理 reload 后已稳定的目标状态。</summary>
        internal static void BeforePendingTick()
        {
            foreach (var record in ActiveTasks())
                Tick(record, PendingActionQueue.GetIntent(record.task_id));
        }

        internal static void HandlePlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode &&
                change != PlayModeStateChange.EnteredEditMode) return;

            foreach (var record in ActiveTasks())
            {
                var intent = PendingActionQueue.GetIntent(record.task_id);
                if (intent == null)
                {
                    Debug.Log($"[UnityUse] play mode target event deferred: intent not recovered " +
                              $"task_id={record.task_id} change={change}");
                    continue;
                }
                var state = ReadState(intent);
                if (IsPlaying == state.target_playing)
                    Complete(record.task_id, state, TaskRegistry.StatusCompleted,
                        "reached_target", SourcePlayModeStateChanged);
            }
        }

        private static void Tick(TaskRecord record, PendingActionQueue.PendingIntent? intent)
        {
            if (intent == null) return;
            var state = ReadState(intent);
            var stable = IsPlayingOrWillChange == IsPlaying;

            // Entered 事件可能早于 PAQ 恢复；后续 Tick 必须能独立补判稳定目标。
            // 放在 timeout 前，避免到达目标后仍得到 is_playing=true 的 enter timeout。
            if (stable && IsPlaying == state.target_playing)
            {
                Complete(record.task_id, state, TaskRegistry.StatusCompleted,
                    "reached_target", SourceStableStatePoll);
                return;
            }

            var age = UtcNow() - new DateTime(state.requested_at_ticks, DateTimeKind.Utc);
            if (age >= TimeoutAfter)
            {
                Complete(record.task_id, state, TaskRegistry.StatusFailed, "timeout", SourceTimeout,
                    $"Play mode did not reach {(state.target_playing ? "play" : "edit")} within 120s.");
                return;
            }

            // 过渡中不判偏航；完全稳定后仍不是目标 = 编译拒绝/外部切换抢先。
            if (stable && IsPlaying != state.target_playing && age >= WrongStateQuietAfter)
            {
                Complete(record.task_id, state, TaskRegistry.StatusFailed,
                    "target_not_reached", SourceStableWrongState,
                    $"Play mode stabilized in {(IsPlaying ? "play" : "edit")} mode instead of the requested target.");
            }
        }

        private static bool IsPlaying => PlayingOverrideForTest ?? EditorApplication.isPlaying;
        private static bool IsPlayingOrWillChange =>
            PlayingOrWillChangeOverrideForTest ?? EditorApplication.isPlayingOrWillChangePlaymode;
        private static DateTime UtcNow() => UtcNowOverrideForTest?.Invoke() ?? DateTime.UtcNow;

        private static List<TaskRecord> ActiveTasks() =>
            TaskRegistry.ListActiveAndRecent()
                .Where(r => r.kind == "play_mode" && r.status == TaskRegistry.StatusWorking)
                .ToList();

        private static PlayModeState ReadState(PendingActionQueue.PendingIntent intent)
        {
            try { return JsonConvert.DeserializeObject<PlayModeState>(intent.payloadJson ?? "{}") ?? new PlayModeState(); }
            catch { return new PlayModeState(); }
        }

        private static void Complete(
            string taskId, PlayModeState state, string status, string reason,
            string completionSource, string? errorMessage = null)
        {
            var mode = state.target_playing ? "play" : "edit";
            var first = TaskRegistry.Complete(
                taskId, status,
                new { reason, mode, is_playing = IsPlaying, completion_source = completionSource },
                reason, errorMessage);
            if (!first) return;
            // 退出方向的完成发生在 EnteredEditMode 处理器里——正是退出 Play 的日志黑障窗口
            // （Unity 此时不再派发 logMessageReceived），走送达校验的发射路径才能进日志环
            UnityUse.Editor.Commands.LogCommands.LogCaptured(
                $"[UnityUse] play mode changed mode={mode} task_id={taskId} " +
                $"completion_source={completionSource}");
        }
    }
}
