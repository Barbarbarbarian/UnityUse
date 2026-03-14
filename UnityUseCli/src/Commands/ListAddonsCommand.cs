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

        Console.WriteLine(response);
        await connection.DisconnectAsync();
    }
}
