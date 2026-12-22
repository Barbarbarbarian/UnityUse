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
     Description("List the scene hierarchy. Every object in the result carries instance_id and scene fields, usable for precise references in subsequent get_object/find_references calls.")]
    public async Task<string> ListHierarchy(
        [Description("Scene path such as 'Parent/Child' (no leading slash). Supports scene:-qualified addresses ('scene:<scene name>/<path>' restricts resolution to a single scene; the reserved name 'scene:DontDestroyOnLoad' without a sub-path lists that scene's roots — play-mode persistent objects such as Enviro and other managers live there). Defaults to the root")] string? path = null,
        [Description("Unity InstanceId; locates the object directly by ID, takes priority over path")] int? instance_id = null,
        [Description("Recursion depth (default 1; negative = unlimited)")] int depth = 1,
        [Description("Whether to include inactive objects (default true)")] bool include_inactive = true,
        [Description("Prefab asset path (e.g. 'Assets/Prefabs/Player.prefab'); when given, loads the prefab and lists its child hierarchy. Priority: asset_path > instance_id > path")] string? asset_path = null,
        [Description("Only show objects that have MonoBehaviour scripts; the component list contains scripts only, each with its enabled state (default false)")] bool scripts_only = false,
        [Description("Populate prefab instance info for every node (is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root; Editor only including Play mode, ignored on Runtime Players; default false)")] bool include_prefab_info = false)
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
     Description("Get detailed information about a GameObject.")]
    public async Task<string> GetObject(
        [Description("Scene object path (e.g. 'Main Camera'; scene:-qualified addresses supported, e.g. 'scene:DontDestroyOnLoad/Enviro 3' to address play-mode persistent objects)")] string? scene_path = null,
        [Description("Unity InstanceId")] int? instance_id = null,
        [Description("Prefab asset path (e.g. 'Assets/Prefabs/Player.prefab'). Priority: asset_path > instance_id > scene_path")] string? asset_path = null,
        [Description("Populate prefab instance info (is_prefab_instance/prefab_asset_path/prefab_asset_type/prefab_instance_status/nearest+outermost_prefab_instance_root; Editor only including Play mode; default false)")] bool include_prefab_info = false,
        [Description("Expand prefab override details and summary counts (added/removed components, added gameobjects, object overrides list; requires include_prefab_info=true, Editor only; default false)")] bool include_prefab_overrides = false,
        [Description("Include the child navigation summary children_summary (total/truncated/items, a one-page stub: id/name/active/childCount/components; items caps at 100, beyond that truncated=true with the real total returned; when false only childCount + children_truncated)")] bool children = false,
        [Description("Optional serialized-field name filter (array of names, e.g. [\"m_Health\", \"armor\"]): the result keeps only these fields plus identity, and a 'missing' list carries names not found on the object")] string[]? props = null)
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
                Children = children,
                Props = props == null ? null : new List<string>(props)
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
     Description("Search scene objects (covers all loaded scenes plus the DontDestroyOnLoad scene; play-mode persistent objects such as managers are found directly). For DDOL objects the result path is the qualified form 'scene:DontDestroyOnLoad/...', usable for direct follow-up lookups.")]
    public async Task<string> FindObjects(
        [Description("Name search keyword (substring or regex; provide this or type)")] string? query = null,
        [Description("Treat query as a regular expression for name matching (default false)")] bool use_regex = false,
        [Description("Component type name filter (e.g. 'Rigidbody', 'Camera')")] string? type = null,
        [Description("Include inactive objects (default true)")] bool include_inactive = true,
        [Description("Maximum number of results (default 100)")] int max_results = 100,
        [Description("Search root path (optional; scene:-qualified addresses supported)")] string? path = null,
        [Description("Search root InstanceId (optional; takes priority over path)")] int? instance_id = null)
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
     Description("Find all scene objects that reference the given GameObject (search covers all loaded scenes plus the DontDestroyOnLoad scene). When given a GameObject, matching automatically covers the GO itself and every Component on it.")]
    public async Task<string> FindReferences(
        [Description("Target object path")] string? target_path = null,
        [Description("Target InstanceId (takes priority over target_path)")] int? target_instance_id = null,
        [Description("Maximum number of results (default 50)")] int max_results = 50)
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
     Description("Get Unity Console logs. Polling with since + filter is the standard way to collect results from asynchronous commands (refresh_assets/run_tests/scan_test): use the response's timestamp as since, then filter on the marker keyword.")]
    public async Task<string> GetLogs(
        [Description("Maximum number of logs to return (default 50)")] int count = 50,
        [Description("Log level filter (default all); 'error' matches everything Unity Console counts as errors — LogError, uncaught exceptions and failed assertions — so an empty error result means the Console red counter is truly zero")] LogLevelFilter level = LogLevelFilter.All,
        [Description("Regex filter (matched against message content, inclusive)")] string? filter = null,
        [Description("Regex exclusion (matching entries are not returned); use it to eliminate per-frame repeating noise logs like 'There are 2 audio listeners' so real errors are not pushed out of the ring buffer")] string? exclude = null,
        [Description("ISO 8601 timestamp (e.g. 2026-01-01T12:00:00.1234567+08:00), or the anchor 'reload' (Editor only): only logs after that instant are returned — the timestamp in the responses of async commands such as refresh_assets/run_tests/scan_test can be used directly, and 'reload' scopes to after the most recent domain boundary (editor start or last domain reload) with no timestamp bookkeeping; an invalid timestamp format returns an error instead of being silently ignored")] string? since = null)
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
     Description("Capture a screenshot of a view. Asynchronous captures return task_id + file_path; the authoritative terminal state is status(task_id=...) or the unique 'task completed id=<task_id>' marker (verified fresh frame / successful offscreen fallback / capture failure / timeout). The image is inlined only when the file already exists at response time. Resolution equals the view's current size; Game view includes UI. Coordinates match click_ui/input scripts: screen pixels, bottom-left origin.")]
    public async Task<CallToolResult> CaptureScreenshot(
        [Description("Target object path (optional; only effective in scene view)")] string? target_path = null,
        [Description("Target InstanceId (optional; only effective in scene view)")] int? target_instance_id = null,
        [Description("Output path (optional; defaults to the project's Temp directory)")] string? output_path = null,
        [Description("Which view to capture: scene (Scene view, default) or game (Game view, includes UI)")] ScreenshotView view = ScreenshotView.Scene,
        [Description("Grounding grid spacing in pixels (e.g. 100), game view only: draws a grid with coordinate labels plus a (0,0) origin marker at the bottom-left — the image itself carries a coordinate system, so screen coordinates can be read directly off it")] int? grid = null,
        [Description("x of the crosshair to draw at the given coordinate (screen pixels, bottom-left origin; verification loop: predict coordinates → visually confirm), game view only")] float? at_x = null,
        [Description("y of the crosshair (same as at_x), game view only")] float? at_y = null)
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
