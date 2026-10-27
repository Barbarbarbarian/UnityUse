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
Each instance is pinged (parallel, ~3s budget) so the listing carries liveness and
project metadata: project_path / unity_version / is_editor / responding. Dead socket
files from crashed editors show up as [not responding] instead of looking alive.

Parameters:
- query: Filter instances by pipe name OR project path substring (optional)
- include-lan: also probe the LAN for remote Players (boolean, =true/=false/=1/=0).
  Both ends must opt in: the Player needs UnityUseRuntimeServer's Enable Lan Discovery
  checked (off by default). Without the flag scan never touches the network.

Examples:
- scan                    # Local Unity instances with project paths
- scan MyGameProject      # Filter by pipe name or project path substring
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

    private static async Task ExecuteAsync(string? query, bool includeLan)
    {
        using var connection = new ConnectionManager();
        // 富化扫描：逐实例 ping 回填 project_path / unity_version / responding（2026-10-27 路径寻址）
        var pipes = await connection.ScanPipesEnrichedAsync(query, includeLan: includeLan);

        // JSON 模式：结构化实例列表（空数组 = 没有实例，不是错误）
        if (CliOptions.JsonMode)
        {
            WriteJson(pipes.Select(p => new
            {
                name = p.Name,
                project = p.ProjectName,
                project_path = p.ProjectPath,
                unity_version = p.UnityVersion,
                is_editor = p.IsEditor,
                responding = p.Responding,
                is_remote = p.IsRemote,
                host = p.Host,
                port = p.Port
            }).ToList());
            return;
        }

        if (pipes.Count == 0)
        {
            Console.WriteLine("No Unity instances found. Make sure Unity Editor is running.");
            return;
        }

        Console.WriteLine($"Found {pipes.Count} Unity instance(s):");
        for (int i = 0; i < pipes.Count; i++)
        {
            var p = pipes[i];
            Console.WriteLine($"  {i + 1}. {p.ProjectName}  [{p.Name}]" +
                              (p.IsRemote ? $" ({p.Host}:{p.Port})" : "") +
                              (p.Responding == false ? "  [not responding]" : ""));
            if (p.ProjectPath != null)
            {
                var meta = p.ProjectPath;
                if (p.UnityVersion != null) meta += $"  Unity {p.UnityVersion}";
                if (p.IsEditor == false) meta += "  [Runtime Player]";
                Console.WriteLine($"     {meta}");
            }
        }
    }
}
