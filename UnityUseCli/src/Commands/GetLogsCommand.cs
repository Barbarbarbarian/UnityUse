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
        usage: "get_logs [--count=N] [--level=LEVEL] [--filter=REGEX]",
        detailDescription: @"Get Unity Console logs.

Parameters:
- count: Maximum number of logs to return (optional, default 50)
- level: Log level filter (optional, default all)
  - all: Return all logs
  - error: Return only errors
  - warning: Return only warnings
  - info: Return info and debug logs
- filter: Regex pattern to filter log messages (optional)

Examples:
- get_logs                    # Get last 50 logs
- get_logs --count=10 --level=error  # Get last 10 error logs
- get_logs --level=warning             # Get warnings only
- get_logs --filter=""NullReference""  # Filter logs matching pattern",
        validator: args => true,
        action: ExecuteGetLogs)
    {
    }

    private static void ExecuteGetLogs(string[] args)
    {
        var count = 50;
        var level = "all";
        string? filter = null;

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--count="))
            {
                if (int.TryParse(arg.Substring(8), out var countVal))
                {
                    count = countVal;
                }
            }
            else if (arg.StartsWith("--level="))
            {
                if (arg.Length >= 8)
                {
                    level = arg.Substring(8);
                }
            }
            else if (arg.StartsWith("--filter="))
            {
                if (arg.Length >= 9)
                {
                    filter = arg.Substring(9);
                }
            }
        }

        ExecuteAsync(count, level, filter).Wait();
    }

    private static async Task ExecuteAsync(int count, string level, string? filter)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new GetLogsParameters
            {
                Count = count,
                Level = level,
                Filter = filter
            };

            var response = await connection.SendCommandAsync("get_logs", parameters);
            if (response == null)
            {
                WriteError("No response from Unity");
                return;
            }

            PrintLogs(response);
        });
    }

    private static void PrintLogs(string jsonStr)
    {
        // Check for error response
        if (CheckAndWriteError(jsonStr))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                if (result.TryGetProperty("logs", out var logs) &&
                    logs.ValueKind == JsonValueKind.Array)
                {
                    var logList = logs.EnumerateArray().ToList();
                    Console.WriteLine($"Logs ({logList.Count} entries):");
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
        var levelIndicator = level.ToLower() switch
        {
            "error" => "[ERR]",
            "warning" or "warn" => "[WRN]",
            "info" => "[INF]",
            "debug" => "[DBG]",
            _ => $"[{level.ToUpper()[..Math.Min(3, level.Length)]}]"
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
