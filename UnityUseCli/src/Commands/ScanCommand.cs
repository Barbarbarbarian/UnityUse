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
        usage: "scan [query] [--include-lan] [--verbose]",
        detailDescription: @"Scan for available Unity editor connections (local named pipes by default).
Each instance is pinged (parallel, ~3s budget) so the listing carries liveness and
project metadata: project_path / unity_version / is_editor / responding. Dead socket
files from crashed editors show up as [not responding] instead of looking alive.
Instances are identified by project_path — the underlying pipe name is an internal
implementation detail (path-derived hash) and is only shown with --verbose (diagnostics).

Parameters:
- query: Filter instances by project name, project path, or pipe name substring (optional)
- include-lan: also probe the LAN for remote Players (boolean, =true/=false/=1/=0).
  Both ends must opt in: the Player needs UnityUseRuntimeServer's Enable Lan Discovery
  checked (off by default). Without the flag scan never touches the network.
- verbose: include the internal pipe name in the output (diagnostics escape hatch)

Examples:
- scan                    # Local Unity instances with project paths
- scan MyGameProject      # Filter by project name / path substring
- scan --include-lan      # Local + LAN Players (UDP probe; Player must enable discovery)
- scan --verbose          # Also show internal pipe names (diagnostics)",
        validator: args => true,
        action: ExecuteScan)
    {
    }

    private static void ExecuteScan(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan", "--verbose"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan", "--verbose"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        var query = positionals.Count > 0 ? positionals[0] : null;
        var includeLan = GetBoolFlag(flags, "--include-lan");
        var verbose = GetBoolFlag(flags, "--verbose");
        ExecuteAsync(query, includeLan, verbose).Wait();
    }

    private static async Task ExecuteAsync(string? query, bool includeLan, bool verbose)
    {
        using var connection = new ConnectionManager();
        // 富化扫描：逐实例 ping 回填 project_path / unity_version / responding（2026-10-27 路径寻址）
        var pipes = await connection.ScanPipesEnrichedAsync(query, includeLan: includeLan);

        // JSON 模式：结构化实例列表（空数组 = 没有实例，不是错误）。
        // 管道名是内部实现细节（路径哈希派生）——默认不出现在输出里，--verbose 诊断用才回。
        // 双分支投影而非 name=null：CLI JSON 不忽略 null 字段，缺席比 null 键干净
        if (CliOptions.JsonMode)
        {
            if (verbose)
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
            else
                WriteJson(pipes.Select(p => new
                {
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
            Console.WriteLine($"  {i + 1}. {p.ProjectName}" +
                              (verbose ? $"  [{p.Name}]" : "") +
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
