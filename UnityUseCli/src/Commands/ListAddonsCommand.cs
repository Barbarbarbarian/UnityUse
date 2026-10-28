using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// list_addons command - List available UCMD addons (scanned by Unity: Assets/ + Packages/)
/// </summary>
public class ListAddonsCommand : UnityCommandBase
{
    public ListAddonsCommand() : base(
        name: "list_addons",
        alias: "addons",
        description: "List available UCMD addons (scanned by Unity)",
        usage: "list_addons [--query <keyword>]",
        detailDescription: @"List available UCMD addon scripts. Unity recursively scans the project root for .ucmd files
(covering Assets/, Packages/, and custom directories) and parses their metadata
(@name, @description, @category, @param). Temp/, Library/, and test scripts are excluded.

Parameters:
- --query / -q: Filter by name/description/category (case-insensitive, optional)

Examples:
- list_addons                       # List all addons in the project
- list_addons --query create        # Filter addons matching 'create'",
        validator: _ => true,
        action: ExecuteListAddons)
    {
    }

    private static void ExecuteListAddons(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--query", "-q"
        };
        var flags = ParseFlags(args, knownFlags, new HashSet<string>(), out _);
        if (flags == null) return;

        var query = GetFlag(flags, "--query", "-q");

        ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("list_addons", new { query });
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }
            PrintAddons(response);
        }).Wait();
    }

    private static void PrintAddons(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (ProcessResponse(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("addons", out var addonsEl) ||
                addonsEl.ValueKind != JsonValueKind.Array)
            {
                WriteError("Unexpected response format from Unity", "protocol");
                return;
            }

            var addons = addonsEl.EnumerateArray().ToList();
            if (addons.Count == 0)
            {
                Console.WriteLine("No addons found.");
                return;
            }

            Console.WriteLine($"Available addons ({addons.Count}):");
            Console.WriteLine();

            foreach (var addon in addons)
            {
                PrintAddon(addon);
            }
        }
        catch (Exception ex)
        {
            WriteError($"Failed to parse addon list: {ex.Message}", "protocol");
        }
    }

    private static void PrintAddon(JsonElement addon)
    {
        var name = addon.TryGetProperty("name", out var n) ? n.GetString() : "";
        Console.WriteLine($"  {name}");

        if (addon.TryGetProperty("description", out var desc) && !string.IsNullOrEmpty(desc.GetString()))
            Console.WriteLine($"    {desc.GetString()}");

        if (addon.TryGetProperty("category", out var cat) && !string.IsNullOrEmpty(cat.GetString()))
            Console.WriteLine($"    Category: {cat.GetString()}");

        if (addon.TryGetProperty("path", out var p))
            Console.WriteLine($"    Path: {p.GetString()}");

        if (addon.TryGetProperty("parameters", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Array)
        {
            var paramList = paramsEl.EnumerateArray().ToList();
            if (paramList.Count > 0)
            {
                var paramStrs = new List<string>();
                foreach (var param in paramList)
                {
                    var pname = param.TryGetProperty("name", out var pn) ? pn.GetString() : "";
                    var ptype = param.TryGetProperty("type", out var pt) ? pt.GetString() : "";
                    var str = $"{pname}: {ptype}";
                    if (param.TryGetProperty("default_value", out var pdv) && !string.IsNullOrEmpty(pdv.GetString()))
                        str += $" = {pdv.GetString()}";
                    paramStrs.Add(str);
                }
                Console.WriteLine($"    Parameters: {string.Join(", ", paramStrs)}");
            }
        }

        Console.WriteLine();
    }
}
