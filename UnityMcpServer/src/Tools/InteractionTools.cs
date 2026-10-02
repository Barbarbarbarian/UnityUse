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
     Description("进入/退出 Play 模式（仅 Editor）。语义为'先响应、后执行'：命令立即返回，实际切换在下一帧执行；进出 Play 都会触发域重载（管道短暂断开后自动恢复）。完成确认：轮询 ping 的 is_playing 字段，或 get_logs 过滤 'play mode changed'。status 为 scheduled（已调度）/ noop（已在目标模式）/ busy（已有切换进行中）。")]
    public async Task<string> PlayMode(
        [Description("目标模式：enter / exit / toggle（默认 toggle）")] PlayModeAction action = PlayModeAction.Toggle,
        [Description("是否等待切换完成（默认 false）")] bool wait = false,
        [Description("等待超时秒数（默认 120）")] int waitTimeoutSec = 120)
    {
        Logger.Debug($"PlayMode called, action={action}, wait={wait}, waitTimeoutSec={waitTimeoutSec}");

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

        while (sw.Elapsed.TotalSeconds < waitTimeoutSec)
        {
            await Task.Delay(1000);

            var config = ConfigManager.LoadConnection();
            if (config == null || string.IsNullOrEmpty(config.Name)) break;

            try
            {
                using var pollConn = new ConnectionManager();
                ConnectResult connectResult;
                if (config.IsTcp)
                    connectResult = await pollConn.ConnectTcpAsync(config.Host!, config.Port!.Value);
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
     Description("填充输入框文本（TMP_InputField / InputField 双类型透明支持）。**arrange 语义**：程序化赋值绕过字符校验器与长度上限——测试需要\"字段已有该值\"的前置状态时用它；要验证游戏对输入的处理（校验、长度限制、逐字符逻辑）不要用它，等输入脚本系统的 type 动词（规划中）。事件语义：赋值触发 onValueChanged；onEndEdit/onSubmit 不随赋值触发，submit=true 时补发（游戏在失焦/回车提交值时必需）。相同值不重复赋值、不触发事件（value_changed=false）。返回 field_type（tmp/legacy）、previous_value、events_fired。编辑模式可用。")]
    public async Task<string> FillInputField(
        [Description("目标输入框物体路径（与 instanceId 二选一）")] string? path = null,
        [Description("目标 InstanceId（与 path 二选一）")] int? instanceId = null,
        [Description("要填入的文本（必需）")] string? value = null,
        [Description("补发 onEndEdit/onSubmit 事件（游戏在失焦/回车提交值时必需；默认 false）")] bool submit = false)
    {
        Logger.Debug($"FillInputField called, path={path}, instanceId={instanceId}, value={value}, submit={submit}");

        if (string.IsNullOrEmpty(path) && !instanceId.HasValue)
        {
            return Error("path or instanceId is required");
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
                InstanceId = instanceId,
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
     Description("执行 UIS 输入脚本（.uis，时间线式输入编排：click/drag/move/wait/wait-until-active/wait-until-log/repeat，后端支持时另有 key/tap/hold/type；动词后缀 ? 容忍失败 / ! 严格要求命中）。**首次使用前调用 uis_ref() 获取语言速览**。脚本在 Unity 侧逐帧执行（行间隔 1 帧、click 跨 2 帧贴近物理真实），提交时同步解析校验（语法错误全量返回、脚本不启动、文件保留）。单飞：同一时刻仅一个脚本。中间步骤默认失败即早停（依赖链断裂处世界冻结，便于定位）；坐标=屏幕像素左下原点，目标优先用路径（click Canvas/Panel/Btn 或 @Canvas/Panel/Btn ±dx,dy，坐标可从 get_object 的 screen_rect 获取）。")]
    public async Task<string> RunInputScript(
        [Description(".uis 脚本路径（支持项目根相对/自动补 .uis 后缀）；与 code 二选一")] string? scriptPath = null,
        [Description("内联 UIS 脚本文本；与 scriptPath 二选一")] string? code = null,
        [Description("脚本执行超时秒（默认 60）")] double? timeoutSec = null,
        [Description("阻塞到终态（短脚本推荐；默认 false 立即返回后轮询 get_input_status 或 get_logs --filter \"input_script finished\"）")] bool wait = false,
        [Description("等待超时秒数（默认 120）")] int waitTimeoutSec = 120,
        [Description("成功后删除脚本文件（默认 false）")] bool deleteOnSuccess = false,
        [Description("Editor 播放态跑完暂停（默认 true——世界只在脚本驱动期间前进，回合制断言）")] bool? pauseOnFinish = null,
        [Description("输入后端：auto（默认，injected 优先——真实输入管线，覆盖轮询 Input 的游戏逻辑）/ dispatch（ExecuteEvents，uGUI 事件监听链）/ injected；key/tap/hold/type 需要 injected（工程含 Input System 包才可用，能力见 get_input_status 的 input_backends 字段）")] InputScriptBackend? backend = null)
    {
        Logger.Debug($"RunInputScript called, scriptPath={scriptPath}, code={(code != null ? code.Length + " chars" : "null")}, wait={wait}, backend={backend}");

        if (string.IsNullOrEmpty(scriptPath) && string.IsNullOrEmpty(code))
        {
            return Error("scriptPath or code is required");
        }

        string response = await ExecuteAsync(async connection =>
        {
            var parameters = new RunInputScriptParameters
            {
                ScriptPath = scriptPath,
                Code = code,
                TimeoutSec = timeoutSec,
                DeleteOnSuccess = deleteOnSuccess,
                PauseOnFinish = pauseOnFinish,
                Backend = backend?.ToString().ToLowerInvariant(),
            };

            var resp = await connection.SendCommandAsync("run_input_script", parameters);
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

        // wait：独立短连接轮询 get_input_status（不走 ExecuteAsync——避免占用全局信号量；
        // 管道服务器单连接串行，持主连接会让轮询连接全部排队超时）
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < waitTimeoutSec)
        {
            await Task.Delay(300);
            var config = ConfigManager.LoadConnection();
            if (config == null || string.IsNullOrEmpty(config.Name)) break;
            try
            {
                using var pollConn = new ConnectionManager();
                ConnectResult connectResult;
                if (config.IsTcp)
                    connectResult = await pollConn.ConnectTcpAsync(config.Host!, config.Port!.Value);
                else
                    connectResult = await pollConn.ConnectAsync(config.Name);
                if (!connectResult.Success) continue;

                var statusResp = await pollConn.SendCommandAsync("get_input_status", null);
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

    [McpServerTool(Title = "Record Input", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false),
     Description("控制 UIS 输入录制（把用户/脚本的实时输入录成 .uis 脚本）。录制中退出 Play 会自动保存。典型工作流：record_input(start) → run_input_script 驱动输入（注入后端扮演用户）→ record_input(stop) → 拿返回的 script 改写成回归脚本。")]
    public async Task<string> RecordInput(
        [Description("start（开始，需 Play 模式 + Input System）/ pause（暂停——间隔不记入，拼接语义）/ resume / stop（结束并保存到 outputDir/recorded_<时间戳>.uis，默认 InputRecordings/；返回 script 全文供直接改写）/ discard（结束不保存）/ status（状态/净捕获时长/动作数；默认）")] RecordInputAction action = RecordInputAction.Status,
        [Description("录制脚本保存路径（可选）")] string? outputPath = null)
    {
        Logger.Debug($"RecordInput called, action={action}, outputPath={outputPath}");
        return await ExecuteAsync(async connection =>
        {
            var resp = await connection.SendCommandAsync("record_input",
                JsonSerializer.Serialize(new { action = action.ToString().ToLowerInvariant(), output_path = outputPath }, JsonOptions));
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });
    }

    [McpServerTool(Title = "Get Input Script Status", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("查询 UIS 输入脚本运行状态（run_input_script 提交后轮询此工具）：status=idle/running/completed/failed/aborted；终态带 finished_reason（end/step_failed/wait_failed/timeout/aborted/domain_reload）、error（四要素：行号/动词/原因/上下文救济——路径失败会列出父节点实际子物体）、failures（? 行的降级警告）、events_dispatched、input_state_clean。")]
    public async Task<string> GetInputStatus()
    {
        Logger.Debug("GetInputStatus called");
        return await ExecuteAsync(async connection =>
        {
            var resp = await connection.SendCommandAsync("get_input_status", null);
            return resp ?? JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
        });
    }

    [McpServerTool(Title = "Abort Input Script", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("中止当前运行中的 UIS 输入脚本：下一帧边界生效，释放所有按住的键/按钮（不留悬空输入）。对 idle 状态是无害 no-op。")]
    public async Task<string> AbortInput()
    {
        Logger.Debug("AbortInput called");
        return await ExecuteAsync(async connection =>
        {
            var resp = await connection.SendCommandAsync("abort_input", null);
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
     Description("点击 uGUI 元素（dispatch 后端：计算屏幕中心 → EventSystem 射线验证遮挡 → ExecuteEvents 分发 PointerEnter/Down/Up/Click）。编辑模式下事件分发可用，射线验证降级跳过（结果 raycast_validation 字段标注），requireHit 在无法验证时失败关闭。典型验证闭环：click_ui 点击后调 get_object 断言目标窗口/面板激活。注意 Destroy 帧末生效，点击与断言请分两次调用。")]
    public async Task<string> ClickUi(
        [Description("目标场景路径（三选一：path / instanceId / x+y）")] string? path = null,
        [Description("目标 InstanceId")] int? instanceId = null,
        [Description("屏幕坐标 x（像素，左下原点；依赖射线，编辑模式不可用）")] float? x = null,
        [Description("屏幕坐标 y")] float? y = null,
        [Description("鼠标按键：left（默认，uGUI Button.onClick 只响应左键）/ right / middle（自定义 IPointerClickHandler 可区分按键）")] MouseButton? button = null,
        [Description("跳过射线验证纯分发（默认 false）")] bool noRaycast = false,
        [Description("射线未命中目标时判定失败（默认告警并继续分发）")] bool requireHit = false,
        [Description("预留注入后端（当前返回未实现错误）")] bool real = false,
        [Description("预留，仅支持 ui")] string? space = null)
    {
        Logger.Debug($"ClickUi called, path={path}, instanceId={instanceId}, x={x}, y={y}, button={button}, noRaycast={noRaycast}, requireHit={requireHit}, real={real}, space={space}");

        if (string.IsNullOrEmpty(path) && !instanceId.HasValue && !(x.HasValue && y.HasValue))
        {
            return Error("path, instanceId, or x+y is required");
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ClickUiParameters
            {
                Path = path,
                InstanceId = instanceId,
                X = x,
                Y = y,
                Button = button?.ToString().ToLowerInvariant(),
                NoRaycast = noRaycast,
                RequireHit = requireHit,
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
