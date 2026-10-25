using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class ProfilerTools : StatelessToolBase
{
    [McpServerTool(Title = "Analyze Profiler Frames", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Reads the Unity Profiler buffer for frame analysis (Editor only; not supported on Runtime Players). Semi-automatic flow — sampling timing is decided by a human: if the tool returns a 'buffer has no frame data' error or the data does not match expectations, ask the user to enable recording in the Profiler window, reproduce the target scenario, then retry; this tool is read-only and does not control capture; when capture.is_recording=false the buffered data may be stale, so confirm the recorded scenario and timing with the user. Returns window statistics (min/avg/max ms) plus attribution details for the worst top frames. Each frame includes: hot_path (hottest call path drilled down along the heaviest children, with total/self milliseconds and share of frame), top_self_time ranking, top_gc_alloc ranking, user_markers (small ranking of user-assembly hotspots), render_markers+render_thread_ms (render thread cost for that frame and its self ranking — when the main thread is wait_dominant, real costs such as texture uploads show up here), frame_logs+frame_logs_total (preview of the top 15 logs emitted during that frame plus the total count — joined precisely by the LogEntry.frame frame number, not clock estimation; the frame field on logs is a companion capability, only logs emitted while recording have it, visible in get_logs output), wait_ms/wait_dominant (waiting share and the dominant marker), neighbor_frames (time series of the frame ±5, to inspect spike shape). Reading rules: totals include children and double-count, so attribute by self time; calls is the number of samples for that marker within the frame; wait_dominant=true and the previous frame is also a time spike → the culprit is the previous frame's CPU submission (this frame merely waited for rendering to catch up); widespread waiting across the whole window is what indicates GPU bound; gpu_time_available=false means gpu_ms=0 only indicates not measured (for GPU-side analysis, ask the user to enable the GPU Profiler module in the Profiler window and re-record); Editor numbers must not be extrapolated to real devices. For human analysis, the Profiler window itself is more intuitive.")]
    public async Task<string> ProfileAnalyze(
        [Description("Scan main-thread frame times of the most recent N frames (default 120, max 300)")] int frames = 120,
        [Description("Number of worst top frames (default 3, max 5)")] int top = 3,
        [Description("Pass 'auto' to generate a deep-read text report under the project's Logs/ (includes top 50 rankings and a full marker aggregation table) and return its absolute path — it is a supplementary data source for the agent; when the summary JSON is not enough to localize the issue, grep/read the file in segments instead of loading it whole")] string? dump_path = null)
    {
        Logger.Debug($"ProfileAnalyze called, frames={frames}, top={top}, dump_path={dump_path}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ProfileAnalyzeParameters
            {
                Frames = frames,
                Top = top,
                DumpPath = dump_path
            };

            var response = await connection.SendCommandAsync("profile_analyze", parameters, ConnectionManager.ScriptExecutionTimeoutMs);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ProfileAnalyzeResponse { Success = false, Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }
}
