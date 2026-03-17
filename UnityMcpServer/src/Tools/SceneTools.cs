using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class SceneTools
{
    private readonly IConnectionManager _connection;

    // Snake case JSON 序列化选项（与 Unity 端 JsonUtility 兼容）
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public SceneTools(IConnectionManager connection)
    {
        _connection = connection;
        Logger.Debug("SceneTools constructed");
    }

    [McpServerTool, Description("列举场景层级。参数 path 为场景路径（默认为根目录），depth 为递归深度（默认 1），include_inactive 为是否包含非活动物体（默认 true）。路径格式如 'Parent/Child'，不带前导斜杠。")]
    public async Task<string> ListHierarchy(string? path = null, int depth = 1, bool includeInactive = true)
    {
        Logger.Debug($"ListHierarchy called, path={path}, depth={depth}, includeInactive={includeInactive}");

        if (!_connection.IsConnected)
        {
            var errorResponse = new ErrorResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new LsParameters
            {
                Path = path,
                Depth = depth,
                IncludeInactive = includeInactive
            };

            var response = await _connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("ListHierarchy failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("获取指定场景物体的详细信息。参数 path 为场景物体路径（如 'Main Camera' 或 'Parent/Child'，不带前导斜杠），instance_id 为 Unity InstanceId（优先使用）。")]
    public async Task<string> GetObject(string? path = null, int? instanceId = null)
    {
        Logger.Debug($"GetObject called, path={path}, instanceId={instanceId}");

        if (string.IsNullOrEmpty(path) && !instanceId.HasValue)
        {
            var errorResponse = new CatResponse { Error = "path or instance_id is required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new CatResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new CatParameters
            {
                Path = path,
                InstanceId = instanceId
            };

            var response = await _connection.SendCommandAsync("get_object", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new CatResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("GetObject failed", ex);
            var errorResponse = new CatResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("搜索场景物体。参数 query 为搜索关键词，include_inactive 为是否包含非活动物体（默认 true），max_results 为最大结果数（默认 100）。")]
    public async Task<string> FindObjects(string query, bool includeInactive = true, int maxResults = 100)
    {
        Logger.Debug($"FindObjects called, query={query}, includeInactive={includeInactive}, maxResults={maxResults}");

        if (string.IsNullOrEmpty(query))
        {
            var errorResponse = new FindResponse { Query = query ?? "", Results = new List<GameObjectInfo>() };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new ErrorResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new FindParameters
            {
                Query = query,
                IncludeInactive = includeInactive,
                MaxResults = maxResults
            };

            var response = await _connection.SendCommandAsync("find_objects", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new FindResponse { Query = query, Results = new List<GameObjectInfo>() });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("FindObjects failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("获取 Unity Console 日志。参数 count 为返回的最大日志数量（默认 50），level 为日志级别过滤（all/error/warning/log，默认 all）。")]
    public async Task<string> GetLogs(int count = 50, string level = "all")
    {
        Logger.Debug($"GetLogs called, count={count}, level={level}");

        if (!_connection.IsConnected)
        {
            var errorResponse = new GetLogsResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level
            };

            var response = await _connection.SendCommandAsync("get_logs", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new GetLogsResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("GetLogs failed", ex);
            var errorResponse = new GetLogsResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("捕捉视图截图。参数 view 指定截图视图（scene 或 game，默认 scene）。target_path/target_instance_id 为目标物体（可选，仅 scene 视图有效）。output_path 为保存路径（可选，默认项目 Temp 目录）。width/height 为截图尺寸（默认 1280x720）。")]
    public async Task<string> CaptureScreenshot(
        string? targetPath = null,
        int? targetInstanceId = null,
        string? outputPath = null,
        int width = 1280,
        int height = 720,
        string view = "scene")
    {
        Logger.Debug($"CaptureScreenshot called, targetPath={targetPath}, targetInstanceId={targetInstanceId}, outputPath={outputPath}, width={width}, height={height}, view={view}");

        if (!_connection.IsConnected)
        {
            var errorResponse = new ScreenshotResponse { Success = false, Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = targetInstanceId,
                OutputPath = outputPath,
                Width = width,
                Height = height,
                View = view
            };

            var response = await _connection.SendCommandAsync("capture_screenshot", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ScreenshotResponse { Success = false, Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("CaptureScreenshot failed", ex);
            var errorResponse = new ScreenshotResponse { Success = false, Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }
}
