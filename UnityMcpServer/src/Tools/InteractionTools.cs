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
     Description("Enter/exit Play mode (Editor only). Semantics are 'respond first, execute later': the command returns immediately and the actual switch happens on the next frame; entering or exiting Play mode both trigger a domain reload (the pipe drops briefly and recovers automatically). Completion check: poll the is_playing field of ping, or get_logs filtered by 'play mode changed'. status is scheduled (queued) / noop (already in target mode) / busy (a switch is already in progress).")]
    public async Task<string> PlayMode(
        [Description("Target mode: enter / exit / toggle (default toggle)")] PlayModeAction action = PlayModeAction.Toggle,
        [Description("Whether to wait for the switch to complete (default false)")] bool wait = false,
        [Description("Wait timeout in seconds (default 120)")] int wait_timeout_sec = 120)
    {
        Logger.Debug($"PlayMode called, action={action}, wait={wait}, wait_timeout_sec={wait_timeout_sec}");

        string? status = null;
        string? targetMode = null;

        var response = await ExecuteAsync(async connection =>
        {
            var parameters = new PlayModeParameters { Action = action.ToString().ToLowerInvariant() };
            return await connection.SendCommandAsync("play_mode", parameters)
                   ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });

        // 解析 stub，提取 status/mode
        try
        {
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var result))
            {
                status = result.TryGetProperty("status", out var s) ? s.GetString() : null;
                targetMode = result.TryGetProperty("mode", out var m) ? m.GetString() : null;
            }
            // 外层失败（如连接错误）直接透传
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

        if (!wait || status != "scheduled" || targetMode == null)
            return response;

        // wait：用独立短连接轮询 ping（不走 ExecuteAsync——避免占用全局信号量/长占主连接，
        // 管道服务器是单连接串行的，持有主连接会让轮询连接全部排队超时）
        var expectPlaying = targetMode == "play";
        var sw = System.Diagnostics.Stopwatch.StartNew();

        while (sw.Elapsed.TotalSeconds < wait_timeout_sec)
        {
            await Task.Delay(1000);

            var config = ConfigManager.LoadConnection();
            if (config == null || string.IsNullOrEmpty(config.Name)) break;

            try
            {
                using var pollConn = new ConnectionManager();
                ConnectResult connectResult;
                if (config.IsTcp)
                    connectResult = await pollConn.ConnectTcpAsync(config.Host!, config.Port!.Value, token: config.Token);
                else
                    connectResult = await pollConn.ConnectAsync(config.Name);

                if (!connectResult.Success) continue; // 域重载中

                var pingResponse = await pollConn.SendCommandAsync("ping", null);
                if (pingResponse == null) continue;

                using var pingDoc = JsonDocument.Parse(pingResponse);
                if (pingDoc.RootElement.TryGetProperty("result", out var pingResult) &&
                    pingResult.TryGetProperty("is_playing", out var playingElem))
                {
                    var isPlaying = playingElem.ValueKind == JsonValueKind.True;
                    if (isPlaying == expectPlaying)
                    {
                        return AppendWaitResult(response, true, sw.Elapsed.TotalSeconds);
                    }
                }
            }
            catch
            {
                // 重载期间连接异常属正常，继续轮询
            }
        }

        return AppendWaitResult(response, false, sw.Elapsed.TotalSeconds);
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
        [Description("Block until a terminal state (recommended for short scripts; default false returns immediately, then poll usl_status or get_logs --filter \"usl finished\")")] bool wait = false,
        [Description("Wait timeout in seconds (default 120)")] int wait_timeout_sec = 120,
        [Description("Delete the script file on success (default false)")] bool delete_on_success = false,
        [Description("Pause after the script finishes in Editor Play mode (default true — the world only advances while the script drives it, enabling turn-based assertions)")] bool? pause_on_finish = null,
        [Description("Input backend: auto (default, injected preferred — the real input pipeline, covers game logic that polls Input) / dispatch (ExecuteEvents, the uGUI event listener chain) / injected; key/tap/hold/type require injected (only available when the project contains the Input System package; capabilities listed in usl_status's input_backends field)")] UslBackend? backend = null)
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

        // wait：独立短连接轮询 usl_status（不走 ExecuteAsync——避免占用全局信号量；
        // 管道服务器单连接串行，持主连接会让轮询连接全部排队超时）
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < wait_timeout_sec)
        {
            await Task.Delay(300);
            var config = ConfigManager.LoadConnection();
            if (config == null || string.IsNullOrEmpty(config.Name)) break;
            try
            {
                using var pollConn = new ConnectionManager();
                ConnectResult connectResult;
                if (config.IsTcp)
                    connectResult = await pollConn.ConnectTcpAsync(config.Host!, config.Port!.Value, token: config.Token);
                else
                    connectResult = await pollConn.ConnectAsync(config.Name);
                if (!connectResult.Success) continue;

                var statusResp = await pollConn.SendCommandAsync("usl_status", null);
                if (statusResp == null) continue;
                using var statusDoc = JsonDocument.Parse(statusResp);
                if (statusDoc.RootElement.TryGetProperty("result", out var st) &&
                    st.TryGetProperty("status", out var statusElem))
                {
                    var status = statusElem.GetString();
                    if (status is "completed" or "failed" or "aborted" or "idle")
                        return MergeWaitStatus(response, status, sw.Elapsed.TotalSeconds);
                }
            }
            catch { /* 重载/断连期间继续轮询 */ }
        }
        return MergeWaitStatus(response, "wait_timeout", sw.Elapsed.TotalSeconds);
    }

    [McpServerTool(Title = "Get Input Script Status", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Query the status of a USL input script (poll this tool after submitting run_usl): status=idle/running/completed/failed/aborted; terminal states carry finished_reason (end/step_failed/wait_failed/timeout/aborted/domain_reload), error (four elements: line number/verb/cause/contextual remedy — for path failures the parent node's actual children are listed), failures (degradation warnings for ? lines), events_dispatched, input_state_clean.")]
    public async Task<string> GetUslStatus()
    {
        Logger.Debug("GetUslStatus called");
        return await ExecuteAsync(async connection =>
        {
            var resp = await connection.SendCommandAsync("usl_status", null);
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });
    }

    [McpServerTool(Title = "Abort Input Script", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Abort the currently running USL input script: takes effect at the next frame boundary and releases all held keys/buttons (no dangling input left behind). A harmless no-op when idle.")]
    public async Task<string> AbortUsl()
    {
        Logger.Debug("AbortUsl called");
        return await ExecuteAsync(async connection =>
        {
            var resp = await connection.SendCommandAsync("usl_abort", null);
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });
    }

    /// <summary>把 wait 结果合并进 stub 响应 JSON。</summary>
    private static string MergeWaitStatus(string stubJson, string status, double elapsedSec)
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
