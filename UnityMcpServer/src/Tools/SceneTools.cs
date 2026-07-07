using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class SceneTools : StatelessToolBase
{
    [McpServerTool, Description("列举场景层级。参数 path 为场景路径（默认为根目录），instance_id 为 Unity InstanceId（通过 ID 直接定位物体，优先级高于 path），depth 为递归深度（默认 1），include_inactive 为是否包含非活动物体（默认 true）。asset_path 为 Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'），指定后加载 Prefab 并列举其子物体层级。优先级：asset_path > instance_id > path。scripts_only 为是否只显示含 MonoBehaviour 脚本的物体（默认 false），启用后组件列表只含脚本并附带 enabled 状态。路径格式如 'Parent/Child'，不带前导斜杠。返回结果中每个物体会自带 instance_id，可用于后续 get_object/find_references 精确引用。")]
    public async Task<string> ListHierarchy(string? path = null, int? instanceId = null, int depth = 1, bool includeInactive = true, string? assetPath = null, bool scriptsOnly = false)
    {
        Logger.Debug($"ListHierarchy called, path={path}, instanceId={instanceId}, depth={depth}, includeInactive={includeInactive}, assetPath={assetPath}, scriptsOnly={scriptsOnly}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ListHierarchyParameters
            {
                Path = path,
                InstanceId = instanceId,
                Depth = depth,
                IncludeInactive = includeInactive,
                AssetPath = assetPath,
                ScriptsOnly = scriptsOnly
            };

            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("获取 GameObject 的详细信息。参数 scene_path 为场景物体路径（如 'Main Camera'），instance_id 为 Unity InstanceId，asset_path 为 Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'）。优先级：asset_path > instance_id > scene_path。")]
    public async Task<string> GetObject(string? scenePath = null, int? instanceId = null, string? assetPath = null)
    {
        Logger.Debug($"GetObject called, scenePath={scenePath}, instanceId={instanceId}, assetPath={assetPath}");

        if (string.IsNullOrEmpty(scenePath) && !instanceId.HasValue && string.IsNullOrEmpty(assetPath))
        {
            return JsonSerializer.Serialize(new GetObjectResponse { Error = "scene_path, instance_id, or asset_path is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new GetObjectParameters
            {
                ScenePath = scenePath,
                InstanceId = instanceId,
                AssetPath = assetPath
            };

            var response = await connection.SendCommandAsync("get_object", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new GetObjectResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("搜索场景物体。参数 query 为名称搜索关键词（支持子串匹配或正则），use_regex 为是否使用正则表达式匹配名称（默认 false），type 为组件类型名称过滤（如 'Rigidbody', 'Camera'），include_inactive 为是否包含非活动物体（默认 true），max_results 为最大结果数（默认 100），path 为搜索根节点路径（可选），instance_id 为搜索根节点 InstanceId（可选，优先于 path）。至少需要 query 或 type 其中之一。")]
    public async Task<string> FindObjects(string? query = null, bool useRegex = false, string? type = null, bool includeInactive = true, int maxResults = 100, string? path = null, int? instanceId = null)
    {
        Logger.Debug($"FindObjects called, query={query}, useRegex={useRegex}, type={type}, includeInactive={includeInactive}, maxResults={maxResults}, path={path}, instanceId={instanceId}");

        if (string.IsNullOrEmpty(query) && string.IsNullOrEmpty(type))
        {
            return JsonSerializer.Serialize(new FindResponse { Query = "", Results = new List<GameObjectInfo>(), Count = 0, Error = "query or type is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new FindParameters
            {
                Query = query ?? "",
                UseRegex = useRegex,
                Type = type,
                IncludeInactive = includeInactive,
                MaxResults = maxResults,
                Path = path,
                InstanceId = instanceId
            };

            var response = await connection.SendCommandAsync("find_objects", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new FindResponse { Query = query ?? "", Results = new List<GameObjectInfo>() }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("查找引用了指定 GameObject 的所有场景物体。传入 GameObject 时自动匹配该 GO 及其上所有 Component。参数 target_path 为目标物体路径，target_instance_id 为目标 InstanceId（优先于 target_path），max_results 为最大结果数（默认 50）。")]
    public async Task<string> FindReferences(string? targetPath = null, int? targetInstanceId = null, int maxResults = 50)
    {
        Logger.Debug($"FindReferences called, targetPath={targetPath}, targetInstanceId={targetInstanceId}, maxResults={maxResults}");

        if (string.IsNullOrEmpty(targetPath) && !targetInstanceId.HasValue)
        {
            return JsonSerializer.Serialize(new FindReferencesResponse { Error = "target_path or target_instance_id is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new FindReferencesParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = targetInstanceId,
                MaxResults = maxResults
            };

            var response = await connection.SendCommandAsync("find_references", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new FindReferencesResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("获取 Unity Console 日志。参数 count 为返回的最大日志数量（默认 50），level 为日志级别过滤（all/error/warning/log，默认 all），filter 为正则表达式过滤（匹配消息内容）。")]
    public async Task<string> GetLogs(int count = 50, string level = "all", string? filter = null)
    {
        Logger.Debug($"GetLogs called, count={count}, level={level}, filter={filter}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level,
                Filter = filter
            };

            var response = await connection.SendCommandAsync("get_logs", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new GetLogsResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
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

        return await ExecuteAsync(async connection =>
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

            var response = await connection.SendCommandAsync("capture_screenshot", parameters, ConnectionManager.ScreenshotTimeoutMs);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ScreenshotResponse { Success = false, Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }
}
