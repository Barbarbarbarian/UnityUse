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
                 "Per-section degradation: failures set *_unavailable, never fail the command.")]
    public async Task<string> Status()
    {
        Logger.Debug("Status called");

        return await ExecuteAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("status", null);
            return response ?? JsonSerializer.Serialize(new { success = false, error = "No response from Unity" }, JsonOptions);
        });
    }
}
