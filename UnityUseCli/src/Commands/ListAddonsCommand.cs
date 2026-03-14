using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// list_addons command - List available MCP addons
/// </summary>
public class ListAddonsCommand : UnityCommandBase
{
    public ListAddonsCommand() : base(
        name: "list_addons",
        description: "List available UCMD addons",
        usage: "list_addons [dir]",
        validator: args => args.Length <= 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        var dir = args.Length > 0 ? args[0] : null;
        ExecuteAsync(dir).Wait();
    }

    private static async Task ExecuteAsync(string? dir)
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

        var parameters = new Dictionary<string, object?>
        {
            ["dir"] = dir
        };

        var response = await connection.SendCommandAsync("list_addons", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        PrintAddons(response);
        await connection.DisconnectAsync();
    }

    private static void PrintAddons(string jsonStr)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // Check for error at root level
            if (root.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorObj) &&
                    errorObj.ValueKind == JsonValueKind.Object)
                {
                    var message = GetStringProperty(errorObj, "message") ?? "Unknown error";
                    WriteError(message);
                    return;
                }
            }

            if (root.TryGetProperty("result", out var result))
            {
                if (result.ValueKind == JsonValueKind.Array)
                {
                    var addonList = result.EnumerateArray().ToList();
                    if (addonList.Count == 0)
                    {
                        Console.WriteLine("No addons found.");
                        return;
                    }

                    Console.WriteLine($"Available addons ({addonList.Count}):");
                    Console.WriteLine();

                    foreach (var addon in addonList)
                    {
                        PrintAddon(addon);
                    }
                }
                else if (result.ValueKind == JsonValueKind.Object)
                {
                    // Check for addons array inside object
                    if (result.TryGetProperty("addons", out var addons) &&
                        addons.ValueKind == JsonValueKind.Array)
                    {
                        var addonList = addons.EnumerateArray().ToList();
                        if (addonList.Count == 0)
                        {
                            Console.WriteLine("No addons found.");
                            return;
                        }

                        Console.WriteLine($"Available addons ({addonList.Count}):");
                        Console.WriteLine();

                        foreach (var addon in addonList)
                        {
                            PrintAddon(addon);
                        }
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

    private static void PrintAddon(JsonElement addon)
    {
        var name = GetStringProperty(addon, "name") ?? GetStringProperty(addon, "Name") ?? "?";
        var path = GetStringProperty(addon, "path") ?? GetStringProperty(addon, "Path") ?? "";
        var description = GetStringProperty(addon, "description") ?? GetStringProperty(addon, "Description") ?? "";

        Console.WriteLine($"  {name}");
        if (!string.IsNullOrEmpty(description))
        {
            Console.WriteLine($"    {description}");
        }
        if (!string.IsNullOrEmpty(path))
        {
            Console.WriteLine($"    Path: {path}");
        }
        Console.WriteLine();
    }

    private static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }
}
