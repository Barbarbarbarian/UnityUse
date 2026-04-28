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
        usage: "list_hierarchy [path] [--id=INSTANCE_ID] [--depth=N] [--include-inactive=true|false] [--asset=PATH] [--show-id] [--scripts-only]",
        detailDescription: @"List scene hierarchy as a tree structure.

Parameters:
- path: Root object path (optional, default '/' for root-level objects)
- --id=INSTANCE_ID: Look up object by Unity InstanceId (optional)
- depth: Depth of traverse (optional, default 1)
- include-inactive: Include inactive objects (optional, default true)
- --asset=PATH: Prefab asset path (e.g. Assets/Prefabs/Player.prefab)
- --show-id: Show InstanceId for each object (optional)
- --scripts-only: Only show GameObjects with MonoBehaviour scripts

Priority: --asset > --id > path

Examples:
- list_hierarchy                    # List root objects (depth 1)
- list_hierarchy --depth=3           # List 3 levels deep
- list_hierarchy --show-id           # List with InstanceId displayed
- list_hierarchy --id=12345          # List children of object by InstanceId
- list_hierarchy FPS_Controller      # List children of FPS_Controller
- list_hierarchy --asset=Assets/Prefabs/Player.prefab  # List Prefab hierarchy
- list_hierarchy --scripts-only      # Only show GameObjects with scripts",
        validator: args => true,
        action: ExecuteListHierarchy)
    {
    }

    private static void ExecuteListHierarchy(string[] args)
    {
        string? path = null;
        int? instanceId = null;
        var depth = 1;
        var includeInactive = true;
        var showId = false;
        var scriptsOnly = false;
        string? assetPath = null;

        // Parse arguments
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--depth="))
            {
                if (int.TryParse(arg.Substring(8), out var depthVal))
                {
                    depth = depthVal;
                }
            }
            else if (arg.StartsWith("--id="))
            {
                if (int.TryParse(arg.Substring(5), out var idVal))
                {
                    instanceId = idVal;
                }
            }
            else if (arg == "--include-inactive=true")
            {
                includeInactive = true;
            }
            else if (arg == "--include-inactive=false")
            {
                includeInactive = false;
            }
            else if (arg == "--show-id")
            {
                showId = true;
            }
            else if (arg == "--scripts-only")
            {
                scriptsOnly = true;
            }
            else if (arg.StartsWith("--asset="))
            {
                assetPath = arg.Substring(8);
            }
            else if (!arg.StartsWith("--"))
            {
                path = arg;
            }
        }

        ExecuteAsync(path, instanceId, depth, includeInactive, showId, scriptsOnly, assetPath).Wait();
    }

    private static async Task ExecuteAsync(string? path, int? instanceId, int depth, bool includeInactive, bool showId, bool scriptsOnly, string? assetPath)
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
                ScriptsOnly = scriptsOnly
            };

            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintHierarchy(response, showId, scriptsOnly, isAssetQuery: !string.IsNullOrEmpty(assetPath));
        });
    }

    private static void PrintHierarchy(string jsonStr, bool showId, bool scriptsOnly, bool isAssetQuery)
    {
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
                    PrintObject(childList[0], "", true, showId, scriptsOnly, isRoot: true);
                }
                else
                {
                    for (int i = 0; i < childList.Count; i++)
                    {
                        PrintObject(childList[i], "", i == childList.Count - 1, showId, scriptsOnly);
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

    private static void PrintObject(JsonElement obj, string prefix, bool isLast, bool showId, bool scriptsOnly, bool isRoot = false)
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

        // Status indicator
        var status = active == false ? " [inactive]" : "";

        // InstanceId display (only when --show-id is specified)
        var idDisplay = showId && instanceId != 0 ? $" [id:{instanceId}]" : "";

        // Tree connector (root item in asset query has no prefix)
        var connector = isRoot ? "" : (isLast ? "└── " : "├── ");

        // Print current line
        Console.WriteLine($"{prefix}{connector}{name}{idDisplay}{status}{compList}");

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
                    PrintObject(childList[i], childPrefix, i == childList.Count - 1, showId, scriptsOnly);
                }
            }
            else
            {
                // Children not included (depth limit), show count placeholder
                Console.WriteLine($"{childPrefix}└── ({childCount} children)");
            }
        }
    }
}
