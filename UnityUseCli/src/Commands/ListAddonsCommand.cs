using CyberMaestro.CommandInterpreter.Core;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// list_addons command - List available UCMD addons
/// </summary>
public class ListAddonsCommand : UnityCommandBase
{
    public ListAddonsCommand() : base(
        name: "list_addons",
        description: "List available UCMD addons",
        usage: "list_addons [dir]",
        detailDescription: @"List available UCMD addon scripts.

Parameters:
- dir: Directory to scan (optional, default current directory)

Examples:
- list_addons               # List addons in current directory
- list_addons NovaUnityMcpPackage/Addons  # List addons in specific directory",
        validator: args => args.Length <= 1,
        action: ExecuteListAddons)
    {
    }

    private static void ExecuteListAddons(string[] args)
    {
        var dir = args.Length > 0 ? args[0] : null;

        try
        {
            var addons = AddonLoader.ScanAddons(dir);
            PrintAddons(addons);
        }
        catch (Exception ex)
        {
            WriteError($"Failed to scan addons: {ex.Message}");
        }
    }

    private static void PrintAddons(List<UnityUseCore.Models.AddonInfo> addons)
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

    private static void PrintAddon(UnityUseCore.Models.AddonInfo addon)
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
