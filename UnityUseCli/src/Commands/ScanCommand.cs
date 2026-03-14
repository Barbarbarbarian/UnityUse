using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// scan command - Scan for available Unity editor connections
/// </summary>
public class ScanCommand : UnityCommandBase
{
    public ScanCommand() : base(
        name: "scan",
        description: "Scan for available Unity editor connections",
        usage: "scan [query]",
        detailDescription: @"Scan for available Unity editor connections.

Parameters:
- query: Search keyword to filter instances (optional)

Examples:
- scan                    # List all Unity instances
- scan MyGameProject      # Filter instances containing 'MyGameProject'",
        validator: args => args.Length <= 1,
        action: ExecuteScan)
    {
    }

    private static void ExecuteScan(string[] args)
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
            Console.WriteLine("No Unity instances found. Make sure Unity Editor is running.");
            return;
        }

        Console.WriteLine($"Found {pipes.Count} Unity instance(s):");
        for (int i = 0; i < pipes.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {pipes[i].Name} ({pipes[i].ProjectName})");
        }
    }
}