namespace UnityUse.Core.Models;

/// <summary>
/// 获取日志参数
/// </summary>
public class GetLogsParameters
{
    public int? Count { get; set; }
    public string? Level { get; set; }
    public string? Filter { get; set; }
    public string? Exclude { get; set; }
    public string? Since { get; set; }
}

/// <summary>
/// 获取日志响应
/// </summary>
public class GetLogsResponse
{
    public bool Success { get; set; }
    public List<LogEntry>? Logs { get; set; }
    public int Count { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 日志条目
/// </summary>
public class LogEntry
{
    public string? Timestamp { get; set; }
    public string? Level { get; set; }
    public string? Message { get; set; }
    public string? StackTrace { get; set; }
}
