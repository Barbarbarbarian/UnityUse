using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// find_objects 命令 - 搜索场景物体
/// </summary>
public class FindObjectsCommand : UnityCommandBase
{
    public FindObjectsCommand() : base(
        name: "find_objects",
        description: "搜索场景物体",
        usage: "find_objects <query> [--include-inactive] [--max-results=N]",
        validator: args => args.Length > 0,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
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
            WriteError("未配置 Unity 连接。请先运行 'connect' 命令");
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
            WriteError("未收到 Unity 响应");
            return;
        }

        WriteJson(response);
        await connection.DisconnectAsync();
    }
}
