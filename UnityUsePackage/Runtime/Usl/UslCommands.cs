#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace UnityUse.Usl
{
    /// <summary>
    /// UIS 三命令：run_usl / usl_status / usl_abort（Editor/Runtime 共用，命令经
    /// RuntimeThreadDispatcher 进主线程——与调度器/宿主同线程，无需锁）。
    /// 提交形态照抄 execute_script（script_path + 自动补 .usl + 失败留档 + delete_on_success）；
    /// 执行异步（status/marker 双通道，UISUsl.md §7）。
    /// </summary>
    public static class UslCommands
    {
        private const string MarkerPrefix = "usl finished";
        private const double DefaultTimeoutSec = 60;
        private const int RuntimeMaxDurationSec = 600;
        private const int RuntimeMaxEvents = 10000;

        // ── run_usl ──

        public static object RunUsl(string? parametersJson)
        {
            var result = new RunUslResult();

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

            // ── 读取脚本内容（路径解析镜像 execute_script：绝对路径 / 项目根 / 自动补 .usl） ──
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
                    return Reject(result, $"script file not found: {scriptPath} (absolute path, project-root-relative path, and auto .usl extension are supported)");
                source = File.ReadAllText(resolvedPath);
                result.script_path = resolvedPath;
            }

            // ── 解析（一次性全报） ──
            var (timeline, errors) = UslDriver.Parse(source);
            if (timeline == null)
            {
                result.status = "parse_error";
                result.parse_errors = ConvertErrors(errors);
                result.error = $"{errors.Count} parse error(s); see parse_errors (all reported at once, script not started, file preserved)";
                return result;
            }

            // ── 后端选择（auto 启发式：键盘动词→injected；否则按场景 UI 模块裁决）+ 能力预检 ──
            var injectedVerbs = CollectVerbs(timeline.Statements, UslDriver.InjectedOnlyVerbs);
            if (string.IsNullOrEmpty(backendPref))
                backendPref = UslEditorHooks.GetDefaultBackend?.Invoke();   // 面板个人默认（null=auto）
            var backend = UslBackendFactory.Create(backendPref, needsKeyboard: injectedVerbs.Count > 0,
                out var backendName, out var backendError);
            if (backend == null)
                return Reject(result, backendError!);

            if (injectedVerbs.Count > 0 && backendName != "injected")
                return Reject(result,
                    $"verb(s) {string.Join(", ", injectedVerbs)} require the injected backend (Input System); " +
                    $"selected backend is '{backendName}' " +
                    (UslBackendFactory.InjectedAvailable()
                        ? "— pass backend: \"injected\""
                        : "and the Input System package is not present in this project") +
                    ". dispatch-reachable alternatives: click / drag / move / fill_inputfield (see usl_ref section \"backends\")");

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
                Debug.LogWarning("[USL] " + moduleWarning);
            }

            // ── 全局限额（Editor 由宿主订阅钩子提供，Runtime 用常量） ──
            var maxDuration = (double)(UslEditorHooks.GetMaxDurationSec?.Invoke() ?? RuntimeMaxDurationSec);
            var maxEvents = UslEditorHooks.GetMaxEvents?.Invoke() ?? RuntimeMaxEvents;
            if (timeoutSec > maxDuration) timeoutSec = maxDuration;

            // Player：失焦停摆防护（§13）
            if (!Application.isEditor)
                Application.runInBackground = true;

            var env = UslRunEnvironment.Create();
            var options = new UslRunOptions { TimeoutSec = timeoutSec, MaxEvents = maxEvents, TrackTask = true };

            var pathForBookkeeping = resolvedPath ?? scriptPath;
            options.OnFinished = snap =>
            {
                Debug.Log($"{MarkerPrefix} status={snap.status} reason={snap.finished_reason} line={snap.current_line}/{snap.total_lines}"
                    + (snap.task_id.Length > 0 ? $" task_id={snap.task_id}" : "")
                    + (snap.failures.Count > 0 ? $" warnings={snap.failures.Count} (usl_status failures[] for details)" : ""));
                // 失败详情进 Console（marker 只有行号）：面板/人工工作流看日志就能拿到原因与补救
                if (snap.status != "completed" && snap.error != null)
                    Debug.LogWarning($"[USL] failed L{snap.error.line} ({snap.error.verb}): {snap.error.message}" +
                                     (snap.error.remedy != null ? $" — {snap.error.remedy}" : ""));
                UslEditorHooks.ScriptFinished?.Invoke(snap, pauseOnFinish);
                if (snap.status == "completed" && deleteOnSuccess && !string.IsNullOrEmpty(pathForBookkeeping))
                {
                    try { if (File.Exists(pathForBookkeeping)) File.Delete(pathForBookkeeping); }
                    catch (Exception ex) { Debug.LogWarning($"[USL] delete_on_success failed: {ex.Message}"); }
                }
            };

            // 启动前清障：Editor 播放态的外来/遗留暂停（冻结的 player loop 会饿死调度器）
            UslEditorHooks.ScriptStarting?.Invoke();

            if (!UslScheduler.Instance.TrySubmit(timeline, backend, env, options, pathForBookkeeping, out var rejectReason))
                return Reject(result, rejectReason!);

            var taskId = UslScheduler.Instance.Snapshot.task_id;
            UslEditorHooks.ScriptStarted?.Invoke(pathForBookkeeping, taskId);
            // 播放态确保 MonoBehaviour 宿主在位（编辑态由 EditorApplication.update 驱动）
            if (Application.isPlaying)
                UslSchedulerHost.Ensure();

            result.success = true;
            result.status = "started";
            result.task_id = taskId;
            result.completion_marker = $"task completed id={taskId}";
            result.total_lines = timeline.TotalLines;
            result.backend = backendName;
            result.message = $"Input script started ({timeline.TotalLines} lines, backend: {backendName}). " +
                             $"Wait with await_log --filter \"task completed id={taskId}\" or query status --task-id." +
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
        /// --real 语义 = 注入后端（真实输入管线）；异步——响应提示轮询 usl_status。
        /// </summary>
        public static object SubmitQuickClick(UslTarget target, int button, bool strict)
        {
            var result = new RunUslResult
            {
                script_path = "(click_ui --real)"
            };

            if (Application.isBatchMode)
                return Reject(result, "input scripts require a player loop; batchmode (-nographics) is not supported");

            // UslTarget → AST 参数形态（坐标→CoordArg，路径→PathArg）
            UslArg targetArg = target.HasCoord
                ? new UslCoordArg { Line = 1, X = target.X, Y = target.Y }
                : new UslPathArg { Line = 1, Path = target.Path ?? string.Empty };

            var act = new UslActionStmt
            {
                Line = 1,
                Verb = "click",
                Severity = strict ? UslSeverity.Strict : UslSeverity.None,
                Args = { targetArg }
            };
            if (button != 0)
                act.Args.Insert(0, new UslIdentArg { Line = 1, Name = button == 1 ? "right" : "middle" });

            var timeline = new UslTimeline { TotalLines = 1 };
            timeline.Statements.Add(act);

            var backend = UslBackendFactory.Create("injected", needsKeyboard: false, out var backendName, out var backendError);
            if (backend == null)
                return Reject(result, backendError!);

            var env = UslRunEnvironment.Create();
            var options = new UslRunOptions { TimeoutSec = 30, TrackTask = true };
            options.OnFinished = snap =>
            {
                Debug.Log($"{MarkerPrefix} status={snap.status} reason={snap.finished_reason} (click_ui --real)"
                    + (snap.task_id.Length > 0 ? $" task_id={snap.task_id}" : "")
                    + (snap.failures.Count > 0 ? $" warnings={snap.failures.Count}" : ""));
                if (snap.status != "completed" && snap.error != null)
                    Debug.LogWarning($"[USL] failed L{snap.error.line} ({snap.error.verb}): {snap.error.message}" +
                                     (snap.error.remedy != null ? $" — {snap.error.remedy}" : ""));
                UslEditorHooks.ScriptFinished?.Invoke(snap, false);
            };

            UslEditorHooks.ScriptStarting?.Invoke();
            if (!UslScheduler.Instance.TrySubmit(timeline, backend, env, options, null, out var rejectReason))
                return Reject(result,
                    rejectReason!.Contains("single-flight")
                        ? "another input script is running; wait or abort it, then retry --real"
                        : rejectReason!);
            var taskId = UslScheduler.Instance.Snapshot.task_id;
            UslEditorHooks.ScriptStarted?.Invoke(null, taskId);
            if (Application.isPlaying)
                UslSchedulerHost.Ensure();

            result.success = true;
            result.status = "started";
            result.task_id = taskId;
            result.completion_marker = $"task completed id={taskId}";
            result.backend = backendName;
            result.message = "--real click submitted as a one-line input script (async; spans 2 frames). " +
                             $"Wait with await_log --filter \"task completed id={taskId}\" or query status --task-id.";
            return result;
        }

        // ── usl_status ──

        public static object GetUslStatus(string? parametersJson)
        {
            var snap = UslScheduler.Instance.Snapshot;
            var result = new InputStatusResult
            {
                success = true,
                status = snap.status,
                task_id = snap.task_id,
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

        // ── usl_abort ──

        public static object AbortUsl(string? parametersJson)
        {
            var current = UslScheduler.Instance.Snapshot;
            if (!UslScheduler.Instance.IsRunning)
            {
                return new AbortResult
                {
                    success = true,
                    status = current.status,
                    task_id = current.task_id,
                    message = "no script running (idle/terminal)"
                };
            }

            UslScheduler.Instance.RequestAbort();
            return new AbortResult
            {
                success = true,
                status = "abort_requested",
                task_id = current.task_id,
                message = "abort requested; takes effect at the next frame boundary (held inputs released)"
            };
        }

        // ── 共用 ──

        public static Dictionary<string, object> BackendCapabilities() => new()
        {
            ["dispatch"] = true,
            ["injected"] = UslBackendFactory.InjectedAvailable(),
            ["reason"] = UslBackendFactory.InjectedAvailable()
                ? "injected available (virtual devices via Input System)"
                : "injected unavailable: project does not reference com.unity.inputsystem"
        };

        private static RunUslResult Reject(RunUslResult result, string message)
        {
            result.success = false;
            result.error = message;
            return result;
        }

        private static List<ParseErrorDto> ConvertErrors(List<UslParseError> errors)
        {
            var list = new List<ParseErrorDto>();
            foreach (var e in errors)
                list.Add(new ParseErrorDto { line = e.Line, column = e.Column, message = e.Message, hint = e.Hint });
            return list;
        }

        private static HashSet<string> CollectVerbs(List<UslStmt> stmts, string[] interesting)
        {
            var found = new HashSet<string>();
            void Walk(List<UslStmt> list)
            {
                foreach (var s in list)
                {
                    if (s is UslActionStmt a && Array.IndexOf(interesting, a.Verb) >= 0)
                        found.Add(a.Verb);
                    else if (s is UslRepeatStmt r)
                        Walk(r.Body);
                }
            }
            Walk(stmts);
            return found;
        }

        /// <summary>路径解析（镜像 execute_script 惯例）：绝对 → 项目根 → 项目根+.usl → 绝对+.usl。</summary>
        private static string? ResolveScriptPath(string scriptPath)
        {
            var projectRoot = Application.dataPath.Replace('/', Path.DirectorySeparatorChar);
            projectRoot = Path.GetDirectoryName(projectRoot)!;

            string Abs(string p) => Path.IsPathRooted(p) ? p : Path.Combine(projectRoot, p.Replace('/', Path.DirectorySeparatorChar));

            var abs = Abs(scriptPath);
            if (File.Exists(abs)) return abs;
            if (File.Exists(abs + ".usl")) return abs + ".usl";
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
        /// 面板/编辑器宿主的回放入口：与 CLI/MCP 的 run_usl 同一条命令路径
        /// （解析一次性全报、后端选择、模块兼容守卫、marker 日志），返回类型化结果供直接渲染。
        /// </summary>
        public static RunUslResult ReplayScript(string scriptPath, bool pauseOnFinish = false)
        {
            var payload = JsonConvert.SerializeObject(new { script_path = scriptPath, pause_on_finish = pauseOnFinish });
            return (RunUslResult)RunUsl(payload);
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
        public sealed class RunUslResult
        {
            public bool success;
            public string? error;
            public string status = "rejected";       // started | rejected | parse_error
            public string task_id = "";
            public string completion_marker = "";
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
            public string task_id = "";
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
            public UslFailureInfo? error;
            public string? note;
            public Dictionary<string, object>? input_backends;
        }
        public sealed class AbortResult
        {
            public bool success;
            public string status = "";
            public string task_id = "";
            public string? message;
        }
    }
}
