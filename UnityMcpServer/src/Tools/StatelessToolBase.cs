using System.Text;
using System.Text.Json;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

/// <summary>
/// 无状态工具基类 - 每次工具调用自动建立连接、执行完毕后断开。
/// 支持 NamedPipe（本地）和 TCP（远程）两种连接方式。
/// </summary>
public abstract class StatelessToolBase
{
    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private static readonly SemaphoreSlim _pipeSemaphore = new(1, 1);

    protected static async Task<string> ExecuteAsync(
        Func<ConnectionManager, Task<string>> action,
        string? pipeName = null)
    {
        var config = ConfigManager.LoadConnection();
        var isAutoConnect = false;

        // 获取连接目标
        string? resolvedPipeName = null;
        ConnectionConfig? tcpConfig = null;

        if (config != null && config.IsTcp)
        {
            // 已配置 TCP 连接
            tcpConfig = config;
        }
        else if (!string.IsNullOrEmpty(pipeName))
        {
            // 参数指定的管道名
            resolvedPipeName = pipeName;
        }
        else if (config != null && !string.IsNullOrEmpty(config.Name))
        {
            // 已配置 NamedPipe 连接
            resolvedPipeName = config.Name;
        }
        else
        {
            // 自动扫描
            var autoResult = TryAutoScan();
            if (autoResult.Error != null)
                return Error(autoResult.Error);

            if (autoResult.IsTcp && autoResult.TcpHost != null && autoResult.TcpPort.HasValue)
            {
                tcpConfig = new ConnectionConfig
                {
                    Name = $"{autoResult.TcpHost}:{autoResult.TcpPort}",
                    Host = autoResult.TcpHost,
                    Port = autoResult.TcpPort
                };
                isAutoConnect = true;
            }
            else if (!string.IsNullOrEmpty(autoResult.PipeName))
            {
                resolvedPipeName = autoResult.PipeName;
                isAutoConnect = true;
            }
        }

        await _pipeSemaphore.WaitAsync();
        try
        {
            // 域重载（编译/进出 Play）会让管道短暂断开，紧接其后的首次调用常以
            // OperationCanceledException/IOException 失败——自动重试一次。
            for (var attempt = 0; ; attempt++)
            {
                using var connection = new ConnectionManager();
                ConnectResult result;

                if (tcpConfig != null)
                {
                    result = await connection.ConnectTcpAsync(tcpConfig.Host!, tcpConfig.Port!.Value, token: tcpConfig.Token);
                }
                else
                {
                    result = await connection.ConnectAsync(resolvedPipeName!);
                }

                if (!result.Success)
                {
                    // 连接失败也走瞬时故障判定：域重载黑障期 ConnectAsync 会超时失败
                    if (attempt < 1)
                    {
                        await Task.Delay(3000);
                        continue;
                    }
                    return Error($"Connection failed: {result.Error}");
                }

                try
                {
                    var actionResult = await action(connection);
                    if (isAutoConnect)
                        return AppendConnectInfo(actionResult, result);
                    return actionResult;
                }
                catch (Exception ex) when (attempt < 1 && IsTransientPipeError(ex))
                {
                    // 仅连接/通信阶段瞬时故障重试一次；命令已发到 Unity 但响应丢失时不重试
                    Logger.Debug($"Transient pipe error on attempt {attempt + 1}: {ex.GetType().Name}; retrying once after 3s");
                    await Task.Delay(3000);
                    continue;
                }
                catch (Exception ex)
                {
                    Logger.Error("ExecuteAsync failed", ex);
                    return Error(ex.Message);
                }
            }
        }
        finally
        {
            _pipeSemaphore.Release();
        }
    }

    private static string AppendConnectInfo(string json, ConnectResult result)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                using var stream = new MemoryStream();
                using var writer = new Utf8JsonWriter(stream);
                writer.WriteStartObject();
                foreach (var prop in root.EnumerateObject())
                    prop.WriteTo(writer);
                writer.WriteString("_auto_connected_to", result.ProjectName);
                if (!string.IsNullOrEmpty(result.UnityVersion))
                    writer.WriteString("_unity_version", result.UnityVersion);
                if (!string.IsNullOrEmpty(result.RenderPipeline))
                    writer.WriteString("_render_pipeline", result.RenderPipeline);
                if (!string.IsNullOrEmpty(result.CurrentScene))
                    writer.WriteString("_current_scene", result.CurrentScene);
                if (result.IsPlaying)
                    writer.WriteBoolean("_is_playing", true);
                writer.WriteEndObject();
                writer.Flush();
                return Encoding.UTF8.GetString(stream.ToArray());
            }
            return json;
        }
        catch { return json; }
    }

    private static (string? PipeName, string? TcpHost, int? TcpPort, bool IsTcp, string? Error) TryAutoScan()
    {
        using var connection = new ConnectionManager();
        var pipes = connection.ScanPipes(); // 默认仅本机管道（includeLan 才发 UDP 探测，2026-10-21）

        if (pipes.Count == 0)
            return (null, null, null, false, "No Unity instance found. Please ensure Unity is running with the MCP package loaded.");

        if (pipes.Count > 1)
        {
            var projectNames = pipes.Select(p => p.ProjectName).ToList();
            return (null, null, null, false, $"Multiple Unity instances found ({pipes.Count}): {string.Join(", ", projectNames)}. Please run 'pair()' to select one.");
        }

        var pipe = pipes[0];
        if (pipe.IsRemote)
        {
            var remoteDirNote = ConfigManager.SaveConnection($"{pipe.Host}:{pipe.Port}");
            if (remoteDirNote != null) Logger.Info(remoteDirNote);
            Logger.Debug($"[StatelessToolBase] Auto-paired to remote: {pipe.Host}:{pipe.Port}");
            return (null, pipe.Host, pipe.Port, true, null);
        }

        var localDirNote = ConfigManager.SaveConnection(pipe.Name);
        if (localDirNote != null) Logger.Info(localDirNote);
        Logger.Debug($"[StatelessToolBase] Auto-paired to: {pipe.Name}");
        return (pipe.Name, null, null, false, null);
    }

    protected static string Error(string message)
    {
        return JsonSerializer.Serialize(new ErrorResponse { Error = message }, JsonOptions);
    }

    /// <summary>
    /// 判断异常是否属于"管道被域重载断开"的瞬时故障——值得自动重试一次。
    /// 不含 OperationCanceledException/ResponseTimeoutException:命令发出后的等待超时
    /// 意味着命令可能已在 Unity 执行,重试会重复副作用(它们落入下方 generic catch 直接返回)。
    /// </summary>
    private static bool IsTransientPipeError(Exception ex)
    {
        return ex is System.IO.IOException
            || ex is TimeoutException
            || (ex is InvalidOperationException ioe && ioe.Message.Contains("Connection to Unity was lost"));
    }
}
