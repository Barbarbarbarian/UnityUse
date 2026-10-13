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
     Description("读取 Unity Profiler 缓冲做帧分析（仅 Editor；Runtime Player 不支持）。半自动流程——采样时机由人工决定：若返回'缓冲无帧数据'错误或数据不符合预期，请请求用户在 Profiler 窗口启用录制并复现目标场景后重试，本工具只读、不控制采集；capture.is_recording=false 时缓冲数据可能陈旧，建议与用户确认录制的场景与时间。返回窗口统计（min/avg/max ms）与最差 top 帧的归因详情。每帧含：hot_path（沿最重子级下钻的最热调用路径，带 total/self 毫秒与帧占比）、top_self_time 榜、top_gc_alloc 榜、user_markers（用户程序集热点小榜）、render_markers+render_thread_ms（渲染线程该帧耗时与 self 榜——主线程 wait_dominant 时纹理上传等真实开销在这里现形）、frame_logs+frame_logs_total（该帧吐出的日志预览 top 15 与总数——按 LogEntry.frame 帧号精确 join，非时钟估算；日志带 frame 字段是配套能力，仅录制期间打的日志有值，get_logs 返回里可见）、wait_ms/wait_dominant（呈现等待占比与主导标记）、neighbor_frames（该帧 ±5 帧时间序列，看尖刺形态）。读榜规则：total 含子级会重复计数，归因以 self 为准；calls 为该 marker 此帧内采样次数；wait_dominant=true 且相邻前一帧也是耗时高峰 → 元凶在前一帧的 CPU 提交（本帧只是等渲染追完），整个窗口普遍等待才是 GPU bound；gpu_time_available=false 时 gpu_ms=0 只表示未测（需要 GPU 侧分析时可请用户在 Profiler 窗口开启 GPU Profiler 模块后重新录制）；Editor 数字不可外推真机。人类分析直接看 Profiler 窗口更直观。")]
    public async Task<string> ProfileAnalyze(
        [Description("扫描最近 N 帧的主线程帧时间（默认 120，上限 300）")] int frames = 120,
        [Description("最差 top 帧数量（默认 3，上限 5）")] int top = 3,
        [Description("传 'auto' 在项目 Logs/ 下生成文本深读报告（含 top 50 榜与全量 marker 聚合表）并返回绝对路径——它是给 agent 的补充数据源，摘要 JSON 不够定位时对文件做 grep/分段读取而非全文载入")] string? dump_path = null)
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
