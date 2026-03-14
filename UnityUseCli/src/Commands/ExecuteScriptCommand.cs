using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// execute_script command - Execute C# style scripts
/// </summary>
public class ExecuteScriptCommand : UnityCommandBase
{
    public ExecuteScriptCommand() : base(
        name: "execute_script",
        description: "Execute C# style scripts to operate on Unity instance",
        usage: "execute_script <script_path> [--context <path>] [--delete-on-success]",
        validator: args => args.Length >= 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Usage: execute_script <script_path> [--context <path>] [--delete-on-success]");
            Console.WriteLine("Example: execute_script test.ucmd");
            return;
        }

        // 解析参数
        var scriptPath = args[0];
        string? contextPath = null;
        bool deleteOnSuccess = false;

        // 从第二个参数开始解析
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--context")
            {
                contextPath = args[i + 1];
            }
            else if (args[i] == "--delete-on-success")
            {
                deleteOnSuccess = true;
            }
        }

        // 执行脚本
        ExecuteAsync(scriptPath, contextPath, deleteOnSuccess).Wait();
    }

    private static async Task ExecuteAsync(string scriptPath, string? contextPath, bool deleteOnSuccess)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
        }

        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName);
        if (!result.Success)
        {
            WriteError($"Connection failed: {result.Error}");
            return;
        }

        var parameters = new ExecuteScriptParameters
        {
            ScriptPath = scriptPath,
            ContextObjectPath = contextPath,
            DeleteOnSuccess = deleteOnSuccess
        };

        var response = await connection.SendCommandAsync("execute_script", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        WriteJson(response);
        await connection.DisconnectAsync();
    }
}
