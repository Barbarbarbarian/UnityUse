using UnityUse.Cli.CliFramework;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// scan command - Scan for available Unity editor connections
/// </summary>
public class ScanCommand : UnityCommandBase
{
    public ScanCommand() : base(
        name: "scan",
        description: "Scan for available Unity editor connections",
        usage: "scan [query] [--include-lan]",
        detailDescription: @"Scan for available Unity editor connections (local named pipes by default).

Parameters:
- query: Search keyword to filter instances (optional)
- include-lan: also probe the LAN for remote Players (boolean, =true/=false/=1/=0).
  Both ends must opt in: the Player needs UnityUseRuntimeServer's Enable Lan Discovery
  checked (off by default). Without the flag scan never touches the network.

Examples:
- scan                    # Local Unity instances (named pipes only, no network)
- scan MyGameProject      # Filter instances containing 'MyGameProject'
- scan --include-lan      # Local + LAN Players (UDP probe; Player must enable discovery)",
        validator: args => true,
        action: ExecuteScan)
    {
    }

    private static void ExecuteScan(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        var query = positionals.Count > 0 ? positionals[0] : null;
        var includeLan = GetBoolFlag(flags, "--include-lan");
        ExecuteAsync(query, includeLan).Wait();
    }

    private static Task ExecuteAsync(string? query, bool includeLan)
    {
        using var connection = new ConnectionManager();
        var pipes = connection.ScanPipes(query, includeLan: includeLan);

        // JSON 模式：结构化实例列表（空数组 = 没有实例，不是错误）
        if (CliOptions.JsonMode)
        {
            WriteJson(pipes.Select(p => new
            {
                name = p.Name,
                project = p.ProjectName,
                is_remote = p.IsRemote,
                host = p.Host,
                port = p.Port
            }).ToList());
            return Task.CompletedTask;
        }

        if (pipes.Count == 0)
        {
            Console.WriteLine("No Unity instances found. Make sure Unity Editor is running.");
            return Task.CompletedTask;
        }

        Console.WriteLine($"Found {pipes.Count} Unity instance(s):");
        for (int i = 0; i < pipes.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {pipes[i].Name} ({pipes[i].ProjectName})");
        }
        return Task.CompletedTask;
    }
}
