using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// get_object command - Get detailed info for a scene object
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        alias: "go",
        description: "Get detailed info for a scene object",
        usage: "get_object <path> [--id=N]",
        detailDescription: @"Get detailed information for a scene object.

Parameters:
- path: Object path (optional if --id is specified)
- --id: Unity InstanceId (optional, takes priority over path)

Examples:
- get_object Main Camera       # Get info for Main Camera object
- get_object FPS_Controller/MainCamera  # Get info for nested object
- get_object --id=12345        # Get info by InstanceId",
        validator: args => args.Length >= 1,
        action: ExecuteGetObject)
    {
    }

    private static void ExecuteGetObject(string[] args)
    {
        string? path = null;
        int? instanceId = null;

        // Parse arguments
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--id="))
            {
                if (int.TryParse(arg.Substring(5), out var id))
                {
                    instanceId = id;
                }
            }
            else if (!arg.StartsWith("--"))
            {
                path = arg;
            }
        }

        ExecuteAsync(path, instanceId).Wait();
    }

    private static async Task ExecuteAsync(string? path, int? instanceId)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new CatParameters
            {
                Path = path,
                InstanceId = instanceId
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
                    WriteError(errorElem.GetString() ?? "Unknown error");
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
                    WriteError(errorElem2.GetString() ?? "Unknown error");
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

    private static void PrintObject(JsonElement obj)
    {
        var name = GetStringProperty(obj, "name") ?? "?";
        var path = GetStringProperty(obj, "path") ?? "?";
        var instanceId = GetIntProperty(obj, "instance_id");
        var active = GetBoolProperty(obj, "active");
        var tag = GetStringProperty(obj, "tag") ?? "Untagged";
        var layer = GetIntProperty(obj, "layer");
        var childCount = GetIntProperty(obj, "childCount");

        Console.WriteLine($"Name: {name}");
        Console.WriteLine($"Path: {path}");
        Console.WriteLine($"InstanceId: {instanceId}");
        Console.WriteLine($"Active: {active}");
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
                var props = GetStringProperty(detail, "properties") ?? "";
                Console.WriteLine($"  [{type}]");
                if (!string.IsNullOrEmpty(props))
                {
                    Console.WriteLine($"    {props}");
                }
            }
        }
    }

    private static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    private static bool GetBoolProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True)
        {
            return true;
        }
        return false;
    }

    private static int GetIntProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt32();
        }
        return 0;
    }
}
