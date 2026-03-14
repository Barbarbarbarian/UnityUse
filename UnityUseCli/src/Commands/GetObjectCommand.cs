using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// get_object 命令 - 获取指定场景物体的详细信息
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        description: "获取指定场景物体的详细信息",
        usage: "get_object <path>",
        validator: args => args.Length == 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        ExecuteAsync(args[0]).Wait();
    }

    private static async Task ExecuteAsync(string path)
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

        var parameters = new CatParameters { Path = path };
        var response = await connection.SendCommandAsync("get_object", parameters);
        if (response == null)
        {
            WriteError("未收到 Unity 响应");
            return;
        }

        WriteJson(response);
        await connection.DisconnectAsync();
    }
}
