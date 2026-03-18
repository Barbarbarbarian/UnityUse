using UnityUse.Cli.Services;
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
            pipeName = pipes[0].Name;
            Console.WriteLine($"Auto-pairing with: {pipes[0].ProjectName}");
        }

        // Connect to verify
        var result = await connection.ConnectAsync(pipeName);

        if (result.Success)
        {
            // Save configuration
            ConfigManager.SaveConnection(pipeName);
            Console.WriteLine($"Paired with Unity project: {result.ProjectName}");
            if (!string.IsNullOrEmpty(result.UnityVersion))
            {
                Console.WriteLine($"Unity version: {result.UnityVersion}");
            }
            if (!string.IsNullOrEmpty(result.RenderPipeline))
            {
                Console.WriteLine($"Render pipeline: {result.RenderPipeline}");
            }
            if (!string.IsNullOrEmpty(result.CurrentScene))
            {
                Console.WriteLine($"Current scene: {result.CurrentScene}");
            }
            if (result.IsPlaying)
            {
                Console.WriteLine($"Play mode: Playing");
            }
        }
        else
        {
            Console.WriteLine($"Pairing failed: {result.Error}");
        }
    }
}
