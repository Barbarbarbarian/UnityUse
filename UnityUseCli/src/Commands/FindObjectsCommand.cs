using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// find_objects command - Search scene objects
/// </summary>
public class FindObjectsCommand : UnityCommandBase
{
    public FindObjectsCommand() : base(
        name: "find_objects",
        description: "Search scene objects",
        usage: "find_objects <query> [--include-inactive] [--max-results=N]",
        detailDescription: @"Search scene objects by name.

Parameters:
- query: Search keyword (required)
- include-inactive: Include inactive objects (optional, default true)
- max-results: Maximum results (optional, default 100)

Examples:
- find_objects Camera        # Find all objects with 'Camera' in name
- find_objects Player --max-results=10  # Find up to 10 objects with 'Player' in name",
        validator: args => args.Length > 0,
        action: ExecuteFindObjects)
    {
    }

    private static void ExecuteFindObjects(string[] args)
    {
        var query = args[0];
        var includeInactive = true;
        var maxResults = 100;

        for (int i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--include-inactive")
            {
                includeInactive = false;
            }
            else if (arg.StartsWith("--max-results="))
            {
                if (int.TryParse(arg.Substring(13), out var maxResultsVal))
                {
                    maxResults = maxResultsVal;
                }
            }
        }

        ExecuteAsync(query, includeInactive, maxResults).Wait();
    }

    private static async Task ExecuteAsync(string query, bool includeInactive, int maxResults)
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

        var parameters = new FindParameters
        {
            Query = query,
            IncludeInactive = includeInactive,
            MaxResults = maxResults
        };

        var response = await connection.SendCommandAsync("find_objects", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        PrintFindResults(response, query);
        await connection.DisconnectAsync();
    }

    private static void PrintFindResults(string jsonStr, string query)
    {
        // Check for error response
        if (CheckAndWriteError(jsonStr))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                var count = 0;
                if (result.TryGetProperty("count", out var countElem))
                {
                    count = countElem.GetInt32();
                }

                Console.WriteLine($"Found {count} object(s) matching \"{query}\":");

                if (result.TryGetProperty("results", out var results) &&
                    results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var obj in results.EnumerateArray())
                    {
                        var path = GetStringProperty(obj, "path") ?? "?";
                        var name = GetStringProperty(obj, "name") ?? "?";
                        var active = GetBoolProperty(obj, "active");

                        var status = active ? "" : " [inactive]";
                        Console.WriteLine($"  {path}{status}");
                    }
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
}
