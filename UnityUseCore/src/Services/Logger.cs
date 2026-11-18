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
    public static string LogPrefix { get; set; } = "[UnityUse]";

    private static readonly object _lock = new();

    /// <summary>
    /// 输出调试日志（只进文件，2026-11-18 run3f：Debug 曾写 stderr——agent 语境里 stderr 是
    /// 错误信号通道，开启 UNITYUSE_DEBUG 后每命令 ~10 行成功路径追踪灌进转录（实测 346 行/
    /// run），噪声即掩盖，真正的连接错误被同类形态淹没。实时看流：UNITYUSE_LOG_FILE=1 +
    /// tail -f（文件实时 append）。stderr 现在只有 Error 级——与信封哲学对齐：success 静默、
    /// failure 响亮）
    /// </summary>
    public static void Debug(string message)
    {
        if (!DebugEnabled) return;
        WriteToFile($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [DEBUG] {message}");
    }

    /// <summary>
    /// 输出信息日志（只进文件，2026-11-18 与 Debug 同批：成功路径细节不占 agent 的
    /// stderr 错误信号通道；stderr 只留 Error）
    /// </summary>
    public static void Info(string message)
    {
        WriteToFile($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] {message}");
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

    /// <summary>
    /// 从环境变量配置日志（CLI / MCP Server / dsh-plugin 三个客户端同一契约）：
    /// UNITYUSE_LOG_FILE — 未设/空：不写文件（默认）；"1"/"true"：默认路径
    /// $TMPDIR/unity-use-&lt;component&gt;.log；其他值视为文件路径。
    /// UNITYUSE_DEBUG=1 — 开启 DEBUG 级（连接过程、报文流水）。
    /// 文件名用连字符而非 unity_use_ 前缀：那是 NamedPipeEnumerator 的管道命名
    /// 空间，临时目录里的普通文件撞上通配会被当成幻影编辑器实例（2026-10-21）。
    /// 已有文件超过 5MB 时先轮转成 .old——长命 MCP Server 开 DEBUG 追踪防膨胀。
    /// </summary>
    public static void ConfigureFromEnv(string component)
    {
        if (Environment.GetEnvironmentVariable("UNITYUSE_DEBUG") == "1")
        {
            DebugEnabled = true;
        }

        var fileSetting = Environment.GetEnvironmentVariable("UNITYUSE_LOG_FILE");
        if (string.IsNullOrEmpty(fileSetting)) return;

        string path;
        if (fileSetting == "1" || fileSetting.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            path = Path.Combine(Path.GetTempPath(), $"unity-use-{component}.log");
        }
        else
        {
            path = fileSetting;
        }

        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 5 * 1024 * 1024)
            {
                var old = path + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(path, old);
            }
        }
        catch
        {
            // 轮转失败不影响启动；后续 WriteToFile 失败也各自吞掉
        }

        LogFilePath = path;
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
