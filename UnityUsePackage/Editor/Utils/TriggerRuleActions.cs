#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 触发规则的动作词表分发。ExecuteAll 在规则触发帧的主线程回调内顺序执行（原子性＝同一回调内完成）；
    /// 单个动作失败不向外抛（记入 ActionResult），on_error=abort_rest（默认）时中止剩余动作。
    /// 无论成败，管理器都会发终态 marker——证据完整性优先。
    /// 大数据（profiler dump 等）一律走文件，marker 只带 artifacts 路径与小摘要。
    /// </summary>
    internal static class TriggerRuleActions
    {
        private const string LogPrefix = "[UnityUse]";

        public const string PauseEditor = "pause_editor";
        public const string StopPlay = "stop_play";
        public const string ProfilerRecord = "profiler_record";
        public const string ProfilerStop = "profiler_stop";
        public const string ProfileAnalyze = "profile_analyze";
        public const string RunScript = "run_script";
        public const string ScheduleAction = "schedule";
        public const string Log = "log";

        /// <summary>动作类型白名单（登记校验与错误提示共用）。</summary>
        public static readonly string[] AllTypes =
        {
            PauseEditor, StopPlay, ProfilerRecord, ProfilerStop,
            ProfileAnalyze, RunScript, ScheduleAction, Log,
        };

        internal static List<ActionResult> ExecuteAll(TriggerRuleSpec rule)
        {
            var results = new List<ActionResult>();
            var abortRest = rule.on_error != "continue";

            foreach (var action in rule.actions)
            {
                ActionResult result;
                try
                {
                    result = Execute(rule, action);
                }
                catch (Exception ex)
                {
                    result = new ActionResult { type = action.type, ok = false, error = ex.Message };
                }
                results.Add(result);

                if (!result.ok && abortRest) break;
            }
            return results;
        }

        private static ActionResult Execute(TriggerRuleSpec rule, ActionSpec action)
        {
            switch (action.type)
            {
                case PauseEditor:
                    return PauseEditorAction(action);
                case StopPlay:
                    return StopPlayAction();
                case ProfilerRecord:
                    return RecordAction(action);
                case ProfilerStop:
                    return StopRecordingAction();
                case ProfileAnalyze:
                    return AnalyzeAction(action);
                case RunScript:
                    return RunScriptAction(action);
                case ScheduleAction:
                    return ScheduleNestedAction(action);
                case Log:
                    return LogAction(rule, action);
                default:
                    return new ActionResult
                    {
                        type = action.type,
                        ok = false,
                        error = $"unknown action type '{action.type}'. Valid: {string.Join(", ", AllTypes)}",
                    };
            }
        }

        private static ActionResult PauseEditorAction(ActionSpec action)
        {
            EditorApplication.isPaused = action.value;
            return new ActionResult
            {
                type = PauseEditor,
                ok = true,
                detail = action.value ? "paused" : "unpaused",
            };
        }

        private static ActionResult StopPlayAction()
        {
            // 与 PlayModeCommands 相同语义：置 isPlaying=false，域重载由 Unity 随后触发。
            // 规则若要在停 play 后继续存在，用 registration 锚（play_start 锚规则会被 Exit 清场）。
            EditorApplication.isPlaying = false;
            return new ActionResult { type = StopPlay, ok = true, detail = "exiting play mode" };
        }

        private static ActionResult RecordAction(ActionSpec action)
        {
            // 首选 .data 会话（2023.1+，长窗口不受内存缓冲滚动限制）；版本不支持/失败时降级缓冲模式并注明
            if (!string.IsNullOrEmpty(action.session_file))
            {
                var note = "session recording";
                try
                {
                    if (!ProfilerDriverAdapter.TryStartSessionRecording(action.session_file!))
                        note = "session API unavailable on this Unity version (needs 2023.1+); using in-memory buffer";
                }
                catch (ProfilerApiException ex)
                {
                    ProfilerDriverAdapter.SetRecordingEnabled(true);
                    return new ActionResult
                    {
                        type = ProfilerRecord,
                        ok = true,
                        detail = $"{ex.Message}; fell back to in-memory buffer recording",
                    };
                }

                if (note == "session recording")
                {
                    return new ActionResult
                    {
                        type = ProfilerRecord,
                        ok = true,
                        detail = $"session recording -> {action.session_file}",
                        artifacts = { action.session_file! },
                    };
                }

                ProfilerDriverAdapter.SetRecordingEnabled(true);
                return new ActionResult { type = ProfilerRecord, ok = true, detail = note };
            }

            ProfilerDriverAdapter.SetRecordingEnabled(true);
            return new ActionResult { type = ProfilerRecord, ok = true, detail = "buffer recording on" };
        }

        private static ActionResult StopRecordingAction()
        {
            ProfilerDriverAdapter.StopRecording();
            return new ActionResult { type = ProfilerStop, ok = true, detail = "recording stopped" };
        }

        private static ActionResult AnalyzeAction(ActionSpec action)
        {
            // 复用 profile_analyze 命令的完整实现（含预算护栏/缓冲滚动兜底/dump 落盘）
            var parametersJson = JsonConvert.SerializeObject(new
            {
                frames = action.frames > 0 ? action.frames : 0,
                top = action.top > 0 ? action.top : 0,
                dump_path = action.dump_path,
            });
            var r = ProfilerCommands.ProfileAnalyze(parametersJson);

            var result = new ActionResult
            {
                type = ProfileAnalyze,
                ok = r.success,
                error = r.error,
            };
            if (r.capture != null)
                result.detail = $"scanned {r.capture.frames_scanned} frames " +
                                $"({r.capture.first_frame}..{r.capture.last_frame})" +
                                (r.truncated ? " [truncated]" : "");
            if (!string.IsNullOrEmpty(r.dump_path))
                result.artifacts.Add(r.dump_path!);
            if (!string.IsNullOrEmpty(r.dump_error))
                result.detail = (result.detail == null ? "" : result.detail + "; ") +
                                $"dump failed: {r.dump_error}";
            return result;
        }

        private static ActionResult RunScriptAction(ActionSpec action)
        {
            // ScriptRunner 失败会自动 Debug.LogError（get_logs 可见），这里只汇总成败
            var r = ScriptRunner.DoString(action.code ?? string.Empty);
            return new ActionResult
            {
                type = RunScript,
                ok = r.success,
                error = r.error != null ? $"{r.error.message}" : null,
                detail = r.success ? $"{r.total_execution_time_ms:F1}ms" : null,
            };
        }

        private static ActionResult ScheduleNestedAction(ActionSpec action)
        {
            // 时间线编排：动作里登记下一条规则（触发时才校验，锚点=触发时刻）
            var child = TriggerRuleSpecFactory.FromObject(action.spec!);
            var id = TriggerRuleManager.Schedule(child);
            return new ActionResult
            {
                type = ScheduleAction,
                ok = true,
                detail = $"scheduled '{child.name}' ({id})",
            };
        }

        private static ActionResult LogAction(TriggerRuleSpec rule, ActionSpec action)
        {
            var message = $"{LogPrefix}[{rule.name}] {action.message ?? string.Empty}";
            switch (action.level ?? "info")
            {
                case "warning":
                    Debug.LogWarning(message);
                    break;
                case "error":
                    Debug.LogError(message);
                    break;
                default:
                    Debug.Log(message);
                    break;
            }
            return new ActionResult { type = Log, ok = true };
        }
    }
}
