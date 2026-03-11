using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityMcp.Server.Models;
using UnityMcp.Server.Services;

namespace UnityMcp.Server.Tools;

[McpServerToolType]
public class SceneTools
{
    private readonly IConnectionManager _connection;

    public SceneTools(IConnectionManager connection)
    {
        _connection = connection;
        Logger.Debug("SceneTools constructed");
    }

    [McpServerTool, Description("列举场景层级。参数 path 为场景路径（默认为根目录 /），depth 为递归深度（默认 1），include_inactive 为是否包含非活动物体（默认 true）。")]
    public async Task<string> Ls(string? path = null, int depth = 1, bool includeInactive = true)
    {
        Logger.Debug($"Ls called, path={path}, depth={depth}, includeInactive={includeInactive}");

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

            var response = await _connection.SendCommandAsync("ls", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("Ls failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("获取指定场景物体的详细信息。参数 path 为场景物体路径（如 /Main Camera）。")]
    public async Task<string> Cat(string path)
    {
        Logger.Debug($"Cat called, path={path}");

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

            var response = await _connection.SendCommandAsync("cat", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new CatResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("Cat failed", ex);
            var errorResponse = new CatResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("搜索场景物体。参数 query 为搜索关键词，include_inactive 为是否包含非活动物体（默认 true），max_results 为最大结果数（默认 100）。")]
    public async Task<string> Find(string query, bool includeInactive = true, int maxResults = 100)
    {
        Logger.Debug($"Find called, query={query}, includeInactive={includeInactive}, maxResults={maxResults}");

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

            var response = await _connection.SendCommandAsync("find", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new FindResponse { Query = query, Results = new List<GameObjectInfo>() });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("Find failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }
}
