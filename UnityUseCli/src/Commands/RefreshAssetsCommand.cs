using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// refresh_assets command - Force Unity to refresh asset database
/// </summary>
public class RefreshAssetsCommand : UnityCommandBase
{
    public RefreshAssetsCommand() : base(
        name: "refresh_assets",
        alias: "refresh",
        description: "Force Unity to refresh asset database (triggers script compilation)",
        usage: "refresh_assets",
        detailDescription: @"Force Unity to refresh the asset database, which triggers script compilation.

Use before 'get_logs --level error' to ensure compilation errors from recently modified scripts are captured.

Returns whether Unity is currently compiling, so you know whether to wait before checking logs.",
        validator: _ => true,
        action: ExecuteRefreshAssets)
    {
    }

    private static void ExecuteRefreshAssets(string[] _)
    {
        ExecuteAsync().Wait();
    }

    private static async Task ExecuteAsync()
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("refresh_assets", null);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(response);
                var root = doc.RootElement;

                if (root.TryGetProperty("result", out var result) &&
                    result.ValueKind == JsonValueKind.Object)
                {
                    var message = result.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString()
                        : "Refreshing in progress, that may take a while.";
                    Console.WriteLine(message);
                }
                else
                {
                    Console.WriteLine(response);
                }
            }
            catch
            {
                Console.WriteLine(response);
            }
        });
    }
}
