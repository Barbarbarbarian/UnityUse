using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>refresh_assets command - Force Unity to refresh asset database.</summary>
public class RefreshAssetsCommand : UnityCommandBase
{
    public RefreshAssetsCommand() : base(
        name: "refresh_assets",
        alias: "refresh",
        description: "Force Unity to refresh asset database (triggers script compilation)",
        usage: "refresh_assets",
        detailDescription: @"Force Unity to refresh the asset database, which triggers script compilation.

Asynchronous: returns a task_id immediately while refresh runs on later editor frames.
If the editor is in Play mode, refresh first requests exit and waits for EnteredEditMode
before importing/compiling. It does NOT resume Play afterward. The response and final
result disclose play_mode_before/action/after and will_resume=false.

The envelope timestamp is the re-entry anchor. Wait for the unique terminal marker with:
  await_log --filter ""task completed id=<task_id>"" --since <response.timestamp>

The response carries a PRE-REFRESH script_compile verdict (up_to_date | stale | never |
failed | unavailable). It only sees assets already known to the compilation pipeline;
new/deleted files not yet imported are invisible. The task completion carries the
post-import/post-compile verdict and is the final source of truth.",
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
                if (ProcessResponse(response)) return;

                using var doc = JsonDocument.Parse(response);
                var root = doc.RootElement;
                if (!TryReadRefreshResponse(root, out var result, out var taskId, out var message,
                        out var timestamp, out var compile, out var error))
                {
                    WriteError($"Invalid refresh_assets response shape: {error}", "protocol");
                    return;
                }

                // 即使 --json 也先验证形状，不能把迟到的 ping/其他 body 当成功 refresh 透传。
                if (EmitRawJsonIfEnabled(response)) return;

                Console.WriteLine(message);
                Console.WriteLine($"Task: {taskId}");
                var state = compile.GetProperty("state").GetString();
                Console.WriteLine($"script_compile: {state}");
                if (compile.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.String)
                    Console.WriteLine(note.GetString());
                Console.WriteLine($"timestamp: {timestamp}");
                Console.WriteLine($"Wait: UnityUse await_log --filter \"task completed id={taskId}\" --since \"{timestamp}\" --timeout 120");
            }
            catch (JsonException ex)
            {
                WriteError($"Invalid refresh_assets response JSON: {ex.Message}", "protocol");
            }
        });
    }

    private static bool TryReadRefreshResponse(
        JsonElement root,
        out JsonElement result,
        out string taskId,
        out string message,
        out string timestamp,
        out JsonElement compile,
        out string error)
    {
        result = default;
        compile = default;
        taskId = message = timestamp = "";
        error = "";

        if (!root.TryGetProperty("result", out result) || result.ValueKind != JsonValueKind.Object)
        {
            error = "missing result object";
            return false;
        }
        if (!result.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True)
        {
            error = "result.success is not true";
            return false;
        }
        if (!result.TryGetProperty("task_id", out var id) || id.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(id.GetString()))
        {
            error = "missing result.task_id";
            return false;
        }
        if (!result.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.String)
        {
            error = "missing result.message";
            return false;
        }
        if (!root.TryGetProperty("timestamp", out var ts) || ts.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(ts.GetString()))
        {
            error = "missing envelope timestamp";
            return false;
        }
        if (!result.TryGetProperty("script_compile", out compile) || compile.ValueKind != JsonValueKind.Object ||
            !compile.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String)
        {
            error = "missing result.script_compile.state";
            return false;
        }

        taskId = id.GetString()!;
        message = msg.GetString()!;
        timestamp = ts.GetString()!;
        return true;
    }
}
