using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// profile_analyze command - Read Unity Profiler buffer and analyze worst frames (Editor only)
/// </summary>
public class ProfileAnalyzeCommand : UnityCommandBase
{
    private const string DumpAuto = "auto";

    public ProfileAnalyzeCommand() : base(
        name: "profile_analyze",
        alias: "profile",
        description: "Read Unity Profiler buffer and analyze worst frames (Editor only)",
        usage: "profile_analyze [--frames=N] [--top=K] [--dump[=path]]",
        detailDescription: @"Read Unity Profiler buffer and analyze worst frames (Editor only).

Semi-automated workflow — timing is human-controlled: record in the Unity
Profiler window first (you or your user), then call this command. It only
reads the buffer — it never starts/stops recording. If the buffer is empty
or the data looks stale (not currently recording), ask the user to record
the target scenario and retry.

Parameters:
- frames: How many recent frames to scan (optional, default 120, max 300;
  clamped to what the buffer actually holds)
- top: How many worst frames get full detail (optional, default 3, max 5).
  Each detail includes hot_path (heaviest call chain with total/self ms and
  % of frame), top_self_time and top_gc_alloc marker lists
- dump: Write a fuller text report inside the project (optional). The report
  targets agents (grep/segment reads over the full marker table); for human
  analysis the Profiler window is more informative.
  Bare --dump or --dump=auto writes Logs/profile_analyze_<timestamp>.txt;
  --dump=<relative path> is resolved against the project root — paths that
  escape the project root are rejected

Examples:
- profile_analyze                        # Last 120 frames, top 3 worst
- profile_analyze --frames=60 --top=2    # Last 60 frames, top 2 worst
- profile_analyze --dump                 # Also export text report to Logs/
- profile_analyze --dump=Reports/slow.txt",
        validator: args => true,
        action: ExecuteProfileAnalyze)
    {
    }

    private static void ExecuteProfileAnalyze(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--frames", "--top", "--dump"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--dump" };

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        var frames = 120;
        var top = 3;

        var framesStr = GetFlag(flags, "--frames");
        if (framesStr != null && int.TryParse(framesStr, out var framesVal))
            frames = framesVal;

        var topStr = GetFlag(flags, "--top");
        if (topStr != null && int.TryParse(topStr, out var topVal))
            top = topVal;

        string? dumpPath = null;
        var dumpStr = GetFlag(flags, "--dump");
        if (dumpStr != null)
            dumpPath = dumpStr == "true" ? DumpAuto : dumpStr;

        ExecuteAsync(frames, top, dumpPath).Wait();
    }

    private static async Task ExecuteAsync(int frames, int top, string? dumpPath)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ProfileAnalyzeParameters
            {
                Frames = frames,
                Top = top,
                DumpPath = dumpPath
            };

            var response = await connection.SendCommandAsync("profile_analyze", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintAnalysis(response);
        });
    }

    private static void PrintAnalysis(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;

        if (CheckAndWriteError(jsonStr))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var result) ||
                result.ValueKind != JsonValueKind.Object)
            {
                Console.WriteLine(doc.RootElement.ToString());
                return;
            }

            // 内层业务错误（success=false + error 在 result 里）
            if (GetBoolProperty(result, "success") == false)
            {
                WriteError(GetStringProperty(result, "error") ?? "Unknown error");
                return;
            }

            if (result.TryGetProperty("capture", out var capture) &&
                capture.ValueKind == JsonValueKind.Object)
            {
                Console.WriteLine($"Profiler window: {GetIntProperty(capture, "frames_scanned")} frames " +
                                  $"[{GetIntProperty(capture, "first_frame")} .. {GetIntProperty(capture, "last_frame")}]");
                if (!GetBoolProperty(capture, "gpu_time_available"))
                    Console.WriteLine("(gpu time unavailable — ask the user to enable the GPU Profiler module in the " +
                                      "Profiler window and re-record if GPU-side analysis is needed; gpu_ms=0 means unmeasured)");
                if (!GetBoolProperty(capture, "is_recording"))
                    Console.WriteLine("(not currently recording — buffer data may be stale; " +
                                      "confirm with the user which scenario was recorded)");
            }
            if (result.TryGetProperty("window", out var window) &&
                window.ValueKind == JsonValueKind.Object)
            {
                Console.WriteLine($"Frame time (ms): min {GetDouble(window, "min_ms")} | " +
                                  $"avg {GetDouble(window, "avg_ms")} | max {GetDouble(window, "max_ms")}");
            }
            if (GetBoolProperty(result, "truncated"))
            {
                Console.WriteLine("(window truncated: scan budget exceeded or buffer rolled off)");
            }

            if (result.TryGetProperty("worst_frames", out var worstFrames) &&
                worstFrames.ValueKind == JsonValueKind.Array)
            {
                var i = 1;
                foreach (var frame in worstFrames.EnumerateArray())
                {
                    Console.WriteLine();
                    Console.WriteLine($"--- Worst #{i++} · frame {GetIntProperty(frame, "frame_index")} · " +
                                      $"{GetDouble(frame, "total_ms")}ms · gpu {GetDouble(frame, "gpu_ms")}ms ---");

                    if (GetBoolProperty(frame, "wait_dominant"))
                    {
                        Console.WriteLine($"  [wait-dominant {GetDouble(frame, "wait_pct_of_frame")}%] " +
                                          "if the previous frame is also slow, the culprit is THERE (one-off CPU submit); " +
                                          "only window-wide waiting means GPU bound.");
                    }

                    if (frame.TryGetProperty("neighbor_frames", out var neighbors) &&
                        neighbors.ValueKind == JsonValueKind.Array &&
                        neighbors.GetArrayLength() > 0)
                    {
                        var series = string.Join("  ", neighbors.EnumerateArray()
                            .Select(n => $"{GetIntProperty(n, "frame_index")}:{GetDouble(n, "ms")}"));
                        Console.WriteLine($"  neighbors: {series}");
                    }

                    PrintFlatList(frame, "user_markers", "User-code markers:");

                    if (GetBoolProperty(frame, "render_thread_available"))
                    {
                        PrintFlatList(frame, "render_markers",
                            $"Render thread ({GetDouble(frame, "render_thread_ms")}ms) top self:");
                    }
                    else
                    {
                        var note = GetStringProperty(frame, "render_thread_note");
                        if (!string.IsNullOrEmpty(note))
                            Console.WriteLine($"  (render thread not found; probed: {note})");
                    }

                    if (frame.TryGetProperty("frame_logs", out var frameLogs) &&
                        frameLogs.ValueKind == JsonValueKind.Array &&
                        (frameLogs.GetArrayLength() > 0 || GetIntProperty(frame, "frame_logs_total") > 0))
                    {
                        var total = GetIntProperty(frame, "frame_logs_total");
                        Console.WriteLine($"Frame logs ({frameLogs.GetArrayLength()}/{total}):");
                        foreach (var log in frameLogs.EnumerateArray())
                        {
                            var level = GetStringProperty(log, "level") ?? "?";
                            var msg = GetStringProperty(log, "message") ?? "";
                            Console.WriteLine($"  [{level}] {msg}");
                        }
                        if (total > frameLogs.GetArrayLength())
                            Console.WriteLine($"  ...({total - frameLogs.GetArrayLength()} more — see get_logs)");
                    }

                    if (frame.TryGetProperty("hot_path", out var hotPath) &&
                        hotPath.ValueKind == JsonValueKind.Array)
                    {
                        Console.WriteLine("Hot path:");
                        foreach (var p in hotPath.EnumerateArray())
                        {
                            var depth = GetIntProperty(p, "depth");
                            var marker = GetStringProperty(p, "marker") ?? "";
                            Console.WriteLine($"{new string(' ', 2 + depth * 2)}{marker}  " +
                                              $"total {GetDouble(p, "total_ms")}ms  self {GetDouble(p, "self_ms")}ms  " +
                                              $"{GetDouble(p, "pct_of_frame")}%");
                        }
                    }

                    PrintFlatList(frame, "top_self_time", "Top self time:");
                    PrintFlatList(frame, "top_gc_alloc", "Top GC alloc:");
                }
            }

            var dumpPath = GetStringProperty(result, "dump_path");
            if (!string.IsNullOrEmpty(dumpPath))
                Console.WriteLine($"\nDump written: {dumpPath}");
            var dumpError = GetStringProperty(result, "dump_error");
            if (!string.IsNullOrEmpty(dumpError))
                Console.WriteLine($"\nDump failed: {dumpError}");

            // 完整 JSON 供机器消费
            Console.WriteLine();
            WriteJson(doc.RootElement);
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }

    private static void PrintFlatList(JsonElement frame, string property, string title)
    {
        if (!frame.TryGetProperty(property, out var list) ||
            list.ValueKind != JsonValueKind.Array)
            return;

        Console.WriteLine(title);
        foreach (var m in list.EnumerateArray())
        {
            Console.WriteLine($"  {GetStringProperty(m, "marker")}  " +
                              $"calls {GetIntProperty(m, "count")}  " +
                              $"self {GetDouble(m, "self_ms")}ms  " +
                              $"total {GetDouble(m, "total_ms")}ms  " +
                              $"gc {GetDouble(m, "gc_bytes")}B");
        }
    }

    private static string GetDouble(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
            return prop.GetDouble().ToString("0.0##");
        return "0";
    }
}
