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
        usage: "list_hierarchy [path] [--depth=N] [--include-inactive=true|]",
        validator: args => true,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        string? path = null;
        var depth = 1;
        var includeInactive = true;

        // 解析参数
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

            WriteJson(response);
        }
        finally
        {
            await connection.DisconnectAsync();
        }
    }
}
