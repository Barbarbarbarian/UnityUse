using CyberMaestro.CommandInterpreter.Core;
using CyberMaestro.UnityUseCli.Services;
using UnityUseCore.Models;
using UnityUseCore.Services;

namespace CyberMaestro.UnityUseCli.Commands;

/// <summary>
/// get_object command - Get detailed info for a scene object
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        description: "Get detailed info for a scene object",
        usage: "get_object <path>",
        validator: args => args.Length == 1,
        action: Execute)
    {
    }

    private static void Execute(string[] args)
    {
        ExecuteAsync(args[0]).Wait();
    }

    private static async Task ExecuteAsync(string path)
    {
        var pipeName = ConfigManager.LoadConnection();
        if (string.IsNullOrEmpty(pipeName))
        {
            WriteError("Unity connection not configured. Run 'connect' command first.");
            Environment.Exit(3);
            return;
        }

        using var connection = new ConnectionManager();
        await connection.ConnectAsync(pipeName);

        var parameters = new CatParameters { Path = path };
        var response = await connection.SendCommandAsync("get_object", parameters);
        if (response == null)
        {
            WriteError("No response from Unity");
            return;
        }

        WriteJson(response);
        await connection.DisconnectAsync();
    }
}
