using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// list_hierarchy command - List scene hierarchy
/// </summary>
public class ListHierarchyCommand : UnityCommandBase
{
    public ListHierarchyCommand() : base(
        name: "list_hierarchy",
        alias: "lh",
        description: "List scene hierarchy",
        usage: "list_hierarchy [path] [--id=INSTANCE_ID] [--depth=N] [--include-inactive=true|false] [--asset=PATH] [--show-id] [--scripts-only] [--include-prefab-info]",
        detailDescription: @"List scene hierarchy as a tree structure.

Parameters:
- path: Root object path (optional, default '/' for root-level objects)
- --id=INSTANCE_ID: Look up object by Unity InstanceId (optional)
- depth: Depth of traverse (optional, default 1)
- include-inactive: Include inactive objects (optional, default true)
- --asset=PATH: Prefab asset path (e.g. Assets/Prefabs/Player.prefab)
- --show-id: Show InstanceId for each object (optional)
- --scripts-only: Only show GameObjects with MonoBehaviour scripts
- --include-prefab-info: Tag prefab instance nodes (prefab/prefab variant/nested) + asset path. Editor only.

Priority: --asset > --id > path

Examples:
- list_hierarchy                    # List root objects (depth 1)
- list_hierarchy --depth=3           # List 3 levels deep
- list_hierarchy --show-id           # List with InstanceId displayed
- list_hierarchy --id=12345          # List children of object by InstanceId
- list_hierarchy FPS_Controller      # List children of FPS_Controller
- list_hierarchy --asset=Assets/Prefabs/Player.prefab  # List Prefab hierarchy
- list_hierarchy --scripts-only      # Only show GameObjects with scripts
- list_hierarchy --include-prefab-info  # Tag prefab instances + asset paths",
        validator: args => true,
        action: ExecuteListHierarchy)
    {
    }

    private static void ExecuteListHierarchy(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--id", "--instance_id", "--depth", "--include-inactive", "--asset", "--asset_path",
            "--show-id", "--scripts-only", "--include-prefab-info"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--show-id", "--scripts-only", "--include-prefab-info"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? path = positionals.Count > 0 ? positionals[0] : null;
        int? instanceId = null;
        var depth = 1;
        var includeInactive = true;
        var showId = true;  // 默认显示 instance_id（与 MCP 一致），--show-id 保留向后兼容
        var scriptsOnly = GetFlag(flags, "--scripts-only") != null;
        var includePrefabInfo = GetFlag(flags, "--include-prefab-info") != null;
        string? assetPath = null;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (idStr != null && int.TryParse(idStr, out var idVal))
            instanceId = idVal;

        var depthStr = GetFlag(flags, "--depth");
        if (depthStr != null && int.TryParse(depthStr, out var depthVal))
            depth = depthVal;

        var inclStr = GetFlag(flags, "--include-inactive");
        if (inclStr != null && bool.TryParse(inclStr, out var inclVal))
            includeInactive = inclVal;

        assetPath = GetFlag(flags, "--asset", "--asset_path");

        ExecuteAsync(path, instanceId, depth, includeInactive, showId, scriptsOnly, assetPath, includePrefabInfo).Wait();
    }

    private static async Task ExecuteAsync(string? path, int? instanceId, int depth, bool includeInactive, bool showId, bool scriptsOnly, string? assetPath, bool includePrefabInfo)
    {
        await ExecuteWithConnectionAsync(async connection =>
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
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintHierarchy(response, showId, scriptsOnly, isAssetQuery: !string.IsNullOrEmpty(assetPath), includePrefabInfo);
        });
    }

    private static void PrintHierarchy(string jsonStr, bool showId, bool scriptsOnly, bool isAssetQuery, bool includePrefabInfo)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (ProcessResponse(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // Navigate to result.children
            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("children", out var children) &&
                children.ValueKind == JsonValueKind.Array)
            {
                var childList = children.EnumerateArray().ToList();
                if (isAssetQuery && childList.Count == 1)
                {
                    // Asset query: print root item without tree prefix, then its children
                    PrintObject(childList[0], "", true, showId, scriptsOnly, includePrefabInfo, isRoot: true);
                }
                else
                {
                    for (int i = 0; i < childList.Count; i++)
                    {
                        PrintObject(childList[i], "", i == childList.Count - 1, showId, scriptsOnly, includePrefabInfo);
                    }
                }
            }
            else
            {
                // Fallback: print raw JSON with indentation
                Console.WriteLine(doc.RootElement.ToString());
            }
        }
        catch (JsonException)
        {
            // Fallback: print as-is
            Console.WriteLine(jsonStr);
        }
    }

    private static void PrintObject(JsonElement obj, string prefix, bool isLast, bool showId, bool scriptsOnly, bool includePrefabInfo, bool isRoot = false)
    {
        var name = obj.GetProperty("name").GetString() ?? "?";
        var instanceId = obj.TryGetProperty("instance_id", out var idProp) ? idProp.GetInt32() : 0;
        var active = obj.GetProperty("active").GetBoolean();
        var childCount = obj.GetProperty("childCount").GetInt32();
        // Build component list
        var compList = "";
        if (scriptsOnly && obj.TryGetProperty("component_details", out var details) &&
            details.ValueKind == JsonValueKind.Array && details.GetArrayLength() > 0)
        {
            // scripts_only mode: use component_details with enabled state
            var parts = new List<string>();
            foreach (var detail in details.EnumerateArray())
            {
                var type = detail.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (string.IsNullOrEmpty(type)) continue;
                var enabled = detail.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True;
                parts.Add(enabled ? $"{type} (enabled)" : $"{type} (disabled)");
            }
            if (parts.Count > 0)
            {
                compList = $" [{string.Join(", ", parts)}]";
            }
        }
        else if (obj.TryGetProperty("components", out var components) &&
            components.ValueKind == JsonValueKind.Array)
        {
            var compNames = components.EnumerateArray()
                .Select(c => c.GetString())
                .Where(c => !string.IsNullOrEmpty(c) && c != "Transform")
                .ToArray();
            if (compNames.Length > 0)
            {
                compList = $" [{string.Join(", ", compNames)}]";
            }
        }

        // Status + InstanceId 合并为圆括号标注（与组件列表的方括号区分）
        var infoParts = new List<string>();
        if (showId && instanceId != 0) infoParts.Add($"id: {instanceId}");
        if (!active) infoParts.Add("inactive");

        // Prefab 实例标签（include_prefab_info=true 时填充）
        string? prefabPathTag = null;
        if (includePrefabInfo && obj.TryGetProperty("is_prefab_instance", out var isInstProp)
            && isInstProp.ValueKind == JsonValueKind.True)
        {
            var prefabType = GetStringProperty(obj, "prefab_asset_type");
            var status = GetStringProperty(obj, "prefab_instance_status");
            var nearest = GetStringProperty(obj, "nearest_prefab_instance_root");
            var outermost = GetStringProperty(obj, "outermost_prefab_instance_root");
            var isNested = !string.IsNullOrEmpty(nearest) && !string.IsNullOrEmpty(outermost)
                && nearest != outermost;
            var tag = prefabType switch
            {
                "Variant" => "prefab variant",
                "Regular" => "prefab",
                "Model" => "model prefab",
                _ => "prefab"
            };
            if (isNested) tag = "nested " + tag;
            if (!string.IsNullOrEmpty(status) && status == "Disconnected")
                tag += ", disconnected";
            infoParts.Add(tag);
            // asset 路径作为独立标注，跟在 infoTag 之后
            prefabPathTag = GetStringProperty(obj, "prefab_asset_path");
        }

        var infoTag = infoParts.Count > 0 ? $" ({string.Join(", ", infoParts)})" : "";
        var assetTag = prefabPathTag != null ? $"  ({prefabPathTag})" : "";

        // Tree connector (root item in asset query has no prefix)
        var connector = isRoot ? "" : (isLast ? "└── " : "├── ");

        // Print current line
        Console.WriteLine($"{prefix}{connector}{name}{infoTag}{compList}{assetTag}");

        // Print children or child count placeholder
        if (childCount > 0)
        {
            var childPrefix = isRoot ? "" : prefix + (isLast ? "    " : "│   ");

            if (obj.TryGetProperty("children", out var children) &&
                children.ValueKind == JsonValueKind.Array &&
                children.GetArrayLength() > 0)
            {
                // Children are included in response, print them
                var childList = children.EnumerateArray().ToList();
                for (int i = 0; i < childList.Count; i++)
                {
                    PrintObject(childList[i], childPrefix, i == childList.Count - 1, showId, scriptsOnly, includePrefabInfo);
                }
            }
            else
            {
                // Children not included (depth limit or filtered out)
                var depthLimited = obj.TryGetProperty("children_truncated", out var truncProp)
                                   && truncProp.ValueKind == JsonValueKind.True;
                var note = depthLimited
                    ? ", depth-limited — increase --depth to expand"
                    : ", filtered out by --include-inactive/--scripts-only";
                Console.WriteLine($"{childPrefix}└── ({childCount} children{note})");
            }
        }
    }
}
