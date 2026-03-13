using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using UnityMcp.Server.Models;
using UnityMcp.Server.Services;

namespace UnityMcp.Server.Tools;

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

    [McpServerTool, Description("获取指定场景物体的详细信息。参数 path 为场景物体路径（如 'Main Camera' 或 'Parent/Child'，不带前导斜杠）。")]
    public async Task<string> GetObject(string path)
    {
        Logger.Debug($"GetObject called, path={path}");

        if (string.IsNullOrEmpty(path))
        {
            var errorResponse = new CatResponse { Error = "path is required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new CatResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new CatParameters { Path = path };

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

    [McpServerTool, Description("设置组件的 Asset 引用属性。参数 path 为物体路径，component_type 为组件类型（如 MeshRenderer），property_name 为属性名（如 material），asset_path 为 Asset 路径（如 Assets/Materials/Red.mat），asset_type 为 Asset 类型（可选，如 Material）。")]
    public async Task<string> SetAssetReference(string path, string componentType, string propertyName, string assetPath, string? assetType = null)
    {
        Logger.Debug($"SetAssetReference called, path={path}, componentType={componentType}, propertyName={propertyName}, assetPath={assetPath}, assetType={assetType}");

        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(componentType) || string.IsNullOrEmpty(propertyName) || string.IsNullOrEmpty(assetPath))
        {
            var errorResponse = new SetAssetReferenceResponse { Error = "path, componentType, propertyName, and assetPath are required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new SetAssetReferenceResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new SetAssetReferenceParameters
            {
                Path = path,
                ComponentType = componentType,
                PropertyName = propertyName,
                AssetPath = assetPath,
                AssetType = assetType
            };

            var response = await _connection.SendCommandAsync("set_asset_reference", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new SetAssetReferenceResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("SetAssetReference failed", ex);
            var errorResponse = new SetAssetReferenceResponse { Error = ex.Message };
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
}
