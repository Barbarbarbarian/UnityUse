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

    [McpServerTool, Description(@"创建新的 GameObject。
参数:
- name: 物体名称，默认 'GameObject'
- posX, posY, posZ: 位置坐标，默认 0
- parentPath: 父物体路径，如 'Directional Light' 或 'Parent/Child'（不带前导斜杠），默认为场景根目录
- components: 组件类型列表，如 ['Rigidbody', 'BoxCollider']

示例: CreateGameObject(name: 'Cube', parentPath: 'Directional Light', components: ['Rigidbody'])")]
    public async Task<string> CreateGameObject(string? name = null, float? posX = null, float? posY = null, float? posZ = null, string? parentPath = null, List<string>? components = null)
    {
        Logger.Debug($"CreateGameObject called, name={name}, parent_path={parentPath}");

        if (!_connection.IsConnected)
        {
            var errorResponse = new CreateGameObjectResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new CreateGameObjectParameters
            {
                Name = name,
                ParentPath = parentPath,
                Components = components
            };

            if (posX.HasValue || posY.HasValue || posZ.HasValue)
            {
                parameters.Position = new Vector3Data
                {
                    X = posX ?? 0f,
                    Y = posY ?? 0f,
                    Z = posZ ?? 0f
                };
            }

            Logger.Debug($"[SceneTools] CreateGameObject parameters: Name={name}, ParentPath={parentPath}");
            var response = await _connection.SendCommandAsync("create_game_object", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new CreateGameObjectResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("CreateGameObject failed", ex);
            var errorResponse = new CreateGameObjectResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("为指定 GameObject 添加组件。参数 path 为物体路径（如 'Cube' 或 'Parent/Child'，不带前导斜杠），component_type 为组件类型名称（如 Rigidbody, BoxCollider, MeshRenderer, 自定义脚本名）。可选 component_namespace 指定命名空间（如 MyGame.Scripts, MyGame.AI），若不指定则自动搜索常用命名空间。")]
    public async Task<string> AddComponent(string path, string componentType, string? componentNamespace = null)
    {
        Logger.Debug($"AddComponent called, path={path}, componentType={componentType}, componentNamespace={componentNamespace}");

        if (string.IsNullOrEmpty(path))
        {
            var errorResponse = new AddComponentResponse { Error = "path is required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (string.IsNullOrEmpty(componentType))
        {
            var errorResponse = new AddComponentResponse { Error = "component_type is required" };
            return JsonSerializer.Serialize(errorResponse);
        }

        if (!_connection.IsConnected)
        {
            var errorResponse = new AddComponentResponse { Error = "Not connected to Unity. Use 'connect' first." };
            return JsonSerializer.Serialize(errorResponse);
        }

        try
        {
            var parameters = new AddComponentParameters
            {
                Path = path,
                ComponentType = componentType,
                ComponentNamespace = componentNamespace
            };

            var response = await _connection.SendCommandAsync("add_component", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new AddComponentResponse { Error = "No response from Unity" });
            }

            return response;
        }
        catch (Exception ex)
        {
            Logger.Error("AddComponent failed", ex);
            var errorResponse = new AddComponentResponse { Error = ex.Message };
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
