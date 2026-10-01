using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class SceneTools : StatelessToolBase
{
    [McpServerTool, Description("列举场景层级。参数 path 为场景路径（默认为根目录），instance_id 为 Unity InstanceId（通过 ID 直接定位物体，优先级高于 path），depth 为递归深度（默认 1），include_inactive 为是否包含非活动物体（默认 true）。asset_path 为 Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'），指定后加载 Prefab 并列举其子物体层级。优先级：asset_path > instance_id > path。scripts_only 为是否只显示含 MonoBehaviour 脚本的物体（默认 false），启用后组件列表只含脚本并附带 enabled 状态。include_prefab_info 为是否为每个节点填充 prefab 实例信息（is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root，仅 Editor 含 Play Mode 支持，Runtime Player 忽略，默认 false）。路径格式如 'Parent/Child'，不带前导斜杠；支持 scene: 限定地址（'scene:<场景名>/<路径>' 限定单场景解析，保留名 'scene:DontDestroyOnLoad' 不带子路径时列出该场景根——播放态常驻对象如 Enviro 等管理器都在其中）。返回结果中每个物体会自带 instance_id 与 scene 字段，可用于后续 get_object/find_references 精确引用。")]
    public async Task<string> ListHierarchy(string? path = null, int? instanceId = null, int depth = 1, bool includeInactive = true, string? assetPath = null, bool scriptsOnly = false, bool includePrefabInfo = false)
    {
        Logger.Debug($"ListHierarchy called, path={path}, instanceId={instanceId}, depth={depth}, includeInactive={includeInactive}, assetPath={assetPath}, scriptsOnly={scriptsOnly}, includePrefabInfo={includePrefabInfo}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ListHierarchyParameters
            {
                Path = path,
                InstanceId = instanceId,
                Depth = depth,
                IncludeInactive = includeInactive,
                AssetPath = assetPath,
                ScriptsOnly = scriptsOnly,
                IncludePrefabInfo = includePrefabInfo
            };

            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("获取 GameObject 的详细信息。参数 scene_path 为场景物体路径（如 'Main Camera'；支持 scene: 限定地址，如 'scene:DontDestroyOnLoad/Enviro 3' 寻址播放态常驻对象），instance_id 为 Unity InstanceId，asset_path 为 Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'）。优先级：asset_path > instance_id > scene_path。include_prefab_info 为是否填充 prefab 实例信息（is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root，仅 Editor 含 Play Mode 支持，默认 false）。include_prefab_overrides 为是否展开 prefab override 详情与摘要计数（added/removed components、added gameobjects、object overrides 列表，依赖 include_prefab_info=true，仅 Editor，默认 false）。children 为是否附带子物体导航摘要 children_summary（total/truncated/items：一页子物体 stub，含 id/name/active/childCount/components，items 上限 100，超限 truncated=true 且回传真实 total；默认 false，此时仅 childCount + children_truncated）。")]
    public async Task<string> GetObject(string? scenePath = null, int? instanceId = null, string? assetPath = null, bool includePrefabInfo = false, bool includePrefabOverrides = false, bool children = false)
    {
        Logger.Debug($"GetObject called, scenePath={scenePath}, instanceId={instanceId}, assetPath={assetPath}, includePrefabInfo={includePrefabInfo}, includePrefabOverrides={includePrefabOverrides}, children={children}");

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
                AssetPath = assetPath,
                IncludePrefabInfo = includePrefabInfo,
                IncludePrefabOverrides = includePrefabOverrides,
                Children = children
            };

            var response = await connection.SendCommandAsync("get_object", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new GetObjectResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("搜索场景物体（范围含所有已加载场景与 DontDestroyOnLoad 场景，播放态常驻对象如各类管理器可直接搜到；结果的 path 字段对 DDOL 对象为 'scene:DontDestroyOnLoad/...' 限定形式，可直接回查）。参数 query 为名称搜索关键词（支持子串匹配或正则），use_regex 为是否使用正则表达式匹配名称（默认 false），type 为组件类型名称过滤（如 'Rigidbody', 'Camera'），include_inactive 为是否包含非活动物体（默认 true），max_results 为最大结果数（默认 100），path 为搜索根节点路径（可选，支持 scene: 限定地址），instance_id 为搜索根节点 InstanceId（可选，优先于 path）。至少需要 query 或 type 其中之一。")]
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
                // 无响应 ≠ 空结果:静默返回空列表会让 agent 误信"场景里没有该物体"(假阴性)
                return JsonSerializer.Serialize(new FindResponse { Query = query ?? "", Results = new List<GameObjectInfo>(), Count = 0, Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("查找引用了指定 GameObject 的所有场景物体（搜索范围含所有已加载场景与 DontDestroyOnLoad 场景）。传入 GameObject 时自动匹配该 GO 及其上所有 Component。参数 target_path 为目标物体路径，target_instance_id 为目标 InstanceId（优先于 target_path），max_results 为最大结果数（默认 50）。")]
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

    [McpServerTool, Description("获取 Unity Console 日志。参数 count 为返回的最大日志数量（默认 50），level 为日志级别过滤（all/error/warning/log，默认 all），filter 为正则表达式过滤（匹配消息内容，包含），exclude 为正则表达式排除（匹配则不返回，用于消除 'There are 2 audio listeners' 这类每帧重复的噪声日志，避免真错误被挤出环形缓冲区），since 为 ISO 8601 时间戳（如 2026-01-01T12:00:00.1234567+08:00），只返回该时刻之后的日志——refresh_assets/run_tests/scan_test 等异步命令响应里的 timestamp 可直接用作 since，精确切分本次操作之后的日志；时间戳格式非法会返回错误而不是静默忽略。")]
    public async Task<string> GetLogs(int count = 50, string level = "all", string? filter = null, string? exclude = null, string? since = null)
    {
        Logger.Debug($"GetLogs called, count={count}, level={level}, filter={filter}, exclude={exclude}, since={since}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level,
                Filter = filter,
                Exclude = exclude,
                Since = since
            };

            var response = await connection.SendCommandAsync("get_logs", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new GetLogsResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("捕捉视图截图。参数 view 指定截图视图（scene 或 game，默认 scene）。target_path/target_instance_id 为目标物体（可选，仅 scene 视图有效）。output_path 为保存路径（可选，默认项目 Temp 目录）。分辨率为视图当前大小。game 视图截图包含 UI，但在帧末异步写盘：命令返回后文件可能尚未生成，需稍候再读取。**grounding 标注**（仅 game 视图）：grid=间距像素（如 100）绘制带坐标标签的网格 + 左下角 (0,0) 原点标记——图像自身携带坐标系（底部左下原点），据此可直接读出屏幕坐标；atX+atY 在指定坐标画十字线（校验环：预测坐标→目视确认）。响应含 screen_size（截图时分辨率上下文）。坐标约定与 click_ui/输入脚本一致：屏幕像素，左下原点。")]
    public async Task<string> CaptureScreenshot(
        string? targetPath = null,
        int? targetInstanceId = null,
        string? outputPath = null,
        string view = "scene",
        int? grid = null,
        float? atX = null,
        float? atY = null)
    {
        Logger.Debug($"CaptureScreenshot called, targetPath={targetPath}, targetInstanceId={targetInstanceId}, outputPath={outputPath}, view={view}, grid={grid}, atX={atX}, atY={atY}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = targetInstanceId,
                OutputPath = outputPath,
                View = view,
                Grid = grid,
                AtX = atX,
                AtY = atY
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
