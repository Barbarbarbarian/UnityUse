using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// scan 命令 - 扫描可用的 Unity 编辑器连接
/// </summary>
public class ScanCommand : UnityCommandBase
{
    public ScanCommand() : base(
        name: "scan",
        description: "扫描可用的 Unity 编辑器连接",
        usage: "scan [query]",
        validator: args => true,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        var query = args.Length > 0 ? args[0] : null;
        ExecuteAsync(query).Wait();
    }

    private static async Task ExecuteAsync(string? query)
    {
        using var connection = new ConnectionManager();
        var pipes = connection.ScanPipes(query).ToList();

        if (pipes.Count == 0)
        {
            Console.WriteLine("未发现可用的 Unity 实例，请确保 Unity 编辑器已打开");
            return;
        }

        Console.WriteLine($"发现 {pipes.Count} 个 Unity 实例:");
        for (int i = 0; i < pipes.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {pipes[i].Name} ({pipes[i].ProjectName})");
        }
    }
}
