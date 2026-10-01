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
    /// addon 列表由 Unity 端在 ping(include_addons=true) 响应中附带；Runtime Player 无 addon。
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

    private static async Task ExecuteAsync(string? pipeName)
    {
        using var connection = new ConnectionManager();

        // Auto-scan if no pipe name specified
        if (string.IsNullOrEmpty(pipeName))
        {
            var pipes = connection.ScanPipes(null);

            if (pipes.Count == 0)
            {
                WriteError("No Unity instances found. Make sure Unity Editor is running.");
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
            Console.Error.WriteLine($"Auto-pairing with: {pipe.ProjectName}" + (pipe.IsRemote ? $" ({pipe.Host}:{pipe.Port})" : ""));

            // Remote TCP instance: use ConnectTcpAsync
            if (pipe.IsRemote)
            {
                var tcpResult = await connection.ConnectTcpAsync(pipe.Host!, pipe.Port!.Value, includeAddons: true);
                if (tcpResult.Success)
                {
                    ConfigManager.SaveConnection($"{pipe.Host}:{pipe.Port}");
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
                var tcpResult = await connection.ConnectTcpAsync(parts[0], port, includeAddons: true);
                if (tcpResult.Success)
                {
                    ConfigManager.SaveConnection(pipeName);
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
            ConfigManager.SaveConnection(pipeName);
            PrintConnectionInfo(result);
        }
        else
        {
            WriteError($"Pairing failed: {result.Error}");
        }
    }
}
