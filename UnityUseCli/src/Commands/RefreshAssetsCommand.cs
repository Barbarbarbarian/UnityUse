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

The response also carries 'script_compile' — a server-side verdict comparing each
script assembly's newest source mtime against its compiled dll mtime
(state: up_to_date | stale | never | failed, plus a human-readable 'note').
Read it instead of comparing remembered wall-clock times: the check is mtime-based,
so a content-identical edit (e.g. git checkout) can report stale while nothing
needs recompiling. After waiting for compilation to finish, pass the timestamp to
'get_logs --since' to precisely scope the logs produced by this refresh
(compilation errors, etc.).",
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

                    // 编译裁决（2026-10-31 误判事故）：note 是服务端关系式判定的事实陈述，
                    // agent 不应再手搓墙钟阈值对比
                    if (result.TryGetProperty("script_compile", out var sc) && sc.ValueKind == JsonValueKind.Object)
                    {
                        var state = sc.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String
                            ? st.GetString() : null;
                        var note = sc.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String
                            ? n.GetString() : null;
                        if (state != null)
                            Console.WriteLine($"script_compile: {state}");
                        if (!string.IsNullOrEmpty(note))
                            Console.WriteLine(note);
                    }

                    // 打印 timestamp，提示用户可作为 get_logs --since 的切分起点
                    if (result.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String)
                    {
                        Console.WriteLine($"timestamp: {ts.GetString()}");
                        Console.WriteLine("(freshness verdict: script_compile above — server-side source-vs-dll mtime check; never use remembered wall-clock times as thresholds)");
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
