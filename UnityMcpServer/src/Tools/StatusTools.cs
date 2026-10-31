using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class StatusTools : StatelessToolBase
{
    [McpServerTool(Title = "Editor Status", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("One-shot READ-ONLY snapshot of the connected Unity editor: identity (unity version / scene / render pipeline / project path / interaction mode / run_in_background / package link form) + play state (is_playing / is_paused / is_updating) + compile verdict (the same relational source-vs-dll mtime verdict refresh_assets carries: state up_to_date|stale|never|failed + note — read this instead of hand-rolled wall-clock thresholds) + USL pipeline status (experimental). Each section degrades independently: a failing section sets its *_unavailable field instead of failing the command. Editor-only — Runtime Player connections return unknown-command.")]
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
