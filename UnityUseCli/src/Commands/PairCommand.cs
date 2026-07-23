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
        usage: "pair [pipe_name]",
        detailDescription: @"Pair with a Unity Editor instance via named pipe.

Parameters:
- pipe_name: Optional. The pipe name to pair with (e.g. 'UnityTest', 'MyGame').
  If not specified, scans for available instances:
  - 0 found: Shows 'not found' message
  - 1 found: Auto-pairs with the only instance
  - Multiple found: Lists all instances (use 'pair <pipe_name>' to select)

Examples:
  pair                 - Auto-pair or list available instances
  pair UnityTest       - Pair with UnityTest instance
  pair MyGame          - Pair with MyGame instance",
        validator: args => args.Length <= 1,
        action: ExecutePair)
    { }

    private static void ExecutePair(string[] args)
    {
        var pipeName = args.Length > 0 ? args[0] : null;
        ExecuteAsync(pipeName).Wait();
    }

    /// <summary>
    /// 打印连接信息 + 项目 addon 摘要（与 MCP pair 返回内容一致）。
    /// 仅 Editor 连接（IsEditor）才扫描 addon；Runtime Player 跳过。
    /// </summary>
    private static void PrintConnectionInfo(ConnectResult result)
    {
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

        // addon 摘要：提示 agent/用户可复用的脚本（与 MCP pair 返回的 Addons 内容一致）
        if (result.IsEditor && !string.IsNullOrEmpty(result.ProjectPath))
        {
            try
            {
                var addons = AddonLoader.ScanAddonsBrief(result.ProjectPath);
                if (addons.Count > 0)
                {
                    Console.WriteLine($"\nAddons ({addons.Count}): prefer reusing these via execute_script before writing a new script.");
                    foreach (var a in addons)
                    {
                        var cat = !string.IsNullOrEmpty(a.Category) ? $"[{a.Category}] " : "";
                        var desc = !string.IsNullOrEmpty(a.Description) ? $" - {a.Description}" : "";
                        Console.WriteLine($"  {cat}{a.Name}{desc}");
                    }
                    Console.WriteLine("(run 'list_addons' for parameters and paths)");
                }
            }
            catch
            {
                // 扫描失败不影响 pair 主流程
            }
        }
    }

    private static async Task ExecuteAsync(string? pipeName)
    {
        using var connection = new ConnectionManager();

        // Auto-scan if no pipe name specified
        if (string.IsNullOrEmpty(pipeName))
        {
            var pipes = connection.ScanPipes(null).ToList();

            if (pipes.Count == 0)
            {
                Console.WriteLine("No Unity instances found. Make sure Unity Editor is running.");
                return;
            }

            if (pipes.Count > 1)
            {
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
            Console.WriteLine($"Auto-pairing with: {pipe.ProjectName}" + (pipe.IsRemote ? $" ({pipe.Host}:{pipe.Port})" : ""));

            // Remote TCP instance: use ConnectTcpAsync
            if (pipe.IsRemote)
            {
                var tcpResult = await connection.ConnectTcpAsync(pipe.Host!, pipe.Port!.Value);
                if (tcpResult.Success)
                {
                    ConfigManager.SaveConnection($"{pipe.Host}:{pipe.Port}");
                    PrintConnectionInfo(tcpResult);
                    return;
                }
                Console.WriteLine($"Pairing failed: {tcpResult.Error}");
                return;
            }
        }

        // Check if pipeName is host:port format (TCP)
        if (pipeName != null && pipeName.Contains(":"))
        {
            var parts = pipeName.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[1], out var port))
            {
                var tcpResult = await connection.ConnectTcpAsync(parts[0], port);
                if (tcpResult.Success)
                {
                    ConfigManager.SaveConnection(pipeName);
                    PrintConnectionInfo(tcpResult);
                    return;
                }
                Console.WriteLine($"Pairing failed: {tcpResult.Error}");
                return;
            }
        }

        // NamedPipe connection

        // Connect to verify
        var result = await connection.ConnectAsync(pipeName);

        if (result.Success)
        {
            // Save configuration
            ConfigManager.SaveConnection(pipeName);
            PrintConnectionInfo(result);
        }
        else
        {
            Console.WriteLine($"Pairing failed: {result.Error}");
        }
    }
}
