using System.IO;

namespace UnityUse.Core.Services;

/// <summary>
/// 简单日志工具
/// </summary>
public static class Logger
{
    /// <summary>
    /// 是否启用调试日志
    /// </summary>
    public static bool DebugEnabled { get; set; } = false;

    /// <summary>
    /// 日志文件路径（可选）。设置后将日志写入文件。
    /// </summary>
    public static string? LogFilePath { get; set; }

    /// <summary>
    /// 日志前缀，用于区分不同组件的输出
    /// </summary>
    public static string LogPrefix { get; set; } = "[UnityUseCore]";

    private static readonly object _lock = new();

    /// <summary>
    /// 输出调试日志
    /// </summary>
    public static void Debug(string message)
    {
        if (DebugEnabled)
        {
            var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [DEBUG] {message}";
            Console.Error.WriteLine($"{LogPrefix} {message}");
            WriteToFile(logMessage);
        }
    }

    /// <summary>
    /// 输出信息日志
    /// </summary>
    public static void Info(string message)
    {
        var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] {message}";
        Console.Error.WriteLine($"{LogPrefix} {message}");
        WriteToFile(logMessage);
    }

    /// <summary>
    /// 输出错误日志
    /// </summary>
    public static void Error(string message)
    {
        var stackTrace = Environment.StackTrace;
        var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [ERROR] {message}\nStackTrace:\n{stackTrace}";
        Console.Error.WriteLine($"{LogPrefix} ERROR: {message}");
        WriteToFile(logMessage);
    }

    /// <summary>
    /// 输出错误日志（带异常）
    /// </summary>
    public static void Error(string message, Exception ex)
    {
        var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [ERROR] {message}\nException: {ex}\nStackTrace:\n{ex.StackTrace}";
        Console.Error.WriteLine($"{LogPrefix} ERROR: {message}");
        Console.Error.WriteLine($"{LogPrefix} Exception: {ex}");
        WriteToFile(logMessage);
    }

    private static void WriteToFile(string message)
    {
        if (string.IsNullOrEmpty(LogFilePath)) return;

        lock (_lock)
        {
            try
            {
                File.AppendAllText(LogFilePath, message + "\n");
            }
            catch
            {
                // 忽略文件写入错误
            }
        }
    }
}
