using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// get_object command - Get detailed info for a GameObject (scene object or Prefab)
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        alias: "go",
        description: "Get detailed info for a GameObject (scene object or Prefab)",
        usage: "get_object <path> [--id=N] [--asset=PATH]",
        detailDescription: @"Get detailed information for a GameObject.

Supports scene objects and Prefab assets. Returns the same GameObjectInfo structure for both.

Parameters:
- path: Scene object path (optional if --id or --asset is specified)
- --id: Unity InstanceId (optional)
- --asset: Prefab asset path (optional)

Priority: --asset > --id > path

Examples:
- get_object Main Camera       # Get info for Main Camera object
- get_object FPS_Controller/MainCamera  # Get info for nested object
- get_object --id=12345        # Get info by InstanceId
- get_object --asset=Assets/Prefabs/Player.prefab  # Get Prefab info",
        validator: args => args.Length >= 1,
        action: ExecuteGetObject)
    {
    }

    private static void ExecuteGetObject(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--id", "--instance_id", "--asset", "--asset_path"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? path = positionals.Count > 0 ? positionals[0] : null;
        int? instanceId = null;
        string? assetPath = null;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (idStr != null && int.TryParse(idStr, out var id))
            instanceId = id;

        assetPath = GetFlag(flags, "--asset", "--asset_path");

        ExecuteAsync(path, instanceId, assetPath).Wait();
    }

    private static async Task ExecuteAsync(string? path, int? instanceId, string? assetPath)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new GetObjectParameters
            {
                ScenePath = path,
                InstanceId = instanceId,
                AssetPath = assetPath
            };
            var response = await connection.SendCommandAsync("get_object", parameters);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintObjectInfo(response);
        });
    }

    private static void PrintObjectInfo(string jsonStr)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // Check for success flag
            if (root.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorElem))
                {
                    WriteError(ExtractErrorMessage(errorElem));
                }
                else
                {
                    WriteError("Operation failed");
                }
                return;
            }

            // Get result object
            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                // Check if result has an "object" nested inside, or is the object itself
                if (result.TryGetProperty("object", out var nestedObj) &&
                    nestedObj.ValueKind == JsonValueKind.Object)
                {
                    PrintObject(nestedObj);
                }
                else if (result.TryGetProperty("name", out _))
                {
                    // result itself is the object (has "name" property)
                    PrintObject(result);
                }
                else if (result.TryGetProperty("error", out var errorElem2))
                {
                    WriteError(ExtractErrorMessage(errorElem2));
                }
                else
                {
                    Console.WriteLine(doc.RootElement.ToString());
                }
            }
            else
            {
                Console.WriteLine(doc.RootElement.ToString());
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }

    /// <summary>
    /// 从 JSON error 元素提取消息（兼容 String 和 Object 两种结构）
    /// </summary>
    private static string ExtractErrorMessage(JsonElement errorElem)
    {
        if (errorElem.ValueKind == JsonValueKind.Object)
        {
            return GetStringProperty(errorElem, "message") ?? "Unknown error";
        }
        if (errorElem.ValueKind == JsonValueKind.String)
        {
            return errorElem.GetString() ?? "Unknown error";
        }
        return "Unknown error";
    }

    private static void PrintObject(JsonElement obj)
    {
        var name = GetStringProperty(obj, "name") ?? "?";
        var instanceId = GetIntProperty(obj, "instance_id");
        var assetPath = GetStringProperty(obj, "asset_path");
        var assetGuid = GetStringProperty(obj, "asset_guid");
        var assetType = GetStringProperty(obj, "asset_type");

        Console.WriteLine($"Name: {name}");
        Console.WriteLine($"InstanceId: {instanceId}");
        if (!string.IsNullOrEmpty(assetPath))
            Console.WriteLine($"Asset Path: {assetPath}");
        if (!string.IsNullOrEmpty(assetGuid))
            Console.WriteLine($"Asset GUID: {assetGuid}");
        if (!string.IsNullOrEmpty(assetType))
            Console.WriteLine($"Asset Type: {assetType}");

        if (assetType == "scriptable_object")
        {
            PrintScriptableObject(obj);
            return;
        }

        // GameObject 专属字段
        var path = GetStringProperty(obj, "path") ?? "?";
        var active = GetBoolProperty(obj, "active");
        var activeSelf = GetBoolProperty(obj, "active_self");
        var tag = GetStringProperty(obj, "tag") ?? "Untagged";
        var layer = GetStringProperty(obj, "layer") ?? "0";
        var childCount = GetIntProperty(obj, "childCount");

        Console.WriteLine($"Path: {path}");
        Console.WriteLine($"Active: {active} (self: {activeSelf})");
        Console.WriteLine($"Tag: {tag}");
        Console.WriteLine($"Layer: {layer}");
        Console.WriteLine($"Children: {childCount}");

        // Components
        if (obj.TryGetProperty("components", out var components) &&
            components.ValueKind == JsonValueKind.Array)
        {
            var compList = components.EnumerateArray()
                .Select(c => c.GetString())
                .Where(c => !string.IsNullOrEmpty(c))
                .ToList();
            Console.WriteLine($"Components: {string.Join(", ", compList)}");
        }

        // Component details
        if (obj.TryGetProperty("componentDetails", out var details) &&
            details.ValueKind == JsonValueKind.Array)
        {
            Console.WriteLine("\nComponent Details:");
            foreach (var detail in details.EnumerateArray())
            {
                var type = GetStringProperty(detail, "type") ?? "?";
                var enabled = GetNullableBoolProperty(detail, "enabled");
                var props = GetStringProperty(detail, "properties") ?? "";

                var enabledStr = enabled switch
                {
                    true => "enabled",
                    false => "disabled",
                    null => ""  // 组件没有 enabled 属性
                };

                var header = string.IsNullOrEmpty(enabledStr)
                    ? $"  [{type}]"
                    : $"  [{type}] ({enabledStr})";
                Console.WriteLine(header);

                if (!string.IsNullOrEmpty(props))
                {
                    // props may contain embedded newlines (either from the
                    // ≥3-fields-per-line rule in the printers, or from the
                    // multi-driver layout_source block). Re-indent every
                    // continuation line so all field/driver rows align under
                    // the [Component] header.
                    var indented = props.Replace("\n", "\n    ");
                    Console.WriteLine($"    {indented}");
                }
            }
        }
    }

    private static void PrintScriptableObject(JsonElement obj)
    {
        var soType = GetStringProperty(obj, "so_type");
        if (!string.IsNullOrEmpty(soType))
            Console.WriteLine($"Script Type: {soType}");

        if (obj.TryGetProperty("serialized_fields", out var fields) &&
            fields.ValueKind == JsonValueKind.Array)
        {
            Console.WriteLine("\nSerialized Fields:");
            foreach (var field in fields.EnumerateArray())
            {
                var fieldName = GetStringProperty(field, "name") ?? "?";
                var fieldType = GetStringProperty(field, "type") ?? "?";
                var fieldValue = GetStringProperty(field, "value") ?? "";
                Console.WriteLine($"  {fieldName} ({fieldType}): {fieldValue}");
            }
        }
    }
    
}
