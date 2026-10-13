using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class SceneTools : StatelessToolBase
{
    [McpServerTool(Title = "List Scene Hierarchy", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("列举场景层级。返回结果中每个物体会自带 instance_id 与 scene 字段，可用于后续 get_object/find_references 精确引用。")]
    public async Task<string> ListHierarchy(
        [Description("场景路径，如 'Parent/Child'（不带前导斜杠）。支持 scene: 限定地址（'scene:<场景名>/<路径>' 限定单场景解析；保留名 'scene:DontDestroyOnLoad' 不带子路径时列出该场景根——播放态常驻对象如 Enviro 等管理器都在其中）。默认根目录")] string? path = null,
        [Description("Unity InstanceId，通过 ID 直接定位物体，优先级高于 path")] int? instance_id = null,
        [Description("递归深度（默认 1）")] int depth = 1,
        [Description("是否包含非活动物体（默认 true）")] bool include_inactive = true,
        [Description("Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'），指定后加载 Prefab 并列举其子物体层级。优先级：asset_path > instance_id > path")] string? asset_path = null,
        [Description("只显示含 MonoBehaviour 脚本的物体；组件列表只含脚本并附带 enabled 状态（默认 false）")] bool scripts_only = false,
        [Description("为每个节点填充 prefab 实例信息（is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root；仅 Editor 含 Play Mode 支持，Runtime Player 忽略；默认 false）")] bool include_prefab_info = false)
    {
        Logger.Debug($"ListHierarchy called, path={path}, instance_id={instance_id}, depth={depth}, include_inactive={include_inactive}, asset_path={asset_path}, scripts_only={scripts_only}, include_prefab_info={include_prefab_info}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ListHierarchyParameters
            {
                Path = path,
                InstanceId = instance_id,
                Depth = depth,
                IncludeInactive = include_inactive,
                AssetPath = asset_path,
                ScriptsOnly = scripts_only,
                IncludePrefabInfo = include_prefab_info
            };

            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Get GameObject Details", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 GameObject 的详细信息。")]
    public async Task<string> GetObject(
        [Description("场景物体路径（如 'Main Camera'；支持 scene: 限定地址，如 'scene:DontDestroyOnLoad/Enviro 3' 寻址播放态常驻对象）")] string? scene_path = null,
        [Description("Unity InstanceId")] int? instance_id = null,
        [Description("Prefab 资产路径（如 'Assets/Prefabs/Player.prefab'）。优先级：asset_path > instance_id > scene_path")] string? asset_path = null,
        [Description("填充 prefab 实例信息（is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root；仅 Editor 含 Play Mode 支持；默认 false）")] bool include_prefab_info = false,
        [Description("展开 prefab override 详情与摘要计数（added/removed components、added gameobjects、object overrides 列表；依赖 include_prefab_info=true，仅 Editor；默认 false）")] bool include_prefab_overrides = false,
        [Description("附带子物体导航摘要 children_summary（total/truncated/items 一页 stub：id/name/active/childCount/components，items 上限 100，超限 truncated=true 且回传真实 total；默认 false 时仅 childCount + children_truncated）")] bool children = false)
    {
        Logger.Debug($"GetObject called, scene_path={scene_path}, instance_id={instance_id}, asset_path={asset_path}, include_prefab_info={include_prefab_info}, include_prefab_overrides={include_prefab_overrides}, children={children}");

        if (string.IsNullOrEmpty(scene_path) && !instance_id.HasValue && string.IsNullOrEmpty(asset_path))
        {
            return JsonSerializer.Serialize(new GetObjectResponse { Error = "scene_path, instance_id, or asset_path is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new GetObjectParameters
            {
                ScenePath = scene_path,
                InstanceId = instance_id,
                AssetPath = asset_path,
                IncludePrefabInfo = include_prefab_info,
                IncludePrefabOverrides = include_prefab_overrides,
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

    [McpServerTool(Title = "Find Scene Objects", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("搜索场景物体（范围含所有已加载场景与 DontDestroyOnLoad 场景，播放态常驻对象如各类管理器可直接搜到）。结果 path 对 DDOL 对象为 'scene:DontDestroyOnLoad/...' 限定形式，可直接回查。")]
    public async Task<string> FindObjects(
        [Description("名称搜索关键词（支持子串匹配或正则；与 type 至少提供一个）")] string? query = null,
        [Description("query 使用正则表达式匹配名称（默认 false）")] bool use_regex = false,
        [Description("组件类型名称过滤（如 'Rigidbody'、'Camera'）")] string? type = null,
        [Description("包含非活动物体（默认 true）")] bool include_inactive = true,
        [Description("最大结果数（默认 100）")] int max_results = 100,
        [Description("搜索根节点路径（可选，支持 scene: 限定地址）")] string? path = null,
        [Description("搜索根节点 InstanceId（可选，优先于 path）")] int? instance_id = null)
    {
        Logger.Debug($"FindObjects called, query={query}, use_regex={use_regex}, type={type}, include_inactive={include_inactive}, max_results={max_results}, path={path}, instance_id={instance_id}");

        if (string.IsNullOrEmpty(query) && string.IsNullOrEmpty(type))
        {
            return JsonSerializer.Serialize(new FindResponse { Query = "", Results = new List<GameObjectInfo>(), Count = 0, Error = "query or type is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new FindParameters
            {
                Query = query ?? "",
                UseRegex = use_regex,
                Type = type,
                IncludeInactive = include_inactive,
                MaxResults = max_results,
                Path = path,
                InstanceId = instance_id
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

    [McpServerTool(Title = "Find GameObject References", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("查找引用了指定 GameObject 的所有场景物体（搜索范围含所有已加载场景与 DontDestroyOnLoad 场景）。传入 GameObject 时自动匹配该 GO 及其上所有 Component。")]
    public async Task<string> FindReferences(
        [Description("目标物体路径")] string? target_path = null,
        [Description("目标 InstanceId（优先于 target_path）")] int? target_instance_id = null,
        [Description("最大结果数（默认 50）")] int max_results = 50)
    {
        Logger.Debug($"FindReferences called, target_path={target_path}, target_instance_id={target_instance_id}, max_results={max_results}");

        if (string.IsNullOrEmpty(target_path) && !target_instance_id.HasValue)
        {
            return JsonSerializer.Serialize(new FindReferencesResponse { Error = "target_path or target_instance_id is required" }, JsonOptions);
        }

        return await ExecuteAsync(async connection =>
        {
            var parameters = new FindReferencesParameters
            {
                TargetPath = target_path,
                TargetInstanceId = target_instance_id,
                MaxResults = max_results
            };

            var response = await connection.SendCommandAsync("find_references", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new FindReferencesResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Get Console Logs", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 Unity Console 日志。since + filter 轮询是异步命令（refresh_assets/run_tests/scan_test）获取结果的标准方式：用响应里的 timestamp 作 since，再 filter marker 关键字。")]
    public async Task<string> GetLogs(
        [Description("返回的最大日志数量（默认 50）")] int count = 50,
        [Description("日志级别过滤（默认 all）")] LogLevelFilter level = LogLevelFilter.All,
        [Description("正则表达式过滤（匹配消息内容，包含）")] string? filter = null,
        [Description("正则表达式排除（匹配则不返回），用于消除 'There are 2 audio listeners' 这类每帧重复的噪声日志，避免真错误被挤出环形缓冲区")] string? exclude = null,
        [Description("ISO 8601 时间戳（如 2026-01-01T12:00:00.1234567+08:00），只返回该时刻之后的日志——refresh_assets/run_tests/scan_test 等异步命令响应里的 timestamp 可直接使用；时间戳格式非法会返回错误而不是静默忽略")] string? since = null)
    {
        Logger.Debug($"GetLogs called, count={count}, level={level}, filter={filter}, exclude={exclude}, since={since}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level.ToString().ToLowerInvariant(),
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

    [McpServerTool(Title = "Capture Screenshot", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("捕捉视图截图。图像以 MCP image content 内联返回（vision 客户端直接渲染，省一次读盘）；文件路径与 screen_size（截图时分辨率上下文）在文本 JSON 中。分辨率=视图当前大小。game 视图截图包含 UI，但在帧末异步写盘：命令返回时文件可能尚未生成（此时仅返回路径，稍候读盘）。坐标约定与 click_ui/输入脚本一致：屏幕像素，左下原点。")]
    public async Task<CallToolResult> CaptureScreenshot(
        [Description("目标物体路径（可选，仅 scene 视图有效）")] string? target_path = null,
        [Description("目标 InstanceId（可选，仅 scene 视图有效）")] int? target_instance_id = null,
        [Description("保存路径（可选，默认项目 Temp 目录）")] string? output_path = null,
        [Description("截图视图：scene（场景视图，默认）或 game（Game 视图，含 UI）")] ScreenshotView view = ScreenshotView.Scene,
        [Description("grounding 网格间距像素（如 100），仅 game 视图：绘制带坐标标签的网格 + 左下角 (0,0) 原点标记——图像自身携带坐标系，据此可直接读出屏幕坐标")] int? grid = null,
        [Description("在指定坐标画十字线的 x（屏幕像素，左下原点；校验环：预测坐标→目视确认），仅 game 视图")] float? at_x = null,
        [Description("十字线的 y（同 at_x），仅 game 视图")] float? at_y = null)
    {
        Logger.Debug($"CaptureScreenshot called, target_path={target_path}, target_instance_id={target_instance_id}, output_path={output_path}, view={view}, grid={grid}, at_x={at_x}, at_y={at_y}");

        var json = await ExecuteAsync(async connection =>
        {
            var parameters = new ScreenshotParameters
            {
                TargetPath = target_path,
                TargetInstanceId = target_instance_id,
                OutputPath = output_path,
                View = view.ToString().ToLowerInvariant(),
                Grid = grid,
                AtX = at_x,
                AtY = at_y
            };

            var response = await connection.SendCommandAsync("capture_screenshot", parameters, ConnectionManager.ScreenshotTimeoutMs);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ScreenshotResponse { Success = false, Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });

        // 图像内联：成功响应携带 file_path 且文件已落盘时追加 image content 块。
        // game 视图帧末异步写盘——文件不存在时跳过（文本里的路径 + 稍候读盘语义已在描述中约定）
        var content = new List<ContentBlock> { new TextContentBlock { Text = json } };
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("result", out var r) &&
                r.TryGetProperty("file_path", out var fp) &&
                fp.GetString() is { Length: > 0 } filePath &&
                File.Exists(filePath))
            {
                content.Add(ImageContentBlock.FromBytes(File.ReadAllBytes(filePath), "image/png"));
            }
        }
        catch
        {
            // 路径解析/读盘失败不掩盖截图结果本身，文本内容已足够
        }

        return new CallToolResult { Content = content };
    }
}
