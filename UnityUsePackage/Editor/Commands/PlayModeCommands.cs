#nullable enable
using System;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// Play 模式切换命令（Editor only）。
    ///
    /// 进入/退出 Play 都会触发域重载（管道短暂断开），因此语义是"先响应、后执行"：
    /// 命令立即返回 stub，实际切换由 PendingActionQueue 在下一帧执行。
    /// 意图策略为 ignore——模式切换不可重放（域重载后若重复触发会在 Play 间来回弹跳）。
    ///
    /// 完成确认两条路径（幂等，任选）：
    ///   1. ping 的 is_playing 字段（CLI --wait 轮询此字段）
    ///   2. get_logs --filter "play mode changed"（SessionInfo 在 playModeStateChanged 时打日志行）
    /// </summary>
    internal static class PlayModeCommands
    {
        private const string KindPlayMode = "play_mode";

        [InitializeOnLoadMethod]
        private static void RegisterPendingExecutor()
        {
            PendingActionQueue.RegisterExecutor(KindPlayMode, ExecutePlayMode);
        }

        /// <summary>设置 Play 模式。参数：action=enter|exit|toggle（默认 toggle）。</summary>
        public static PlayModeResult SetPlayMode(string? parametersJson)
        {
            var action = "toggle";
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<PlayModeParams>(parametersJson!);
                    if (parsed != null && !string.IsNullOrEmpty(parsed.action))
                        action = parsed.action!.ToLowerInvariant();
                }
                catch (Exception ex)
                {
                    return new PlayModeResult { success = false, status = "error", error = $"Invalid parameters: {ex.Message}" };
                }
            }

            if (action != "enter" && action != "exit" && action != "toggle")
            {
                return new PlayModeResult
                {
                    success = false,
                    status = "error",
                    error = $"Unknown action '{action}'. Supported: enter, exit, toggle."
                };
            }

            var isPlaying = EditorApplication.isPlaying;
            var targetPlaying = action switch
            {
                "enter" => true,
                "exit" => false,
                _ => !isPlaying, // toggle
            };

            // 正在过渡中（进入 Play 前的编译/等待阶段）
            if (EditorApplication.isPlayingOrWillChangePlaymode != isPlaying)
            {
                return new PlayModeResult
                {
                    success = false,
                    status = "busy",
                    mode = isPlaying ? "play" : "edit",
                    error = "A play mode transition is already in progress. Poll ping is_playing for the final state."
                };
            }

            if (targetPlaying == isPlaying)
            {
                return new PlayModeResult
                {
                    success = true,
                    status = "noop",
                    mode = isPlaying ? "play" : "edit",
                    message = $"Already in {(isPlaying ? "play" : "edit")} mode."
                };
            }

            if (targetPlaying)
            {
                var refresh = TaskRegistry.ListActiveAndRecent()
                    .FirstOrDefault(t => t.kind == SceneCommands.KindRefreshAssets && t.status == TaskRegistry.StatusWorking);
                if (refresh != null)
                {
                    return new PlayModeResult
                    {
                        success = false,
                        status = "busy",
                        mode = isPlaying ? "play" : "edit",
                        error = "refresh_assets is waiting for Edit mode or compiling; wait for it before entering Play.",
                        blocking_task_id = refresh.task_id,
                    };
                }
            }

            if (TaskRegistry.HasActiveKind(KindPlayMode))
            {
                return new PlayModeResult
                {
                    success = false,
                    status = "busy",
                    mode = isPlaying ? "play" : "edit",
                    error = "Another play_mode task is still waiting for its target state; query status --tasks first."
                };
            }

            var taskId = TaskRegistry.Schedule(KindPlayMode);
            PendingActionQueue.Enqueue(taskId, KindPlayMode,
                PlayModeTaskCoordinator.CreatePayload(targetPlaying),
                PendingActionQueue.PolicyPreserve, "play mode changed");

            var targetMode = targetPlaying ? "play" : "edit";
            return new PlayModeResult
            {
                success = true,
                task_id = taskId,
                status = TaskRegistry.StatusWorking,
                completion_marker = $"task completed id={taskId}",
                mode = targetMode,
                message = $"Play mode switch to '{targetMode}' scheduled. Wait for " +
                          $"task completed id={taskId} (survives the reload it triggers)."
            };
        }

        /// <summary>执行器：下一帧发起切换，终态由 PlayModeTaskCoordinator 观察。</summary>
        private static bool ExecutePlayMode(PendingActionQueue.PendingIntent intent)
        {
            var payload = JsonConvert.DeserializeObject<PlayModePayload>(intent.payloadJson ?? "{}");
            if (payload == null)
                throw new InvalidOperationException("play_mode: invalid persisted payload.");

            TaskRegistry.SetPhase(intent.id, "switching");
            if (payload.target_playing != EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = payload.target_playing;
            }
            return true;
        }

        #region Models

        [Serializable]
        private class PlayModeParams
        {
            public string? action;
        }

        [Serializable]
        private class PlayModePayload
        {
            public bool target_playing;
        }

        [Serializable]
        public class PlayModeResult
        {
            public bool success;
            public string task_id = "";
            public string status = "";
            public string completion_marker = "";
            public string mode = "";
            public string? message;
            public string? error;
            public string blocking_task_id = "";
        }

        #endregion
    }
}
