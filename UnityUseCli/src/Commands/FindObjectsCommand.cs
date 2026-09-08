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
Search scope covers all loaded scenes AND the DontDestroyOnLoad scene (play-mode
persistent objects like managers are found; their paths return as
'scene:DontDestroyOnLoad/...' qualified addresses that can be fed back directly).

Parameters:
- query: Search keyword (optional if type is specified)
- -r, --regex: Use regex matching for name query (optional, default false)
- -t, --type: Filter by component type name (optional, e.g., 'Rigidbody', 'Camera')
- -p, --path: Search root path (optional, search only under this object; supports 'scene:<SceneName>/<path>' qualified addresses incl. DontDestroyOnLoad)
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
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "-r", "--regex", "--use_regex",
            "-t", "--type",
            "-p", "--path",
            "--id", "--instance_id",
            "--include-inactive",
            "--max-results", "--max_results"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "-r", "--regex", "--use_regex"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? query = positionals.Count > 0 ? positionals[0] : null;
        var useRegex = GetFlag(flags, "-r", "--regex", "--use_regex") != null;
        var type = GetFlag(flags, "-t", "--type");
        var path = GetFlag(flags, "-p", "--path");
        int? instanceId = null;
        var includeInactive = true;
        var maxResults = 100;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (idStr != null && int.TryParse(idStr, out var id))
            instanceId = id;

        var inclStr = GetFlag(flags, "--include-inactive");
        if (inclStr != null && bool.TryParse(inclStr, out var inclVal))
            includeInactive = inclVal;

        var maxStr = GetFlag(flags, "--max-results", "--max_results");
        if (maxStr != null && int.TryParse(maxStr, out var maxVal))
            maxResults = maxVal;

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
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintFindResults(response, query, type, path, instanceId);
        });
    }

    private static void PrintFindResults(string jsonStr, string? query, string? type, string? path, int? instanceId)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;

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

                if (result.TryGetProperty("truncated", out var truncated) && truncated.GetBoolean())
                {
                    Console.WriteLine($"  (results truncated, try --max-results=N to see more)");
                }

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
