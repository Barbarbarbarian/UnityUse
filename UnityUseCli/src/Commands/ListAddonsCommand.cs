using System.Text.Json;
using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// list_addons 命令 - 列出可用的 MCP 插件
/// </summary>
public class ListAddonsCommand : UnityCommandBase
{
    public ListAddonsCommand() : base(
        name: "list_addons",
        description: "列出可用的 MCP 插件",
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
            WriteError("未配置 Unity 连接。请先运行 connect 卌令");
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
            WriteError("未收到 Unity 噭应");
            return;
        }

        Console.WriteLine(response);
        await connection.DisconnectAsync();
    }
}
