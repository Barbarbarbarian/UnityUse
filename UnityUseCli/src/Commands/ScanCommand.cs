using CyberMaestro.CommandInterpreter.Core;

namespace CyberMaestro.UnityUseCli.Commands;

public class ScanCommand : Command
{
    public ScanCommand() : base(
        name: "scan",
        description: "Scan all available Unity instances",
        usage: "scan",
        validator: args => args.Length == 0,
        action: ExecuteScan)
    {
    }

    private static void ExecuteScan(string[] args)
    {
        Console.WriteLine("Scanning for Unity instances...");
        // TODO: 扫描所有 Unity 端侧 Package 创建的可用管道连接
    }
}