using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// list_addons command - List available UCMD addons
/// </summary>
public class ListAddonsCommand : UnityCommandBase
{
    public ListAddonsCommand() : base(
        name: "list_addons",
        alias: "addons",
        description: "List available UCMD addons",
        usage: "list_addons [dir] [--query <keyword>]",
        detailDescription: @"List available UCMD addon scripts.

Parameters:
- dir: Directory to scan (optional positional, default current directory)
- --query / -q: Filter by name/description/category (case-insensitive, optional)

Examples:
- list_addons               # List addons in current directory
- list_addons NovaUnityMcpPackage/Addons  # List addons in specific directory
- list_addons --query create           # Filter addons matching 'create'",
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
        var flags = ParseFlags(args, knownFlags, new HashSet<string>(), out var positionals);
        if (flags == null) return;

        var dir = positionals.Count > 0 ? positionals[0] : null;
        var query = GetFlag(flags, "--query", "-q");

        try
        {
            var addons = AddonLoader.ScanAddons(dir, recursive: true, query: query);
            PrintAddons(addons);
        }
        catch (Exception ex)
        {
            WriteError($"Failed to scan addons: {ex.Message}");
        }
    }

    private static void PrintAddons(List<UnityUse.Core.Models.AddonInfo> addons)
    {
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

    private static void PrintAddon(UnityUse.Core.Models.AddonInfo addon)
    {
        Console.WriteLine($"  {addon.Name}");
        if (!string.IsNullOrEmpty(addon.Description))
        {
            Console.WriteLine($"    {addon.Description}");
        }
        if (!string.IsNullOrEmpty(addon.Category))
        {
            Console.WriteLine($"    Category: {addon.Category}");
        }
        Console.WriteLine($"    Path: {addon.Path}");

        if (addon.Parameters != null && addon.Parameters.Count > 0)
        {
            var paramStrs = addon.Parameters.Select(p =>
            {
                var str = $"{p.Name}: {p.Type}";
                if (!string.IsNullOrEmpty(p.DefaultValue))
                {
                    str += $" = {p.DefaultValue}";
                }
                return str;
            });
            Console.WriteLine($"    Parameters: {string.Join(", ", paramStrs)}");
        }

        Console.WriteLine();
    }
}
