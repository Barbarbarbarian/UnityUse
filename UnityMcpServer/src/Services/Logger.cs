namespace UnityMcp.Server.Services;

/// <summary>
/// 简单日志工具
/// </summary>
public static class Logger
{
    /// <summary>
    /// 是否启用调试日志
    /// </summary>
    public static bool DebugEnabled { get; set; } = true;

    /// <summary>
    /// 输出调试日志到 stderr
    /// </summary>
    public static void Debug(string message)
    {
        if (DebugEnabled)
        {
            Console.Error.WriteLine($"[UnityMCP] {message}");
        }
    }

    /// <summary>
    /// 输出错误日志到 stderr
    /// </summary>
    public static void Error(string message)
    {
        Console.Error.WriteLine($"[UnityMCP] ERROR: {message}");
    }

    /// <summary>
    /// 输出错误日志（带异常）到 stderr
    /// </summary>
    public static void Error(string message, Exception ex)
    {
        Console.Error.WriteLine($"[UnityMCP] ERROR: {message}");
        Console.Error.WriteLine($"[UnityMCP] Exception: {ex}");
    }
}