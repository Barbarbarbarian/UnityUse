using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// connect 命令 - 连接到 Unity 编辑器并保存配置
/// </summary>
public class ConnectCommand : UnityCommandBase
{
    public ConnectCommand() : base(
        name: "connect",
        description: "连接到 Unity 编辑器并保存配置",
        usage: "connect [pipe_name]",
        validator: args => args.Length <= 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        var pipeName = args.Length > 0 ? args[0] : null;
        ExecuteAsync(pipeName).Wait();
    }

    private static async Task ExecuteAsync(string? pipeName)
    {
        using var connection = new ConnectionManager();

        // 如果没有指定管道名， 尝试自动扫描
        if (string.IsNullOrEmpty(pipeName))
        {
            var pipes = connection.ScanPipes(null).ToList();

            if (pipes.Count == 0)
            {
                Console.WriteLine("未发现可用的 Unity 实例，请确保 Unity 编辑器已打开");
                return;
            }

            if (pipes.Count > 1)
            {
                Console.WriteLine("发现多个 Unity 实例:");
                for (int i = 0; i < pipes.Count; i++)
                {
                    Console.WriteLine($"  {i + 1}. {pipes[i].Name} ({pipes[i].ProjectName})");
                }

                Console.WriteLine("请使用 'connect <管道名>' 指定实例");
                return;
            }

            // 只有一个，自动使用
            pipeName = pipes[0].Name;
            Console.WriteLine($"自动连接到: {pipes[0].ProjectName}");
        }

        // 连接
        var result = await connection.ConnectAsync(pipeName);

        if (result.Success)
        {
            // 保存配置
            ConfigManager.SaveConnection(pipeName);
            Console.WriteLine($"已连接到 Unity 项目: {result.ProjectName}");
            if (!string.IsNullOrEmpty(result.UnityVersion))
            {
                Console.WriteLine($"Unity 版本: {result.UnityVersion}");
            }
        }
        else
        {
            Console.WriteLine($"连接失败: {result.Error}");
        }
    }
}
