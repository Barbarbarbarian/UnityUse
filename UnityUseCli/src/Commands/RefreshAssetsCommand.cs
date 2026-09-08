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

Asynchronous: returns immediately while the refresh runs on the next editor frame.
The response includes a 'timestamp' (ISO 8601) taken at return time, which is
strictly earlier than the moment the actual AssetDatabase.Refresh() begins.

After waiting for compilation to finish, pass this timestamp to 'get_logs --since'
to precisely scope the logs produced by this refresh (compilation errors, etc.).",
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
                WriteError("No response from Unity", "connection");
                return;
            }

            try
            {
                if (EmitRawJsonIfEnabled(response)) return;
                if (ProcessResponse(response)) return;

                using var doc = JsonDocument.Parse(response);
                var root = doc.RootElement;

                if (root.TryGetProperty("result", out var result) &&
                    result.ValueKind == JsonValueKind.Object)
                {
                    var message = result.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString()
                        : "Refreshing in progress, that may take a while.";
                    Console.WriteLine(message);

                    // 打印 timestamp，提示用户可作为 get_logs --since 的切分起点
                    if (result.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String)
                    {
                        Console.WriteLine($"timestamp: {ts.GetString()}");
                        Console.WriteLine("(pass to: get_logs --since <timestamp> to scope logs after this refresh)");
                    }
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
