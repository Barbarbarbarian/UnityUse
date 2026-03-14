using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// get_logs 命令 - 获取 Unity Console 日志
/// </summary>
public class GetLogsCommand : UnityCommandBase
{
    public GetLogsCommand() : base(
        name: "get_logs",
        description: "获取 Unity Console 日志",
        usage: "get_logs [--count=N] [--level=LEVEL]",
        validator: args => true,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        var count = 50;
        var level = "all";

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--count="))
            {
                if (int.TryParse(arg.Substring(8), out var countVal))
                {
                    count = countVal;
                }
            }
            else if (arg.StartsWith("--level="))
            {
                if (arg.Length >= 8)
                {
                    level = arg.Substring(8);
                }
            }
        }

        ExecuteAsync(count, level).Wait();
    }

    private static async Task ExecuteAsync(int count, string level)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("未配置 Unity 连接。请先运行 'connect' 命令");
            return;
        }

        using var connection = new ConnectionManager();
        await connection.ConnectAsync(pipeName);

        var parameters = new GetLogsParameters
        {
            Count = count,
            Level = level
        };

        var response = await connection.SendCommandAsync("get_logs", parameters);
        if (response == null)
        {
            WriteError("未收到 Unity 噃应");
            return;
        }

        WriteJson(response);
        await connection.DisconnectAsync();
    }
}
