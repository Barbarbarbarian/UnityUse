using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// find_references (xref) command - Find all references to a GameObject
/// </summary>
public class FindReferencesCommand : UnityCommandBase
{
    public FindReferencesCommand() : base(
        name: "find_references",
        alias: "xref",
        description: "Find all scene objects referencing a target GameObject",
        usage: "find_references [target_path] [--id=<InstanceId>] [--max=<MaxResults>]",
        detailDescription: @"Find all scene objects that reference a target GameObject (or its components).

Parameters:
- target_path: Target object path (optional if --id is specified)
- --id: Target InstanceId (optional, takes priority over target_path)
- --max: Maximum results (optional, default 50)

Examples:
- xref Main Camera                        # Find references to Main Camera
- find_references Main Camera --max=20    # Limit to 20 results
- xref --id=12345                         # Find references by InstanceId",
        validator: args => args.Length > 0,
        action: ExecuteFindReferences)
    {
    }

    private static void ExecuteFindReferences(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--id", "--instance_id", "--max", "--max_results"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        // 位置参数支持空格拼接（如 "Main Camera" 不带引号时）
        string? targetPath = positionals.Count > 0 ? string.Join(" ", positionals) : null;
        int? instanceId = null;
        var maxResults = 50;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (idStr != null && int.TryParse(idStr, out var id))
            instanceId = id;

        var maxStr = GetFlag(flags, "--max", "--max_results");
        if (maxStr != null && int.TryParse(maxStr, out var maxVal))
            maxResults = maxVal;

        ExecuteAsync(targetPath, instanceId, maxResults).Wait();
    }

    private static async Task ExecuteAsync(string? targetPath, int? instanceId, int maxResults)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new FindReferencesParameters
            {
                TargetPath = targetPath,
                TargetInstanceId = instanceId,
                MaxResults = maxResults
            };

            var response = await connection.SendCommandAsync("find_references", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintResults(response);
        });
    }

    private static void PrintResults(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;

        if (CheckAndWriteError(jsonStr))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // 提取 result 对象
            JsonElement result;
            if (root.TryGetProperty("result", out result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                // result 存在
            }
            else
            {
                // 没有 result 包装，直接使用 root
                result = root;
            }

            // 输出目标信息
            var targetName = "?";
            var targetPath = "?";
            if (result.TryGetProperty("target", out var target) &&
                target.ValueKind == JsonValueKind.Object)
            {
                targetName = GetStringProperty(target, "name") ?? "?";
                targetPath = GetStringProperty(target, "path") ?? "?";
            }

            Console.WriteLine($"References to {targetName} ({targetPath}):");

            if (result.TryGetProperty("truncated", out var truncated) && truncated.GetBoolean())
            {
                Console.WriteLine("  (results truncated, try --max-results=N to see more)");
            }

            // 输出引用列表
            if (result.TryGetProperty("references", out var refs) &&
                refs.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in refs.EnumerateArray())
                {
                    var sourcePath = "?";
                    if (entry.TryGetProperty("source", out var source) &&
                        source.ValueKind == JsonValueKind.Object)
                    {
                        sourcePath = GetStringProperty(source, "path") ?? "?";
                    }

                    var component = GetStringProperty(entry, "component") ?? "?";
                    var property = GetStringProperty(entry, "property") ?? "?";
                    var matchedType = GetStringProperty(entry, "matched_type") ?? "?";

                    Console.WriteLine($"  {component} on {sourcePath}");
                    Console.WriteLine($"    → {property} ({matchedType})");
                }
            }

            // 输出总数
            var count = result.TryGetProperty("count", out var countElem) ? countElem.GetInt32() : 0;
            Console.WriteLine();
            Console.WriteLine($"Found {count} reference(s).");
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }
}
