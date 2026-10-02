#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.InputScript
{
    /// <summary>
    /// UIS 三命令：run_input_script / get_input_status / abort_input（Editor/Runtime 共用，命令经
    /// RuntimeThreadDispatcher 进主线程——与调度器/宿主同线程，无需锁）。
    /// 提交形态照抄 execute_script（script_path + 自动补 .uis + 失败留档 + delete_on_success）；
    /// 执行异步（status/marker 双通道，UISInputScript.md §7）。
    /// </summary>
    public static class InputScriptCommands
    {
        private const string MarkerPrefix = "input_script finished";
        private const double DefaultTimeoutSec = 60;
        private const int RuntimeMaxDurationSec = 600;
        private const int RuntimeMaxEvents = 10000;

        // ── run_input_script ──

        public static object RunInputScript(string? parametersJson)
        {
            var result = new RunInputScriptResult();

            string? scriptPath = null;
            string? code = null;
            double timeoutSec = DefaultTimeoutSec;
            var deleteOnSuccess = false;
            var pauseOnFinish = true;
            string? backendPref = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var p = JsonConvert.DeserializeObject<RunParams>(parametersJson!);
                    if (p != null)
                    {
                        scriptPath = p.script_path;
                        code = p.code;
                        timeoutSec = p.timeout_sec ?? DefaultTimeoutSec;
                        deleteOnSuccess = p.delete_on_success;
                        pauseOnFinish = p.pause_on_finish ?? true;
                        backendPref = p.backend;
                    }
                }
                catch (Exception ex)
                {
                    return Reject(result, $"Invalid parameters: {ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(scriptPath) && string.IsNullOrEmpty(code))
                return Reject(result, "script_path or code is required");

            if (timeoutSec < 1) timeoutSec = 1;
            if (timeoutSec > 3600) timeoutSec = 3600;

            if (Application.isBatchMode)
                return Reject(result, "input scripts require a player loop; batchmode (-nographics) is not supported");

            // ── 读取脚本内容（路径解析镜像 execute_script：绝对路径 / 项目根 / 自动补 .uis） ──
            var resolvedPath = scriptPath;
            string source;
            if (!string.IsNullOrEmpty(code))
            {
                source = code!;
                result.script_path = scriptPath;   // 仅回显
            }
            else
            {
                resolvedPath = ResolveScriptPath(scriptPath!);
                if (resolvedPath == null || !File.Exists(resolvedPath))
                    return Reject(result, $"script file not found: {scriptPath} (支持绝对路径、项目根相对路径、自动补 .uis 后缀)");
                source = File.ReadAllText(resolvedPath);
                result.script_path = resolvedPath;
            }

            // ── 解析（一次性全报） ──
            var (timeline, errors) = UisDriver.Parse(source);
            if (timeline == null)
            {
                result.status = "parse_error";
                result.parse_errors = ConvertErrors(errors);
                result.error = $"{errors.Count} parse error(s); see parse_errors (all reported at once, script not started, file preserved)";
                return result;
            }

            // ── 后端选择（auto 启发式：键盘动词→injected；否则按场景 UI 模块裁决）+ 能力预检 ──
            var injectedVerbs = CollectVerbs(timeline.Statements, UisDriver.InjectedOnlyVerbs);
            if (string.IsNullOrEmpty(backendPref))
                backendPref = UisEditorHooks.GetDefaultBackend?.Invoke();   // 面板个人默认（null=auto）
            var backend = UisBackendFactory.Create(backendPref, needsKeyboard: injectedVerbs.Count > 0,
                out var backendName, out var backendError);
            if (backend == null)
                return Reject(result, backendError!);

            if (injectedVerbs.Count > 0 && backendName != "injected")
                return Reject(result,
                    $"verb(s) {string.Join(", ", injectedVerbs)} require the injected backend (Input System); " +
                    $"selected backend is '{backendName}' " +
                    (UisBackendFactory.InjectedAvailable()
                        ? "— pass backend: \"injected\""
                        : "and the Input System package is not present in this project") +
                    ". dispatch-reachable alternatives: click / drag / move / fill_inputfield (see uis_ref section \"backends\")");

            // ── 后端 × 场景输入模块兼容守卫 ──
            // StandaloneInputModule（legacy）读 legacy Input，看不见 injected 的合成设备状态——
            // 指针类动词（click/move/drag/scroll）对 uGUI 全部空打且不报错。不硬拒：
            // key/tap/hold（游戏侧 Keyboard.current 轮询）与世界空间消费者不受模块影响
            string? moduleWarning = null;
            if (backendName == "injected" && Application.isPlaying && UsesLegacyUiInputModule())
            {
                moduleWarning = "scene EventSystem uses StandaloneInputModule (legacy) — injected pointer events " +
                                "(click/move/drag/scroll) are invisible to it; switch the module to " +
                                "InputSystemUIInputModule (Input System package) or keep pointer verbs off the injected backend";
                Debug.LogWarning("[UIS] " + moduleWarning);
            }

            // ── 全局限额（Editor 由宿主订阅钩子提供，Runtime 用常量） ──
            var maxDuration = (double)(UisEditorHooks.GetMaxDurationSec?.Invoke() ?? RuntimeMaxDurationSec);
            var maxEvents = UisEditorHooks.GetMaxEvents?.Invoke() ?? RuntimeMaxEvents;
            if (timeoutSec > maxDuration) timeoutSec = maxDuration;

            // Player：失焦停摆防护（§13）
            if (!Application.isEditor)
                Application.runInBackground = true;

            var env = UisRunEnvironment.Create();
            var options = new UisRunOptions { TimeoutSec = timeoutSec, MaxEvents = maxEvents };

            var pathForBookkeeping = resolvedPath ?? scriptPath;
            options.OnFinished = snap =>
            {
                Debug.Log($"{MarkerPrefix} status={snap.status} reason={snap.finished_reason} line={snap.current_line}/{snap.total_lines}");
                // 失败详情进 Console（marker 只有行号）：面板/人工工作流看日志就能拿到原因与补救
                if (snap.status != "completed" && snap.error != null)
                    Debug.LogWarning($"[UIS] failed L{snap.error.line} ({snap.error.verb}): {snap.error.message}" +
                                     (snap.error.remedy != null ? $" — {snap.error.remedy}" : ""));
                UisEditorHooks.ScriptFinished?.Invoke(snap, pauseOnFinish);
                if (snap.status == "completed" && deleteOnSuccess && !string.IsNullOrEmpty(pathForBookkeeping))
                {
                    try { if (File.Exists(pathForBookkeeping)) File.Delete(pathForBookkeeping); }
                    catch (Exception ex) { Debug.LogWarning($"[UIS] delete_on_success failed: {ex.Message}"); }
                }
            };

            // 启动前清障：Editor 播放态的外来/遗留暂停（冻结的 player loop 会饿死调度器）
            UisEditorHooks.ScriptStarting?.Invoke();

            if (!InputScriptScheduler.Instance.TrySubmit(timeline, backend, env, options, pathForBookkeeping, out var rejectReason))
                return Reject(result, rejectReason!);

            UisEditorHooks.ScriptStarted?.Invoke(pathForBookkeeping);
            // 播放态确保 MonoBehaviour 宿主在位（编辑态由 EditorApplication.update 驱动）
            if (Application.isPlaying)
                UisSchedulerHost.Ensure();

            result.success = true;
            result.status = "started";
            result.total_lines = timeline.TotalLines;
            result.backend = backendName;
            result.message = $"Input script started ({timeline.TotalLines} lines, backend: {backendName}). " +
                             $"Poll get_input_status for progress/result, or get_logs --filter \"{MarkerPrefix}\"." +
                             (moduleWarning != null ? $"\n⚠ {moduleWarning}" : "");
            return result;
        }

        /// <summary>场景当前输入模块是否 legacy（编辑态模块不运行，守卫仅播放态有意义）。</summary>
        private static bool UsesLegacyUiInputModule()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var mod = es != null ? es.currentInputModule : null;
            return mod != null && mod.GetType().Name == "StandaloneInputModule";
        }

        /// <summary>
        /// click_ui --real 的糖化入口（P2）：单行 click 时间线经调度器执行。
        /// --real 语义 = 注入后端（真实输入管线）；异步——响应提示轮询 input_status。
        /// </summary>
        public static object SubmitQuickClick(UisTarget target, int button, bool strict)
        {
            var result = new RunInputScriptResult
            {
                script_path = "(click_ui --real)"
            };

            if (Application.isBatchMode)
                return Reject(result, "input scripts require a player loop; batchmode (-nographics) is not supported");

            // UisTarget → AST 参数形态（坐标→CoordArg，路径→PathArg）
            UisArg targetArg = target.HasCoord
                ? new UisCoordArg { Line = 1, X = target.X, Y = target.Y }
                : new UisPathArg { Line = 1, Path = target.Path ?? string.Empty };

            var act = new UisActionStmt
            {
                Line = 1,
                Verb = "click",
                Severity = strict ? UisSeverity.Strict : UisSeverity.None,
                Args = { targetArg }
            };
            if (button != 0)
                act.Args.Insert(0, new UisIdentArg { Line = 1, Name = button == 1 ? "right" : "middle" });

            var timeline = new UisTimeline { TotalLines = 1 };
            timeline.Statements.Add(act);

            var backend = UisBackendFactory.Create("injected", needsKeyboard: false, out var backendName, out var backendError);
            if (backend == null)
                return Reject(result, backendError!);

            var env = UisRunEnvironment.Create();
            var options = new UisRunOptions { TimeoutSec = 30 };
            options.OnFinished = snap =>
            {
                Debug.Log($"{MarkerPrefix} status={snap.status} reason={snap.finished_reason} (click_ui --real)");
                if (snap.status != "completed" && snap.error != null)
                    Debug.LogWarning($"[UIS] failed L{snap.error.line} ({snap.error.verb}): {snap.error.message}" +
                                     (snap.error.remedy != null ? $" — {snap.error.remedy}" : ""));
                UisEditorHooks.ScriptFinished?.Invoke(snap, false);
            };

            UisEditorHooks.ScriptStarting?.Invoke();
            if (!InputScriptScheduler.Instance.TrySubmit(timeline, backend, env, options, null, out var rejectReason))
                return Reject(result,
                    rejectReason!.Contains("single-flight")
                        ? "another input script is running; wait or abort it, then retry --real"
                        : rejectReason!);
            UisEditorHooks.ScriptStarted?.Invoke(null);
            if (Application.isPlaying)
                UisSchedulerHost.Ensure();

            result.success = true;
            result.status = "started";
            result.backend = backendName;
            result.message = "--real click submitted as a one-line input script (async; spans 2 frames). " +
                             "Poll get_input_status / input_script finished marker for the result.";
            return result;
        }

        // ── get_input_status ──

        public static object GetInputStatus(string? parametersJson)
        {
            var snap = InputScriptScheduler.Instance.Snapshot;
            var result = new InputStatusResult
            {
                success = true,
                status = snap.status,
                finished_reason = snap.finished_reason,
                current_line = snap.current_line,
                total_lines = snap.total_lines,
                elapsed_ms = Math.Round(snap.elapsed_ms, 1),
                events_dispatched = snap.events_dispatched,
                input_state_clean = snap.input_state_clean,
                script_path = snap.script_path,
                backend = snap.backend,
                submitted_in_play = snap.submitted_in_play,
                failures = snap.failures,
                error = snap.error,
                note = snap.note,
                input_backends = BackendCapabilities()
            };
            return result;
        }

        // ── abort_input ──

        // ── record_input（录制控制：start/pause/resume/stop/discard/status）──

        public static object RecordInput(string? parametersJson)
        {
            var action = "status";
            string? outputPath = null;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var p = JsonConvert.DeserializeObject<RecordParams>(parametersJson!);
                    if (p != null)
                    {
                        if (!string.IsNullOrEmpty(p.action)) action = p.action!.ToLowerInvariant();
                        outputPath = p.output_path;
                    }
                }
                catch (Exception ex)
                {
                    return new RecordResult { success = false, error = $"Invalid parameters: {ex.Message}" };
                }
            }

            var rec = UisRecorder.Instance;
            var settings = UisEditorHooks.GetRecorderSettings?.Invoke() ?? new UisGeneralizationSettings();

            string? error;
            switch (action)
            {
                case "start":
                    error = rec.Start(settings);
                    if (error != null) return new RecordResult { success = false, error = error };
                    break;
                case "pause":
                    if ((error = rec.Pause()) != null) return new RecordResult { success = false, error = error };
                    break;
                case "resume":
                    if ((error = rec.Resume()) != null) return new RecordResult { success = false, error = error };
                    break;
                case "stop":
                    var dir = outputPath ?? UisEditorHooks.GetRecorderOutputDir?.Invoke() ?? UisRecorder.DefaultOutputDir;
                    var (stopError, script, path) = rec.Stop(dir);
                    if (stopError != null) return new RecordResult { success = false, error = stopError };
                    return new RecordResult
                    {
                        success = true, state = "idle", output_path = path,
                        script = script,
                        message = $"Recording saved ({rec.Context.Frames} frames, ~{rec.Context.NetDurationMs / 1000:F1}s)"
                    };
                case "discard":
                    if ((error = rec.Discard()) != null) return new RecordResult { success = false, error = error };
                    break;
                case "status":
                    break;
                default:
                    return new RecordResult { success = false, error = $"unknown action '{action}' (start|pause|resume|stop|discard|status)" };
            }

            return new RecordResult
            {
                success = true,
                state = rec.State,
                elapsed_ms = Math.Round(rec.NetMs, 0),
                actions = rec.Compiler?.Actions.Count ?? 0,
                frames = rec.IsActive ? rec.Context.Frames : 0,
                output_path = rec.LastOutputPath,
            };
        }

        public static object AbortInput(string? parametersJson)
        {
            if (!InputScriptScheduler.Instance.IsRunning)
            {
                return new AbortResult
                {
                    success = true,
                    status = InputScriptScheduler.Instance.Snapshot.status,
                    message = "no script running (idle/terminal)"
                };
            }

            InputScriptScheduler.Instance.RequestAbort();
            return new AbortResult
            {
                success = true,
                status = "abort_requested",
                message = "abort requested; takes effect at the next frame boundary (held inputs released)"
            };
        }

        // ── 共用 ──

        public static Dictionary<string, object> BackendCapabilities() => new()
        {
            ["dispatch"] = true,
            ["injected"] = UisBackendFactory.InjectedAvailable(),
            ["reason"] = UisBackendFactory.InjectedAvailable()
                ? "injected available (virtual devices via Input System)"
                : "injected unavailable: project does not reference com.unity.inputsystem"
        };

        private static RunInputScriptResult Reject(RunInputScriptResult result, string message)
        {
            result.success = false;
            result.error = message;
            return result;
        }

        private static List<ParseErrorDto> ConvertErrors(List<UisParseError> errors)
        {
            var list = new List<ParseErrorDto>();
            foreach (var e in errors)
                list.Add(new ParseErrorDto { line = e.Line, column = e.Column, message = e.Message, hint = e.Hint });
            return list;
        }

        private static HashSet<string> CollectVerbs(List<UisStmt> stmts, string[] interesting)
        {
            var found = new HashSet<string>();
            void Walk(List<UisStmt> list)
            {
                foreach (var s in list)
                {
                    if (s is UisActionStmt a && Array.IndexOf(interesting, a.Verb) >= 0)
                        found.Add(a.Verb);
                    else if (s is UisRepeatStmt r)
                        Walk(r.Body);
                }
            }
            Walk(stmts);
            return found;
        }

        /// <summary>路径解析（镜像 execute_script 惯例）：绝对 → 项目根 → 项目根+.uis → 绝对+.uis。</summary>
        private static string? ResolveScriptPath(string scriptPath)
        {
            var projectRoot = Application.dataPath.Replace('/', Path.DirectorySeparatorChar);
            projectRoot = Path.GetDirectoryName(projectRoot)!;

            string Abs(string p) => Path.IsPathRooted(p) ? p : Path.Combine(projectRoot, p.Replace('/', Path.DirectorySeparatorChar));

            var abs = Abs(scriptPath);
            if (File.Exists(abs)) return abs;
            if (File.Exists(abs + ".uis")) return abs + ".uis";
            return null;
        }

        // ── DTO ──

        private sealed class RunParams
        {
            public string? script_path;
            public string? code;
            public double? timeout_sec;
            public bool delete_on_success;
            public bool? pause_on_finish;
            public string? backend;
        }

        /// <summary>
        /// 面板/编辑器宿主的回放入口：与 CLI/MCP 的 run_input_script 同一条命令路径
        /// （解析一次性全报、后端选择、模块兼容守卫、marker 日志），返回类型化结果供直接渲染。
        /// </summary>
        public static RunInputScriptResult ReplayScript(string scriptPath, bool pauseOnFinish = false)
        {
            var payload = JsonConvert.SerializeObject(new { script_path = scriptPath, pause_on_finish = pauseOnFinish });
            return (RunInputScriptResult)RunInputScript(payload);
        }

        [Serializable]
        public sealed class ParseErrorDto
        {
            public int line;
            public int column;
            public string message = "";
            public string? hint;
        }

        [Serializable]
        public sealed class RunInputScriptResult
        {
            public bool success;
            public string? error;
            public string status = "rejected";       // started | rejected | parse_error
            public string? script_path;
            public int total_lines;
            public string? backend;
            public string? message;
            public List<ParseErrorDto>? parse_errors;
            public Dictionary<string, object>? input_backends;
        }

        [Serializable]
        public sealed class InputStatusResult
        {
            public bool success;
            public string status = "idle";
            public string? finished_reason;
            public int current_line;
            public int total_lines;
            public double elapsed_ms;
            public int events_dispatched;
            public bool? input_state_clean;
            public string? script_path;
            public string? backend;
            /// <summary>提交时是否在播放态（退出 Play 的终止裁决用；编辑态提交的脚本跨 Play 继续跑）。</summary>
            public bool submitted_in_play;
            public List<string>? failures;
            public UisFailureInfo? error;
            public string? note;
            public Dictionary<string, object>? input_backends;
        }

        private sealed class RecordParams
        {
            public string? action;
            public string? output_path;
        }

        [Serializable]
        public sealed class RecordResult
        {
            public bool success;
            public string? error;
            public string state = "idle";
            public double elapsed_ms;
            public int actions;
            public int frames;
            public string? output_path;
            public string? script;      // stop 时返回全文（agent 直接可读可改）
            public string? message;
        }

        [Serializable]
        public sealed class AbortResult
        {
            public bool success;
            public string status = "";
            public string? message;
        }
    }
}
