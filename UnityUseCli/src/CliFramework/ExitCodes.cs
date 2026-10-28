using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.CliFramework;

/// <summary>
/// CLI 层退出码收口：映射表本体在 UnityUse.Core.Services.ExitCodeMap（Core 共享层，
/// 锁表测试 dotnet run tools/ExitCodeMappingTests.cs 直测 Core——CLI 工程是
/// self-contained exe 不可被引用，NETSDK1151）；这里持有错误输出通道
/// （--json stderr 信封 / 文本红字 stderr）与立即退出语义。
/// </summary>
public static class ExitCodes
{
    public const int Success = ExitCodeMap.Success;
    public const int Unity = ExitCodeMap.Unity;
    public const int Cli = ExitCodeMap.Cli;
    public const int Connection = ExitCodeMap.Connection;
    public const int Protocol = ExitCodeMap.Protocol;
    public const int Timeout = ExitCodeMap.Timeout;
    public const int Interrupted = ExitCodeMap.Interrupted;
    public const int Terminated = ExitCodeMap.Terminated;

    public static int Map(string type) => ExitCodeMap.Map(type);
    public static bool IsRetryable(string type) => ExitCodeMap.IsRetryable(type);
    public static string HelpTable() => ExitCodeMap.HelpTable();
    public static (int Code, string Name, string Type, bool Retry, string Meaning)[] Table => ExitCodeMap.Table;

    // 与 UnityCommandBase.JsonOptions 同形（stderr 信封的序列化选项独立持有，
    // 避免 CliFramework 反向依赖 Commands 层）
    private static readonly JsonSerializerOptions EnvelopeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    /// <summary>
    /// 统一错误出口（UnityCommandBase.WriteError 委托到这里；CommandInterpreter 的洞也走这里）：
    /// 设置类型化退出码 + --json 模式 stderr 信封（error 携带 exit_code/retryable）/ 文本模式红字 stderr。
    /// </summary>
    public static void WriteError(string message, string type = "cli")
    {
        // 错误必须反映到退出码：脚本/管道依赖它判断成败（此前业务错误退出码是 0）
        Environment.ExitCode = Map(type);
        if (CliOptions.JsonMode)
        {
            // JSON 模式：错误输出完整信封，走 stderr——stdout 恒为响应文档，可被 jq 无条件解析
            var envelope = new
            {
                id = (string?)null,
                success = false,
                error = new { message, type, exit_code = Map(type), retryable = IsRetryable(type) },
                _reminder = (string?)null
            };
            Console.Error.WriteLine(JsonSerializer.Serialize(envelope, EnvelopeOptions));
            return;
        }

        var originalColor = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        // 错误走 stderr：stdout 只剩数据，| grep / | jq 管道不被毒化
        Console.Error.WriteLine($"Error: {message}");
        Console.ForegroundColor = originalColor;
    }

    /// <summary>
    /// 以当前 ExitCode 立即退出。替代散装 Environment.Exit(1)：Exit(code) 的参数会覆盖
    /// Environment.ExitCode，硬编码 1 会吞掉 WriteError 刚设好的类型化码。
    /// 码意外为 0 时兜底 1（宁可错报失败也不静默成功）。
    /// </summary>
    public static void ExitWithCurrentCode() =>
        Environment.Exit(Environment.ExitCode != 0 ? Environment.ExitCode : Unity);
}
