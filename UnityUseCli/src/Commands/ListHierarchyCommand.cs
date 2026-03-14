using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// list_hierarchy command - List scene hierarchy
/// </summary>
public class ListHierarchyCommand : UnityCommandBase
{
    public ListHierarchyCommand() : base(
        name: "list_hierarchy",
        description: "List scene hierarchy",
        usage: "list_hierarchy [path] [--depth=N] [--include-inactive=true|false]",
        detailDescription: @"List scene hierarchy as a tree structure.

Parameters:
- path: Root object path (optional, default '/' for root-level objects)
- depth: Depth of traverse (optional, default 1)
- include-inactive: Include inactive objects (optional, default true)

Examples:
- list_hierarchy                    # List root objects (depth 1)
- list_hierarchy --depth=3           # List 3 levels deep
- list_hierarchy FPS_Controller      # List children of FPS_Controller",
        validator: args => true,
        action: ExecuteListHierarchy)
    {
    }

    private static void ExecuteListHierarchy(string[] args)
    {
        string? path = null;
        var depth = 1;
        var includeInactive = true;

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
            else if (arg == "--include-inactive=true")
            {
                includeInactive = true;
            }
            else if (arg == "--include-inactive=false")
            {
                includeInactive = false;
            }
            else if (!arg.StartsWith("--"))
            {
                path = arg;
            }
        }

        ExecuteAsync(path, depth, includeInactive).Wait();
    }

    private static async Task ExecuteAsync(string? path, int depth, bool includeInactive)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
        }

        using var connection = new ConnectionManager();
        try
        {
            await connection.ConnectAsync(pipeName);
            var parameters = new LsParameters
            {
                Path = path,
                Depth = depth,
                IncludeInactive = includeInactive
            };

            var response = await connection.SendCommandAsync("list_hierarchy", parameters);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintHierarchy(response);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }

    private static void PrintHierarchy(string jsonStr)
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
                for (int i = 0; i < childList.Count; i++)
                {
                    PrintObject(childList[i], "", i == childList.Count - 1);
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

    private static void PrintObject(JsonElement obj, string prefix, bool isLast)
    {
        var name = obj.GetProperty("name").GetString() ?? "?";
        var active = obj.GetProperty("active").GetBoolean();
        var childCount = obj.GetProperty("childCount").GetInt32();
        var components = obj.GetProperty("components");

        // Build component list (exclude Transform)
        var compList = "";
        if (components.ValueKind == JsonValueKind.Array)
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

        // Tree connector
        var connector = isLast ? "└── " : "├── ";

        // Print current line
        Console.WriteLine($"{prefix}{connector}{name}{status}{compList}");

        // Print children
        if (childCount > 0 && obj.TryGetProperty("children", out var children) &&
            children.ValueKind == JsonValueKind.Array)
        {
            var childList = children.EnumerateArray().ToList();
            for (int i = 0; i < childList.Count; i++)
            {
                var newPrefix = prefix + (isLast ? "    " : "│   ");
                PrintObject(childList[i], newPrefix, i == childList.Count - 1);
            }
        }
    }
}
