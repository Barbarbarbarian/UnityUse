using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        // null 字段不序列化（host/port 等可选字段对本地实例恒为 null，输出的 null 键是噪音；
        // 语义等价——缺失即 null）
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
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
            // 已配置 NamedPipe 连接。配置的管道名从枚举里消失时按 project_path 自愈
            // （哈希改名迁移/项目移动）：唯一命中同一工程才改写配置并继续，绝不静默换目标
            bool stillListed;
            using (var probe = new ConnectionManager())
            {
                stillListed = probe.ScanPipes().Any(p => p.Name == config.Name);
            }

            if (stillListed)
            {
                resolvedPipeName = config.Name;
            }
            else
            {
                using var healConn = new ConnectionManager();
                var healed = PairingPolicy.ReresolveConfig(config, await healConn.ScanPipesEnrichedAsync());
                if (healed != null)
                {
                    ConfigManager.SaveConnection(healed);
                    Logger.Info($"[StatelessToolBase] re-paired by project path: '{config.Name}' -> '{healed.Name}'" +
                                (healed.ProjectPath != null ? $" — {healed.ProjectPath}" : ""));
                    resolvedPipeName = healed.Name;
                }
                else
                {
                    // 自愈无解：保持原行为（连不上报错），错误消息由连接层给出
                    resolvedPipeName = config.Name;
                }
            }
        }
        else
        {
            // 自动扫描
            var autoResult = await TryAutoScanAsync();
            if (autoResult.Error != null)
                return Error(autoResult.Error);

            if (autoResult.IsTcp && autoResult.TcpHost != null && autoResult.TcpPort.HasValue)
            {
                tcpConfig = new ConnectionConfig
                {
                    Name = $"{autoResult.TcpHost}:{autoResult.TcpPort}",
                    Host = autoResult.TcpHost,
                    Port = autoResult.TcpPort,
                    ProjectPath = autoResult.Pipe?.ProjectPath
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
        => RewriteJsonObject(json, writer =>
        {
            writer.WriteString("_auto_connected_to", result.ProjectName);
            // 打中的工程路径：多编辑器并开时 agent 第一时间核对目标（2026-10-27 路径寻址）
            if (!string.IsNullOrEmpty(result.ProjectPath))
                writer.WriteString("_auto_connected_path", result.ProjectPath);
            if (!string.IsNullOrEmpty(result.UnityVersion))
                writer.WriteString("_unity_version", result.UnityVersion);
            if (!string.IsNullOrEmpty(result.RenderPipeline))
                writer.WriteString("_render_pipeline", result.RenderPipeline);
            if (!string.IsNullOrEmpty(result.CurrentScene))
                writer.WriteString("_current_scene", result.CurrentScene);
            if (result.IsPlaying)
                writer.WriteBoolean("_is_playing", true);
        }, appendEvenIfNotObject: false);

    private sealed record AutoScanResult(string? PipeName, string? TcpHost, int? TcpPort, bool IsTcp, PipeInfo? Pipe, string? Error);

    /// <summary>
    /// 自动扫描（富化 + PairingPolicy）：单实例直接配；多实例报错列全部实例的
    /// project_path（MCP 进程 cwd 不代表项目，不做 cwd 包含消歧——显式 pair(project_path) 才可靠）。
    /// </summary>
    private static async Task<AutoScanResult> TryAutoScanAsync()
    {
        using var connection = new ConnectionManager();
        var pipes = await connection.ScanPipesEnrichedAsync(); // 默认仅本机管道（includeLan 才发 UDP 探测，2026-10-21）

        if (pipes.Count == 0)
            return new AutoScanResult(null, null, null, false, null, "No Unity instance found. Please ensure Unity is running with the MCP package loaded.");

        if (pipes.Count > 1)
        {
            return new AutoScanResult(null, null, null, false, null,
                $"Multiple Unity instances found ({pipes.Count}) — this server's working directory does not identify a project. Specify one:\n" +
                $"{PairingPolicy.FormatCandidates(pipes)}\nUse pair(project_path: \"<project-path>\") to select.");
        }

        var pipe = pipes[0];
        if (pipe.IsRemote)
        {
            var remoteDirNote = ConfigManager.SaveConnection(new ConnectionConfig
            {
                Name = $"{pipe.Host}:{pipe.Port}", Host = pipe.Host, Port = pipe.Port, ProjectPath = pipe.ProjectPath
            });
            if (remoteDirNote != null) Logger.Info(remoteDirNote);
            Logger.Debug($"[StatelessToolBase] Auto-paired to remote: {pipe.Host}:{pipe.Port}");
            return new AutoScanResult(null, pipe.Host, pipe.Port, true, pipe, null);
        }

        var localDirNote = ConfigManager.SaveConnection(new ConnectionConfig
        {
            Name = pipe.Name, ProjectPath = pipe.ProjectPath
        });
        if (localDirNote != null) Logger.Info(localDirNote);
        Logger.Debug($"[StatelessToolBase] Auto-paired to: {pipe.Name}");
        return new AutoScanResult(pipe.Name, null, null, false, pipe, null);
    }

    protected static string Error(string message)
    {
        return JsonSerializer.Serialize(new ErrorResponse { Error = message }, JsonOptions);
    }

    /// <summary>
    /// "复制 stub JSON 的全部既有字段并追加字段"的共享骨架。InteractionTools 的 wait 系列
    /// （MergeWaitStatus / AppendWaitResult）与本类 AppendConnectInfo 曾各写一份逐行相同的
    /// 实现：Parse → 逐属性写入新对象 → 追加字段 → flush；解析失败返回原文（增强是尽力而为，
    /// 主结果不受影响）。非对象根的语义由 appendAlways 区分：wait 系列追加到空对象（对
    /// 非 JSON stub 也给得出 wait 状态），connect 注入返回原文。
    /// </summary>
    protected static string RewriteJsonObject(string json, Action<Utf8JsonWriter> appendFields, bool appendEvenIfNotObject = true)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                    foreach (var prop in root.EnumerateObject())
                        prop.WriteTo(writer);
                if (root.ValueKind == JsonValueKind.Object || appendEvenIfNotObject)
                    appendFields(writer);
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch
        {
            return json;
        }
    }

    /// <summary>
    /// 判断异常是否属于"管道被域重载断开"的瞬时故障——值得自动重试一次。
    /// 唯一实现在 Core 的 <see cref="TransientPipeError.IsTransient"/>（与 CLI 共用，理由见其注释）。
    /// </summary>
    private static bool IsTransientPipeError(Exception ex) => TransientPipeError.IsTransient(ex);
}
