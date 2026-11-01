#nullable enable
using System;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;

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
    public static class PlayModeCommands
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

            // 登记意图：下一帧执行切换；policy=ignore（域重载后不重放，模式切换本身即是效果）
            var payload = new PlayModePayload { target_playing = targetPlaying };
            PendingActionQueue.Enqueue(KindPlayMode, JsonConvert.SerializeObject(payload),
                PendingActionQueue.PolicyIgnore, "play mode changed");

            var targetMode = targetPlaying ? "play" : "edit";
            return new PlayModeResult
            {
                success = true,
                status = "scheduled",
                mode = targetMode,
                message = $"Play mode switch to '{targetMode}' scheduled. " +
                          "Confirm via await_log --since <response timestamp> --filter \"play mode changed\"."
            };
        }

        /// <summary>执行器：下一帧执行切换。同步完成（域重载由 Unity 随后触发），返回 false。</summary>
        private static bool ExecutePlayMode(PendingActionQueue.PendingIntent intent)
        {
            var payload = JsonConvert.DeserializeObject<PlayModePayload>(intent.payloadJson ?? "{}");
            if (payload == null) return false;

            if (payload.target_playing != EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = payload.target_playing;
            }
            return false;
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
            public string status = "";
            public string mode = "";
            public string? message;
            public string? error;
        }

        #endregion
    }
}
