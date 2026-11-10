using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

/// <summary>
/// 模式与交互工具：Play 模式切换 + UI 模拟点击。
/// </summary>
[McpServerToolType]
public class InteractionTools : StatelessToolBase
{
    [McpServerTool(Title = "Toggle Play Mode", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = false),
     Description("Enter/exit Play mode (Editor only). Responds first and switches on a later frame; the response carries a task_id that survives the reload the switch triggers. Query status(task_id=...) or wait for the unique 'task completed id=<task_id>' marker. status is working / noop / busy.")]
    public async Task<string> PlayMode(
        [Description("Target mode: enter / exit / toggle (default toggle)")] PlayModeAction action = PlayModeAction.Toggle,
        [Description("Whether to wait for the switch to complete (default false)")] bool wait = false,
        [Description("Wait timeout in seconds (default 120)")] int wait_timeout_sec = 120)
    {
        Logger.Debug($"PlayMode called, action={action}, wait={wait}, wait_timeout_sec={wait_timeout_sec}");

        string? status = null;
        string? taskId = null;

        var response = await ExecuteAsync(async connection =>
        {
            var parameters = new PlayModeParameters { Action = action.ToString().ToLowerInvariant() };
            return await connection.SendCommandAsync("play_mode", parameters)
                   ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });

        // 解析 stub，提取 status/task_id
        try
        {
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var result))
            {
                status = result.TryGetProperty("status", out var s) ? s.GetString() : null;
                taskId = result.TryGetProperty("task_id", out var t) ? t.GetString() : null;
            }
            if (doc.RootElement.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                return response;
            }
        }
        catch
        {
            return response;
        }

        if (!wait || status != "working" || string.IsNullOrEmpty(taskId))
            return response;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < wait_timeout_sec)
        {
            await Task.Delay(1000);
            var taskStatus = await PollTaskStatus(taskId!);
            if (taskStatus == "completed")
                return AppendWaitResult(response, true, sw.Elapsed.TotalSeconds);
            if (taskStatus == "failed" || taskStatus == "cancelled")
                return MergeWaitStatus(response, taskStatus, sw.Elapsed.TotalSeconds);
        }

        return AppendWaitResult(response, false, sw.Elapsed.TotalSeconds);
    }

    /// <summary>独立短连接按 task_id 查询状态；重载/断连返回 null 继续轮询。</summary>
    private static async Task<string?> PollTaskStatus(string taskId)
    {
        var config = ConfigManager.LoadConnection();
        if (config == null || string.IsNullOrEmpty(config.Name)) return null;
        try
        {
            using var pollConn = new ConnectionManager();
            ConnectResult connectResult;
            if (config.IsTcp)
                connectResult = await pollConn.ConnectTcpAsync(config.Host!, config.Port!.Value, token: config.Token);
            else
                connectResult = await pollConn.ConnectAsync(config.Name);
            if (!connectResult.Success) return null;

            var response = await pollConn.SendCommandAsync("status", new { task_id = taskId });
            if (response == null) return null;
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var result) &&
                result.TryGetProperty("task", out var task) &&
                task.TryGetProperty("status", out var statusElem))
            {
                return statusElem.GetString();
            }
            if (result.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.False)
                return "not_found";
            return null;
        }
        catch
        {
            return null;
        }
    }

    [McpServerTool(Title = "Fill Input Field", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Fill an input field's text (transparent support for both TMP_InputField and InputField). **Arrange semantics**: programmatic assignment bypasses character validators and length limits — use it when a test needs the precondition \"field already has this value\"; do NOT use it to verify how the game handles input (validation, length limits, per-character logic) — wait for the type verb of the input script system (planned). Event semantics: assignment fires onValueChanged; onEndEdit/onSubmit do not fire on assignment and are sent additionally when submit=true (required for games that commit the value on focus loss/Enter). Assigning the same value again neither rewrites nor fires events (value_changed=false). Returns field_type (tmp/legacy), previous_value, events_fired. Available in edit mode.")]
    public async Task<string> FillInputField(
        [Description("Scene path of the target input field object (provide this or instance_id)")] string? path = null,
        [Description("Target InstanceId (provide this or path)")] int? instance_id = null,
        [Description("Text to fill in (required)")] string? value = null,
        [Description("Also fire onEndEdit/onSubmit (required for games that commit the value on focus loss/Enter; default false)")] bool submit = false)
    {
        Logger.Debug($"FillInputField called, path={path}, instance_id={instance_id}, value={value}, submit={submit}");

        if (string.IsNullOrEmpty(path) && !instance_id.HasValue)
        {
            return Error("path or instance_id is required");
        }

        if (value == null)
        {
            return Error("value is required");
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new FillInputFieldParameters
            {
                Path = path,
                InstanceId = instance_id,
                Value = value,
                Submit = submit,
            };

            var response = await connection.SendCommandAsync("fill_inputfield", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Run Input Script", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = false),
     Description("Run a USL input script (.usl, timeline-style input orchestration: click/drag/move/wait/wait-until-active/wait-until-log/repeat, plus key/tap/hold/type when the backend supports them; verb suffix ? tolerates failure / ! strictly requires a hit). **Call usl_ref() before first use for the language overview**. The script executes frame-by-frame on the Unity side (1 frame between lines, click spans 2 frames to better approximate physical reality), with parsing and validation performed synchronously at submission (all syntax errors returned, script not started, file kept). Single-flight: only one script runs at a time. Intermediate steps stop early on failure by default (the world freezes at the broken dependency, making the failure easy to localize); coordinates are screen pixels with bottom-left origin; prefer paths for targets (click Canvas/Panel/Btn or @Canvas/Panel/Btn ±dx,dy; coordinates can be read from get_object's screen_rect).")]
    public async Task<string> RunUsl(
        [Description("Path to the .usl script (project-root-relative supported / .usl suffix auto-appended); provide this or code")] string? script_path = null,
        [Description("Inline UIS script text; provide this or script_path")] string? code = null,
        [Description("Script execution timeout in seconds (default 60)")] double? timeout_sec = null,
        [Description("Block until this submission's task_id reaches a terminal state (completed/failed/cancelled; default false returns immediately)")] bool wait = false,
        [Description("Wait timeout in seconds (default 120)")] int wait_timeout_sec = 120,
        [Description("Delete the script file on success (default false)")] bool delete_on_success = false,
        [Description("Pause after the script finishes in Editor Play mode (default true — the world only advances while the script drives it, enabling turn-based assertions)")] bool? pause_on_finish = null,
        [Description("Input backend: auto (default, injected preferred — the real input pipeline, covers game logic that polls Input) / dispatch (ExecuteEvents, the uGUI event listener chain) / injected; key/tap/hold/type require injected (only available when the project contains the Input System package; capabilities listed in status's usl section, input_backends field)")] UslBackend? backend = null)
    {
        Logger.Debug($"RunUsl called, script_path={script_path}, code={(code != null ? code.Length + " chars" : "null")}, wait={wait}, backend={backend}");

        if (string.IsNullOrEmpty(script_path) && string.IsNullOrEmpty(code))
        {
            return Error("script_path or code is required");
        }

        string response = await ExecuteAsync(async connection =>
        {
            var parameters = new RunUslParameters
            {
                ScriptPath = script_path,
                Code = code,
                TimeoutSec = timeout_sec,
                DeleteOnSuccess = delete_on_success,
                PauseOnFinish = pause_on_finish,
                Backend = backend?.ToString().ToLowerInvariant(),
            };

            var resp = await connection.SendCommandAsync("run_usl", parameters);
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });

        // 提交失败（解析错误/拒绝/能力错误）直接透传
        try
        {
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var r) &&
                r.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.False)
                return response;
            if (doc.RootElement.TryGetProperty("success", out var s2) && s2.ValueKind == JsonValueKind.False)
                return response;
        }
        catch { return response; }

        if (!wait) return response;

        string? taskId = null;
        try
        {
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var result) &&
                result.TryGetProperty("task_id", out var idElem))
                taskId = idElem.GetString();
        }
        catch { return response; }
        if (string.IsNullOrEmpty(taskId))
            return MergeWaitStatus(response, "wait_unavailable", 0, "stub carried no task_id");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < wait_timeout_sec)
        {
            await Task.Delay(300);
            var taskStatus = await PollTaskStatus(taskId!);
            if (taskStatus is "completed" or "failed" or "cancelled")
                return MergeWaitStatus(response, taskStatus, sw.Elapsed.TotalSeconds);
            if (taskStatus == "not_found")
                return MergeWaitStatus(response, "not_found", sw.Elapsed.TotalSeconds);
        }
        return MergeWaitStatus(response, "wait_timeout", sw.Elapsed.TotalSeconds);
    }

    [McpServerTool(Title = "Abort Task", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Cancel a task by task_id. Without task_id, aborts the currently running USL input script (next frame boundary, held keys/buttons released). Honest per-kind capability: run_usl really aborts; QUEUED intents are removed before starting (terminal 'cancelled', error.type=aborted_by_user, abort marker); tasks ALREADY running (compile/test/screenshot) cannot be cancelled mid-flight — the call refuses and says so, they finish on their own; terminal tasks are an idempotent no-op. Find ids with status(tasks=true).")]
    public async Task<string> Abort(
        [Description("Task id to cancel (optional; omit = the running USL script)")] string? task_id = null)
    {
        Logger.Debug($"Abort called task_id={task_id}");
        return await ExecuteAsync(async connection =>
        {
            var parameters = task_id != null
                ? JsonSerializer.Serialize(new { task_id }, JsonOptions)
                : null;
            var resp = await connection.SendCommandAsync("abort", parameters);
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });
    }

    /// <summary>把 wait 结果合并进 stub 响应 JSON。</summary>
    private static string MergeWaitStatus(string stubJson, string status, double elapsedSec, string? note = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(stubJson);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var prop in doc.RootElement.EnumerateObject())
                        prop.WriteTo(writer);
                writer.WriteString("wait_final_status", status);
                writer.WriteNumber("wait_elapsed_sec", Math.Round(elapsedSec, 1));
                if (note != null) writer.WriteString("wait_note", note);
                writer.WriteEndObject();
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch
        {
            return stubJson;
        }
    }

    private static string AppendWaitResult(string stubJson, bool reached, double elapsedSec)
    {
        try
        {
            using var doc = JsonDocument.Parse(stubJson);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                        prop.WriteTo(writer);
                }
                writer.WriteBoolean("wait_reached", reached);
                writer.WriteNumber("wait_elapsed_sec", Math.Round(elapsedSec, 1));
                writer.WriteEndObject();
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch
        {
            return stubJson;
        }
    }

    [McpServerTool(Title = "Click UI Element", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = false),
     Description("Click a uGUI element (dispatch backend: compute the screen center → EventSystem raycast to verify occlusion → ExecuteEvents dispatches PointerEnter/Down/Up/Click). In edit mode event dispatch works but raycast verification degrades to a skip (flagged in the result's raycast_validation field); require_hit fails closed when verification is impossible. Typical verification loop: after click_ui, call get_object to assert the target window/panel is active. Note that Destroy takes effect at end of frame — split the click and the assertion into two calls.")]
    public async Task<string> ClickUi(
        [Description("Target scene path (one of three: path / instance_id / x+y)")] string? path = null,
        [Description("Target InstanceId")] int? instance_id = null,
        [Description("Screen x (pixels, bottom-left origin; depends on raycast, unavailable in edit mode)")] float? x = null,
        [Description("Screen y")] float? y = null,
        [Description("Mouse button: left (default; uGUI Button.onClick only responds to the left button) / right / middle (custom IPointerClickHandler implementations can distinguish buttons)")] MouseButton? button = null,
        [Description("Skip raycast verification and dispatch purely (default false)")] bool no_raycast = false,
        [Description("Fail when the raycast misses the target (default: warn and continue dispatching)")] bool require_hit = false,
        [Description("Reserved for the injection backend (currently returns a not-implemented error)")] bool real = false,
        [Description("Reserved; only 'ui' is supported")] string? space = null)
    {
        Logger.Debug($"ClickUi called, path={path}, instance_id={instance_id}, x={x}, y={y}, button={button}, no_raycast={no_raycast}, require_hit={require_hit}, real={real}, space={space}");

        if (string.IsNullOrEmpty(path) && !instance_id.HasValue && !(x.HasValue && y.HasValue))
        {
            return Error("path, instance_id, or x+y is required");
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ClickUiParameters
            {
                Path = path,
                InstanceId = instance_id,
                X = x,
                Y = y,
                Button = button?.ToString().ToLowerInvariant(),
                NoRaycast = no_raycast,
                RequireHit = require_hit,
                Real = real,
                Space = space,
            };

            var response = await connection.SendCommandAsync("click_ui", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }
}
