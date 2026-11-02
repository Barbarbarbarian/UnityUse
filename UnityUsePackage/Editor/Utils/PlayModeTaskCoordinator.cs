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
    public static class PlayModeTaskCoordinator
    {
        private static readonly TimeSpan TimeoutAfter = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan WrongStateQuietAfter = TimeSpan.FromSeconds(2);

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
            requested_at_ticks = DateTime.UtcNow.Ticks,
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
                if (intent == null) continue;
                var state = ReadState(intent);
                if (EditorApplication.isPlaying == state.target_playing)
                    Complete(record.task_id, state, TaskRegistry.StatusCompleted, "reached_target");
            }
        }

        private static void Tick(TaskRecord record, PendingActionQueue.PendingIntent? intent)
        {
            if (intent == null) return;
            var state = ReadState(intent);
            var age = DateTime.UtcNow - new DateTime(state.requested_at_ticks, DateTimeKind.Utc);
            if (age >= TimeoutAfter)
            {
                Complete(record.task_id, state, TaskRegistry.StatusFailed, "timeout",
                    $"Play mode did not reach {(state.target_playing ? "play" : "edit")} within 120s.");
                return;
            }

            // 过渡中不判偏航；完全稳定后仍不是目标 = 编译拒绝/外部切换抢先。
            if (EditorApplication.isPlayingOrWillChangePlaymode == EditorApplication.isPlaying &&
                EditorApplication.isPlaying != state.target_playing &&
                age >= WrongStateQuietAfter)
            {
                Complete(record.task_id, state, TaskRegistry.StatusFailed, "target_not_reached",
                    $"Play mode stabilized in {(EditorApplication.isPlaying ? "play" : "edit")} mode instead of the requested target.");
            }
        }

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
            string taskId, PlayModeState state, string status, string reason, string? errorMessage = null)
        {
            var mode = state.target_playing ? "play" : "edit";
            var first = TaskRegistry.Complete(
                taskId, status,
                new { reason, mode, is_playing = EditorApplication.isPlaying },
                reason, errorMessage);
            if (!first) return;
            Debug.Log($"[UnityUse] play mode changed mode={mode} task_id={taskId}");
        }
    }
}
