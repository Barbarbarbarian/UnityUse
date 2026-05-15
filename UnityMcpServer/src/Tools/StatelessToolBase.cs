using System.Text;
using System.Text.Json;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

/// <summary>
/// 无状态工具基类 - 每次工具调用自动建立连接、执行完毕后断开
/// </summary>
public abstract class StatelessToolBase
{
    // Snake case JSON 序列化选项（与 Unity 端 JsonUtility 兼容）
    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    /// <summary>
    /// 全局信号量，确保同一时间只有一个工具调用使用管道，防止并发连接导致 "管道已结束"
    /// </summary>
    private static readonly SemaphoreSlim _pipeSemaphore = new(1, 1);

    /// <summary>
    /// 在临时连接中执行操作
    /// </summary>
    /// <param name="action">要执行的操作</param>
    /// <param name="pipeName">管道名称（可选，优先级：参数 > 配置文件 > 自动扫描）</param>
    /// <returns>操作结果 JSON</returns>
    protected static async Task<string> ExecuteAsync(
        Func<ConnectionManager, Task<string>> action,
        string? pipeName = null)
    {
        // 1. 获取管道名（参数 > 配置文件）
        var savedPipeName = ConfigManager.LoadConnection();
        pipeName ??= savedPipeName;
        var isAutoConnect = false;

        // 2. 如果没有保存的配置，尝试自动扫描
        if (string.IsNullOrEmpty(pipeName))
        {
            var autoResult = TryAutoScan();
            if (autoResult.Error != null)
            {
                return Error(autoResult.Error);
            }
            pipeName = autoResult.PipeName;
            isAutoConnect = true;
        }

        // 3. 验证保存的管道是否仍然存在
        if (!string.IsNullOrEmpty(savedPipeName) && pipeName == savedPipeName)
        {
            using var scanConnection = new ConnectionManager();
            var pipes = scanConnection.ScanPipes(null).ToList();
            var savedPipeExists = pipes.Any(p => p.Name == savedPipeName);

            if (!savedPipeExists)
            {
                // 保存的管道不存在，检查是否有新的管道
                if (pipes.Count == 1)
                {
                    var newPipeName = pipes[0].Name;
                    var oldProject = ExtractProjectName(savedPipeName);
                    var newProject = ExtractProjectName(newPipeName);
                    return Error($"Project name changed from '{oldProject}' to '{newProject}'. Please run 'pair(pipe_name: \"{newPipeName}\")' to connect to the new project.");
                }
                else if (pipes.Count > 1)
                {
                    return Error($"Previously paired project '{ExtractProjectName(savedPipeName)}' is no longer available. Multiple Unity instances found. Please run 'pair()' to select one.");
                }
                else
                {
                    return Error($"Previously paired project '{ExtractProjectName(savedPipeName)}' is no longer available. No Unity instances found.");
                }
            }
        }

        // 4. 创建临时连接（全局信号量确保同一时间只有一个连接）
        await _pipeSemaphore.WaitAsync();
        try
        {
            using var connection = new ConnectionManager();
            var result = await connection.ConnectAsync(pipeName!);
            if (!result.Success)
            {
                return Error($"Connection failed: {result.Error}");
            }

            // 5. 执行操作并断开
            try
            {
                var actionResult = await action(connection);

                // 如果是自动配对，附加连接信息到响应中
                if (isAutoConnect)
                {
                    return AppendConnectInfo(actionResult, result);
                }

                return actionResult;
            }
            catch (Exception ex)
            {
                Logger.Error("ExecuteAsync failed", ex);
                return Error(ex.Message);
            }
        }
        finally
        {
            _pipeSemaphore.Release();
        }
    }

    /// <summary>
    /// 将连接信息附加到响应 JSON 中
    /// </summary>
    private static string AppendConnectInfo(string json, ConnectResult result)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // 如果响应是对象，添加连接信息
            if (root.ValueKind == JsonValueKind.Object)
            {
                using var stream = new MemoryStream();
                using var writer = new Utf8JsonWriter(stream);

                writer.WriteStartObject();

                // 复制原有属性
                foreach (var prop in root.EnumerateObject())
                {
                    prop.WriteTo(writer);
                }

                // 添加连接信息
                writer.WriteString("_auto_connected_to", result.ProjectName);
                if (!string.IsNullOrEmpty(result.UnityVersion))
                {
                    writer.WriteString("_unity_version", result.UnityVersion);
                }
                if (!string.IsNullOrEmpty(result.RenderPipeline))
                {
                    writer.WriteString("_render_pipeline", result.RenderPipeline);
                }
                if (!string.IsNullOrEmpty(result.CurrentScene))
                {
                    writer.WriteString("_current_scene", result.CurrentScene);
                }
                if (result.IsPlaying)
                {
                    writer.WriteBoolean("_is_playing", true);
                }

                writer.WriteEndObject();
                writer.Flush();

                return Encoding.UTF8.GetString(stream.ToArray());
            }

            return json;
        }
        catch
        {
            // 如果解析失败，返回原始 JSON
            return json;
        }
    }

    /// <summary>
    /// 尝试自动扫描（仅当只有一个实例时自动配对）
    /// </summary>
    private static (string? PipeName, string? Error) TryAutoScan()
    {
        using var connection = new ConnectionManager();
        var pipes = connection.ScanPipes(null).ToList();

        if (pipes.Count == 0)
        {
            return (null, "No Unity instance found. Please ensure Unity is running with the MCP package loaded.");
        }

        if (pipes.Count > 1)
        {
            var projectNames = pipes.Select(p => p.ProjectName).ToList();
            return (null, $"Multiple Unity instances found ({pipes.Count}): {string.Join(", ", projectNames)}. Please run 'pair()' to select one.");
        }

        // 只有一个实例，自动配对
        var pipeName = pipes[0].Name;
        ConfigManager.SaveConnection(pipeName);
        Logger.Debug($"[StatelessToolBase] Auto-paired to single instance: {pipeName}");
        return (pipeName, null);
    }

    /// <summary>
    /// 从管道名称提取项目名
    /// </summary>
    private static string ExtractProjectName(string pipeName)
    {
        const string Prefix = "unity_use_";
        if (pipeName.StartsWith(Prefix))
        {
            return pipeName.Substring(Prefix.Length);
        }
        return pipeName;
    }

    /// <summary>
    /// 创建错误响应 JSON
    /// </summary>
    protected static string Error(string message)
    {
        return JsonSerializer.Serialize(new ErrorResponse { Error = message }, JsonOptions);
    }
}
