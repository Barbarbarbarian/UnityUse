using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// find_objects command - Search scene objects
/// </summary>
public class FindObjectsCommand : UnityCommandBase
{
    public FindObjectsCommand() : base(
        name: "find_objects",
        alias: "find",
        description: "Search scene objects",
        usage: "find_objects [query] [-r|--regex] [-t|--type=<TypeName>] [-p|--path=<RootPath>] [--id=<InstanceId>] [--include-inactive] [--max-results=N]",
        detailDescription: @"Search scene objects by name and/or component type.

Parameters:
- query: Search keyword (optional if type is specified)
- -r, --regex: Use regex matching for name query (optional, default false)
- -t, --type: Filter by component type name (optional, e.g., 'Rigidbody', 'Camera')
- -p, --path: Search root path (optional, search only under this object)
- --id: Search root InstanceId (optional, takes priority over path)
- --include-inactive: Include inactive objects (optional, default true)
- --max-results: Maximum results (optional, default 100)

At least one of query or type is required.

Examples:
- find_objects Camera                    # Find all objects with 'Camera' in name
- find_objects Player --max-results=10   # Find up to 10 objects with 'Player' in name
- find_objects -r '^Main.*'              # Regex: find objects starting with 'Main'
- find_objects -t Rigidbody              # Find all objects with Rigidbody component
- find_objects Main -t Camera            # Find objects with 'Main' in name AND Camera component
- find_objects -t Camera -r '.*Main.*'   # Regex + type filter combined
- find_objects Button -p Canvas          # Find Button objects only under Canvas
- find_objects Button --id=12345         # Find Button objects under object with InstanceId 12345",
        validator: args => args.Length > 0,
        action: ExecuteFindObjects)
    {
    }

    private static void ExecuteFindObjects(string[] args)
    {
        string? query = null;
        var useRegex = false;
        string? type = null;
        string? path = null;
        int? instanceId = null;
        var includeInactive = true;
        var maxResults = 100;

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg == "-r" || arg == "--regex")
            {
                useRegex = true;
            }
            else if (arg == "--include-inactive")
            {
                includeInactive = false;
            }
            else if (arg.StartsWith("--max-results="))
            {
                if (int.TryParse(arg.Substring(14), out var maxResultsVal))
                {
                    maxResults = maxResultsVal;
                }
            }
            else if (arg.StartsWith("-t=") || arg.StartsWith("--type="))
            {
                var prefix = arg.StartsWith("-t=") ? 3 : 7;
                type = arg.Substring(prefix);
            }
            else if (arg == "-t" || arg == "--type")
            {
                if (i + 1 < args.Length)
                {
                    type = args[++i];
                }
            }
            else if (arg.StartsWith("-p=") || arg.StartsWith("--path="))
            {
                var prefix = arg.StartsWith("-p=") ? 3 : 7;
                path = arg.Substring(prefix);
            }
            else if (arg == "-p" || arg == "--path")
            {
                if (i + 1 < args.Length)
                {
                    path = args[++i];
                }
            }
            else if (arg.StartsWith("--id="))
            {
                if (int.TryParse(arg.Substring(5), out var id))
                {
                    instanceId = id;
                }
            }
            else if (!arg.StartsWith("-"))
            {
                // 位置参数：query
                if (query == null)
                {
                    query = arg;
                }
            }
        }

        ExecuteAsync(query, useRegex, type, path, instanceId, includeInactive, maxResults).Wait();
    }

    private static async Task ExecuteAsync(string? query, bool useRegex, string? type, string? path, int? instanceId, bool includeInactive, int maxResults)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new FindParameters
            {
                Query = query ?? "",
                UseRegex = useRegex,
                Type = type,
                Path = path,
                InstanceId = instanceId,
                IncludeInactive = includeInactive,
                MaxResults = maxResults
            };

            var response = await connection.SendCommandAsync("find_objects", parameters);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintFindResults(response, query, type, path, instanceId);
        });
    }

    private static void PrintFindResults(string jsonStr, string? query, string? type, string? path, int? instanceId)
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

                // 构建描述信息
                var descriptions = new List<string>();
                if (!string.IsNullOrEmpty(query))
                {
                    descriptions.Add($"name matching \"{query}\"");
                }
                if (!string.IsNullOrEmpty(type))
                {
                    descriptions.Add($"type \"{type}\"");
                }
                var descStr = descriptions.Count > 0 ? $" with {string.Join(" and ", descriptions)}" : "";

                // 添加搜索范围信息
                string scopeStr = "";
                if (instanceId.HasValue)
                {
                    scopeStr = $" under object (instance_id: {instanceId})";
                }
                else if (!string.IsNullOrEmpty(path))
                {
                    scopeStr = $" under \"{path}\"";
                }

                Console.WriteLine($"Found {count} object(s){descStr}{scopeStr}:");

                if (result.TryGetProperty("results", out var results) &&
                    results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var obj in results.EnumerateArray())
                    {
                        var objPath = GetStringProperty(obj, "path") ?? "?";
                        var active = GetBoolProperty(obj, "active");

                        var status = active ? "" : " [inactive]";
                        Console.WriteLine($"  {objPath}{status}");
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
