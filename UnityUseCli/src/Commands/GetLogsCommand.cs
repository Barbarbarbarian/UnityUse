using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// get_logs command - Get Unity Console logs
/// </summary>
public class GetLogsCommand : UnityCommandBase
{
    public GetLogsCommand() : base(
        name: "get_logs",
        alias: "logs",
        description: "Get Unity Console logs",
        usage: "get_logs [--count=N] [--level=LEVEL] [--filter=REGEX] [--exclude=REGEX] [--since=TIMESTAMP]",
        detailDescription: @"Get Unity Console logs.

Parameters:
- count: Maximum number of logs to return (optional, default 50)
- level: Log level filter (optional, default all). SINGLE value only — exactly one of:
  - all: Return all logs
  - error: Errors as Unity Console counts them — LogError, uncaught exceptions (LogException)
    and failed assertions (LogAssert) all match, so ""--level=error"" returning empty means
    the Console red counter is truly zero
  - warning: Return only warnings
  - log: Return info and debug logs
  - assert / exception: precise single-type filters (subsets of error)
  (no OR-combination like ""error,warning""; for warnings+errors use --level=warning
  plus a second error pass, or --exclude to carve out noise)
- filter: Regex pattern to filter log messages (optional, inclusive)
- exclude: Regex pattern to exclude log messages (optional, suppresses matches —
  use to silence per-frame noise like ""There are 2 audio listeners"" so real
  errors aren't pushed out of the ring buffer)
- since: ISO 8601 timestamp, or the anchor ""reload"" (Editor only): return only logs
  at or after this time. ""reload"" means after the most recent domain boundary
  (editor start or the last domain reload) — the natural question after
  refresh/compile is ""what happened since the reload"" without bookkeeping
  timestamps. Use any response's envelope timestamp to scope logs produced by
  that command that refresh (e.g. compilation errors from modified scripts).

Examples:
- get_logs                    # Get last 50 logs
- get_logs --count=10 --level=error  # Get last 10 error logs
- get_logs --level=warning             # Get warnings only
- get_logs --filter=""NullReference""  # Filter logs matching pattern
- get_logs --exclude=""audio listener|EventSystems""  # Silence per-frame noise
- get_logs --since=reload --level=error  # Errors since the last domain reload
- get_logs --since=2026-07-22T15:04:05.1234567+08:00 --level=error  # Errors after a refresh",
        validator: args => true,
        action: ExecuteGetLogs)
    {
    }

    private static void ExecuteGetLogs(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--count", "--level", "--filter", "--exclude", "--since"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        var count = 50;
        var level = "all";
        string? filter = null;
        string? since = null;
        string? exclude = null;

        var countStr = GetFlag(flags, "--count");
        if (!ParseIntFlag(countStr, "--count", ref count)) return;

        var levelStr = GetFlag(flags, "--level");
        if (!string.IsNullOrEmpty(levelStr))
            level = levelStr;

        filter = GetFlag(flags, "--filter");
        since = GetFlag(flags, "--since");
        exclude = GetFlag(flags, "--exclude");

        ExecuteAsync(count, level, filter, exclude, since).Wait();
    }

    private static async Task ExecuteAsync(int count, string level, string? filter, string? exclude, string? since)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level,
                Filter = filter,
                Exclude = exclude,
                Since = since
            };

            var response = await connection.SendCommandAsync("get_logs", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintLogs(response);
        });
    }

    // NU-177：protected——文本模式的业务失败冒泡由 tools/CliArgumentTests 的渲染探针锁死
    //（result.success=false → stderr + 退出 1，TS CLI parity 的基准）
    protected static void PrintLogs(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;

        // Check for error response
        if (CheckAndWriteError(jsonStr))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // NU-177：业务失败（result.success=false / result.error / result.errors[]）必须在文本
            // 模式冒泡——此前只查顶层信封，Unity 侧拒绝（如非法 --filter 正则）被渲染成
            // "Logs (0 entries):" 退出 0，与 --json 模式（归一失败信封 + 退出 1）结论相反。
            // 与 --json 归一路径共用同一份三形态检测
            if (DetectResponseFailure(root, out var errorMessage, out var errorType))
            {
                WriteError(errorMessage, errorType);
                return;
            }

            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                if (result.TryGetProperty("logs", out var logs) &&
                    logs.ValueKind == JsonValueKind.Array)
                {
                    var logList = logs.EnumerateArray().ToList();

                    // 截断可见性：total_matches 是缓冲区内满足全部过滤条件的总数，
                    // truncated=true 说明还有匹配未返回（缩小 --since/--filter 或接受现状）
                    var totalMatches = GetIntProperty(result, "total_matches");
                    var truncated = GetBoolProperty(result, "truncated");
                    var header = truncated
                        ? $"Logs ({logList.Count} of {totalMatches} matching entries — buffer has more; narrow with --since/--filter):"
                        : $"Logs ({logList.Count} entries):";

                    // 请求的 count 超过单次上限 500 时提醒（返回被静默削减，别按 2000 重试）
                    var requestedCount = GetIntProperty(result, "requested_count");
                    if (requestedCount > 500)
                        header += $" [requested {requestedCount}, count is capped at 500 per call]";

                    Console.WriteLine(header);
                    Console.WriteLine();

                    foreach (var log in logList)
                    {
                        PrintLogEntry(log);
                    }
                }
                else
                {
                    Console.WriteLine(doc.RootElement.ToString());
                }
            }
            else
            {
                Console.WriteLine(doc.RootElement.ToString());
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }

    private static void PrintLogEntry(JsonElement log)
    {
        var timestamp = GetStringProperty(log, "timestamp") ?? "";
        var level = GetStringProperty(log, "level") ?? "Info";
        var message = GetStringProperty(log, "message") ?? "";
        var stackTrace = GetStringProperty(log, "stackTrace");

        // Format level indicator
        var levelIndicator = level.ToLowerInvariant() switch
        {
            "error" => "[ERR]",
            "warning" or "warn" => "[WRN]",
            "info" => "[INF]",
            "debug" => "[DBG]",
            _ => $"[{level.ToUpperInvariant()[..Math.Min(3, level.Length)]}]"
        };

        // Print log line
        var timeStr = string.IsNullOrEmpty(timestamp) ? "" : $"{timestamp} ";
        Console.WriteLine($"{timeStr}{levelIndicator} {message}");

        // Print stack trace if available
        if (!string.IsNullOrEmpty(stackTrace))
        {
            var lines = stackTrace.Split('\n');
            foreach (var line in lines)
            {
                Console.WriteLine($"    {line.Trim()}");
            }
        }
    }
}
