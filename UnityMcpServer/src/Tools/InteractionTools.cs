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
    [McpServerTool, Description("进入/退出 Play 模式（仅 Editor）。语义为'先响应、后执行'：命令立即返回，实际切换在下一帧执行；进出 Play 都会触发域重载（管道短暂断开后自动恢复）。参数 action 为 enter/exit/toggle（默认 toggle）；wait 为是否等待切换完成（默认 false），waitTimeoutSec 为等待超时秒数（默认 120）。完成确认：轮询 ping 的 is_playing 字段，或 get_logs 过滤 'play mode changed'。status 为 scheduled（已调度）/ noop（已在目标模式）/ busy（已有切换进行中）。")]
    public async Task<string> PlayMode(string action = "toggle", bool wait = false, int waitTimeoutSec = 120)
    {
        Logger.Debug($"PlayMode called, action={action}, wait={wait}, waitTimeoutSec={waitTimeoutSec}");

        string? status = null;
        string? targetMode = null;

        var response = await ExecuteAsync(async connection =>
        {
            var parameters = new PlayModeParameters { Action = action };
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

    /// <summary>把 wait 结果合并进 stub 响应 JSON。</summary>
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

    [McpServerTool, Description("点击 uGUI 元素（dispatch 后端：计算屏幕中心 → EventSystem 射线验证遮挡 → ExecuteEvents 分发 PointerEnter/Down/Up/Click）。目标三选一：path（场景路径）、instanceId（InstanceId）、x+y（屏幕坐标，依赖射线，编辑模式不可用）。button 为 left/right/middle（默认 left，uGUI Button.onClick 只响应左键，自定义 IPointerClickHandler 可区分按键）。noRaycast 为跳过射线验证纯分发。requireHit 为射线未命中目标时判定失败（默认告警并继续分发）。编辑模式下事件分发可用，射线验证降级跳过（结果 raycast_validation 字段标注），requireHit 在无法验证时失败关闭。real 为预留注入后端（当前返回未实现错误）。space 预留，仅支持 ui。典型验证闭环：click_ui 点击后调 get_object 断言目标窗口/面板激活。注意 Destroy 帧末生效，点击与断言请分两次调用。")]
    public async Task<string> ClickUi(string? path = null, int? instanceId = null, float? x = null, float? y = null, string? button = null, bool noRaycast = false, bool requireHit = false, bool real = false, string? space = null)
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
                Button = button,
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
