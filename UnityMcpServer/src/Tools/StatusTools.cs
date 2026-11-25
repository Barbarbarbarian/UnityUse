using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class StatusTools : StatelessToolBase
{
    [McpServerTool(Title = "Instance Status", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("One-shot READ-ONLY snapshot of the connected Unity instance. Sections differ by platform: " +
                 "Editor → identity + play (is_paused/is_updating) + compile (the relational source-vs-dll mtime " +
                 "verdict refresh_assets carries: up_to_date|stale|never|failed — read it instead of hand-rolled " +
                 "wall-clock thresholds) + usl; Player → identity + device/platform + liveness (uptime_seconds " +
                 "restart detection, is_focused — mobile backgrounding suspends the player for real) + " +
                 "persistent_data_path + usl. USL state for both platforms lives in the usl section. " +
                 "Per-section degradation: failures set *_unavailable, never fail the command. " +
                 "Pass task_id to query one Task or tasks=true to list active/recent Tasks (Editor survives domain reloads; Player is process-memory). " +
                 "Task IDs are the only agent-facing lifecycle handles; wire request IDs are internal.")]
    public async Task<string> Status([Description("Query a single Task by ID (current state + result summary)")] string? task_id = null, [Description("List active/recent Tasks instead of the snapshot")] bool tasks = false)
    {
        Logger.Debug("Status called");
        if (task_id != null && tasks)
            return JsonSerializer.Serialize(new { success = false, error = "task_id and tasks are mutually exclusive" }, JsonOptions);
        if (task_id != null && task_id.Length == 0)
            return JsonSerializer.Serialize(new { success = false, error = "task_id must be non-empty" }, JsonOptions);

        object? parameters = task_id != null ? new { task_id } : tasks ? new { tasks } : null;
        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("status", parameters);
            return response ?? JsonSerializer.Serialize(new { success = false, error = "No response from Unity" }, JsonOptions);
        });
    }
}
