using System.Linq;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Services;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// pair command - Pair with Unity Editor and save configuration
/// </summary>
public class PairCommand : UnityCommandBase
{
    public PairCommand() : base(
        name: "pair",
        description: "Pair with Unity Editor",
        usage: "pair [pipe_name] [--include-lan]",
        detailDescription: @"Pair with a Unity Editor instance via named pipe.

Parameters:
- pipe_name: Optional. The pipe name to pair with (e.g. 'UnityTest', 'MyGame');
  remote Players use 'host:port'. If not specified, scans for available instances:
  - 0 found: Shows 'not found' message
  - 1 found: Auto-pairs with the only instance
  - Multiple found: Lists all instances (use 'pair <pipe_name>' to select)
- include-lan: include LAN Players in the auto-scan (boolean, =true/=false/=1/=0).
  Both ends must opt in: the Player needs UnityUseRuntimeServer's Enable Lan Discovery
  checked (off by default). Without the flag the auto-scan is local-pipes-only.
- token: pairing token for a token-protected remote Player (the token set on its
  UnityUseRuntimeServer component). Stored in .unityuse/connection; only a one-time
  proof ever goes on the wire (challenge-response, plaintext never transmitted).

The .unityuse config dir follows the process CWD: when pair CREATES it, a note with
the full directory path is printed (stderr in --json mode) - verify that path is your
intended working root, and keep .unityuse/ out of version control (.gitignore).

Examples:
  pair                 - Auto-pair or list available instances (local pipes only)
  pair UnityTest       - Pair with UnityTest instance
  pair 192.168.1.50:62211 - Pair with a remote Player directly (no discovery needed)
  pair --include-lan   - Auto-pair across local + LAN Players (UDP probe)",
        validator: args => true,
        action: ExecutePair)
    { }

    private static void ExecutePair(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan",
            "--token"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        var pipeName = positionals.Count > 0 ? positionals[0] : null;
        var includeLan = GetBoolFlag(flags, "--include-lan");
        var token = GetFlag(flags, "--token");
        ExecuteAsync(pipeName, includeLan, token).Wait();
    }

    /// <summary>
    /// 打印连接信息 + 项目 addon 摘要（与 MCP pair 返回内容一致）。
    /// addon 列表由 Unity 端在 ping(include_addons=true) 响应中附带；Runtime Player 无 addon。
    /// </summary>
    private static void PrintConnectionInfo(ConnectResult result)
    {
        // --json 模式:标准信封(与所有 Unity 命令一致,此前 pair 把人类文本打进 stdout
        // 破坏"stdout 恒为单个可解析 JSON"契约——pair/scan 绕过 JSON 管线是审计遗留 P1)
        if (CliOptions.JsonMode)
        {
            WriteJson(new
            {
                id = (string?)null,
                success = true,
                result
            });
            return;
        }

        Console.WriteLine(result.IsEditor
            ? $"Paired with Unity project: {result.ProjectName}"
            : $"Paired with remote Player: {result.ProjectName}");
        if (!string.IsNullOrEmpty(result.UnityVersion))
            Console.WriteLine($"Unity version: {result.UnityVersion}");
        if (!string.IsNullOrEmpty(result.RenderPipeline))
            Console.WriteLine($"Render pipeline: {result.RenderPipeline}");
        if (!string.IsNullOrEmpty(result.CurrentScene))
            Console.WriteLine($"Current scene: {result.CurrentScene}");
        if (result.IsPlaying)
            Console.WriteLine("Play mode: Playing");
        // runInBackground=false 时编辑器失焦即暂停播放循环——后台采样/自动化前必须知道
        // （可用 execute_script 设 Application.runInBackground = true 开启）
        if (!result.RunInBackground)
            Console.WriteLine("Run in background: DISABLED - play mode pauses when the editor window loses focus");
        // Interaction Mode 非 no_throttling 时编辑器失焦被节流，后台命令显著变慢
        // （人工路径：Tools/NovaUnityUse/Control Panel 的"允许后台运行"开关一并解决两项）
        if (result.IsEditor && !string.IsNullOrEmpty(result.EditorInteractionMode) &&
            result.EditorInteractionMode != "no_throttling")
            Console.WriteLine($"Editor interaction mode: {result.EditorInteractionMode} (background-throttled) - " +
                              "unfocused editor processes commands slowly; enable 'Allow background run' in Tools/NovaUnityUse/Control Panel");
        // 包导入形态:junction/符号链接 = 实时联动源码仓库(变更扫描偶发漏文件,源码改动需强制重导入验证)
        if (result.IsEditor && result.PackageIsLink == true)
            Console.WriteLine($"Package import: {result.PackagePath} (junction/symlink - live-linked to the source repo; " +
                              "source edits need a forced reimport to be picked up reliably)");
        else if (result.IsEditor && result.PackageIsLink == false && !string.IsNullOrEmpty(result.PackagePath))
            Console.WriteLine($"Package import: {result.PackagePath} (regular copy - source repo edits do NOT reach this editor)");

        // addon 摘要：由 Unity 端扫描 Assets/+Packages/ 返回（与 MCP pair 返回的 Addons 内容一致）
        if (result.Addons != null && result.Addons.Count > 0)
        {
            Console.WriteLine($"\nAddons ({result.Addons.Count}): prefer reusing these via execute_script before writing a new script.");
            foreach (var a in result.Addons)
            {
                var cat = !string.IsNullOrEmpty(a.Category) ? $"[{a.Category}] " : "";
                var desc = !string.IsNullOrEmpty(a.Description) ? $" - {a.Description}" : "";
                Console.WriteLine($"  {cat}{a.Name}{desc}");
            }
            Console.WriteLine("(run 'list_addons' for parameters and paths)");
        }
    }

    private static async Task ExecuteAsync(string? pipeName, bool includeLan, string? token)
    {
        using var connection = new ConnectionManager();

        // Auto-scan if no pipe name specified (local pipes by default; --include-lan adds the UDP probe)
        if (string.IsNullOrEmpty(pipeName))
        {
            var pipes = connection.ScanPipes(null, includeLan: includeLan);

            if (pipes.Count == 0)
            {
                WriteError("No Unity instances found. Make sure Unity Editor is running.");
                return;
            }

            if (pipes.Count > 1)
            {
                // 多实例是"需要用户选择"的失败形态:JSON 模式走信封 + exit 1,
                // 普通模式列实例清单(此前两种模式都是纯文本 + exit 0)
                if (CliOptions.JsonMode)
                {
                    WriteError($"Multiple Unity instances found ({pipes.Count}): " +
                                string.Join(", ", pipes.Select(p => p.Name)) + ". Specify one: pair <pipe_name>",
                        "cli");
                    return;
                }
                Console.WriteLine("Multiple Unity instances found:");
                for (int i = 0; i < pipes.Count; i++)
                {
                    Console.WriteLine($"  {i + 1}. {pipes[i].Name} ({pipes[i].ProjectName})");
                }

                Console.WriteLine("Use 'pair <pipe_name>' to specify an instance.");
                return;
            }

            // Auto-pair to the only instance
            var pipe = pipes[0];
            pipeName = pipe.Name;
            Console.Error.WriteLine($"Auto-pairing with: {pipe.ProjectName}" + (pipe.IsRemote ? $" ({pipe.Host}:{pipe.Port})" : ""));

            // Remote TCP instance: use ConnectTcpAsync
            if (pipe.IsRemote)
            {
                var tcpResult = await connection.ConnectTcpAsync(pipe.Host!, pipe.Port!.Value, includeAddons: true, token: token);
                if (tcpResult.Success)
                {
                    ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                    {
                        Name = $"{pipe.Host}:{pipe.Port}", Host = pipe.Host, Port = pipe.Port, Token = token
                    }));
                    PrintConnectionInfo(tcpResult);
                    return;
                }
                WriteError($"Pairing failed: {tcpResult.Error}");
                return;
            }
        }

        // Check if pipeName is host:port format (TCP)
        if (pipeName != null && pipeName.Contains(":"))
        {
            var parts = pipeName.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[1], out var port))
            {
                var tcpResult = await connection.ConnectTcpAsync(parts[0], port, includeAddons: true, token: token);
                if (tcpResult.Success)
                {
                    ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                    {
                        Name = pipeName, Token = token
                    }));
                    PrintConnectionInfo(tcpResult);
                    return;
                }
                WriteError($"Pairing failed: {tcpResult.Error}");
                return;
            }
        }

        // NamedPipe connection

        // Connect to verify
        var result = await connection.ConnectAsync(pipeName, includeAddons: true);

        if (result.Success)
        {
            // Save configuration
            ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
            {
                Name = pipeName, Token = token
            }));
            PrintConnectionInfo(result);
        }
        else
        {
            WriteError($"Pairing failed: {result.Error}");
        }
    }
}
