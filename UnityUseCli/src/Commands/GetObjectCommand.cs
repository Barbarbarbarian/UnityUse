using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// get_object command - Get detailed info for a scene object
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        description: "Get detailed info for a scene object",
        usage: "get_object <path>",
        detailDescription: @"Get detailed information for a scene object.

Parameters:
- path: Object path (required)

Examples:
- get_object Main Camera       # Get info for Main Camera object
- get_object FPS_Controller/MainCamera  # Get info for nested object",
        validator: args => args.Length == 1,
        action: ExecuteGetObject)
    {
    }

    private static void ExecuteGetObject(string[] args)
    {
        ExecuteAsync(args[0]).Wait();
    }

    private static async Task ExecuteAsync(string path)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
        }

        using var connection = new ConnectionManager();
        await connection.ConnectAsync(pipeName);

        var parameters = new CatParameters { Path = path };
        var response = await connection.SendCommandAsync("get_object", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        PrintObjectInfo(response);
        await connection.DisconnectAsync();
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
        var active = GetBoolProperty(obj, "active");
        var tag = GetStringProperty(obj, "tag") ?? "Untagged";
        var layer = GetIntProperty(obj, "layer");
        var childCount = GetIntProperty(obj, "childCount");

        Console.WriteLine($"Name: {name}");
        Console.WriteLine($"Path: {path}");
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
