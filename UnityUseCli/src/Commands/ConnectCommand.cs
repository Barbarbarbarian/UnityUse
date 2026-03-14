using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// connect command - Connect to Unity Editor and save configuration
/// </summary>
public class ConnectCommand : UnityCommandBase
{
    public ConnectCommand() : base(
        name: "connect",
        description: "Connect to Unity Editor",
        usage: "connect [pipe_name]",
        detailDescription: @"Connect to a Unity Editor instance via named pipe.

Parameters:
- pipe_name: Optional. The pipe name to connect to (e.g. 'UnityTest', 'MyGame').
  If not specified, scans for available instances and displays a list.

Examples:
  connect                 - Scan and select Unity instance
  connect UnityTest       - Connect to UnityTest instance
  connect MyGame          - Connect to MyGame instance",
        validator: args => args.Length <= 1,
        action: ExecuteConnect)
    { }

    private static void ExecuteConnect(string[] args)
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

                Console.WriteLine("Use 'connect <pipe_name>' to specify an instance.");
                return;
            }

            // Auto-connect to the only instance
            pipeName = pipes[0].Name;
            Console.WriteLine($"Auto-connecting to: {pipes[0].ProjectName}");
        }

        // Connect
        var result = await connection.ConnectAsync(pipeName);

        if (result.Success)
        {
            // Save configuration
            ConfigManager.SaveConnection(pipeName);
            Console.WriteLine($"Connected to Unity project: {result.ProjectName}");
            if (!string.IsNullOrEmpty(result.UnityVersion))
            {
                Console.WriteLine($"Unity version: {result.UnityVersion}");
            }
        }
        else
        {
            Console.WriteLine($"Connection failed: {result.Error}");
        }
    }
}
