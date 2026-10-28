namespace UnityUse.Core.Services;

/// <summary>
/// 类型化退出码映射（2026-10-28）：退出码 = f(error.type) 的纯函数，复用信封已有的五分类，
/// 不引入第二套分类学。Retry 列是码级指引（原样重跑能否成功），不是逐案保证——
/// 细粒度判定看信封 error 字段（exit_code / retryable）。
/// 契约纪律：已发布的码永不改义、永不重排；新码从 6 顺延（准入标准：存在不解析输出
/// 的 wrapper 需要对该失败采取不同行动）。信号码遵循 POSIX 惯例 128+N。
/// 放在 Core（CLI/MCP 共享层）是为了锁表测试 dotnet run tools/ExitCodeMappingTests.cs
/// 能直接引用（CLI 工程是 self-contained exe，不可被引用，NETSDK1151）；
/// CLI 侧的错误输出通道在 UnityUse.Cli.CliFramework.ExitCodes。
/// </summary>
public static class ExitCodeMap
{
    public const int Success = 0;
    public const int Unity = 1;
    public const int Cli = 2;
    public const int Connection = 3;
    public const int Protocol = 4;
    public const int Timeout = 5;
    public const int Interrupted = 130; // SIGINT (Ctrl+C)
    public const int Terminated = 143;  // SIGTERM（仅 Unix 实际触发）

    /// <summary>error.type → 退出码。未知 type 兜底 1（与 Unity 侧业务失败同格，不静默归 0）。</summary>
    public static int Map(string type) => type switch
    {
        "unity" => Unity,
        "cli" => Cli,
        "connection" => Connection,
        "protocol" => Protocol,
        "timeout" => Timeout,
        _ => Unity,
    };

    /// <summary>码级 Retry 指引：connection/timeout 可等环境恢复后原样重跑；其余需先修输入。</summary>
    public static bool IsRetryable(string type) =>
        type is "connection" or "timeout";

    /// <summary>help（文本 + --json）与文档共用的映射表。信号行 Type 为空（不参与 type 映射）。</summary>
    public static readonly (int Code, string Name, string Type, bool Retry, string Meaning)[] Table =
    {
        (0, "SUCCESS", "", false, "command succeeded"),
        (1, "UNITY", "unity", false, "Unity-side operation failed (incl. UCMD parse/safety/runtime and business errors)"),
        (2, "CLI", "cli", false, "usage / argument error"),
        (3, "CONNECTION", "connection", true, "cannot establish or keep the instance connection — retry after the Editor/Player is back"),
        (4, "PROTOCOL", "protocol", false, "frame format / serialization violation"),
        (5, "TIMEOUT", "timeout", true, "timed out waiting — retry is usually safe"),
        (130, "INTERRUPTED", "", true, "interrupted by Ctrl+C (SIGINT)"),
        (143, "TERMINATED", "", true, "terminated by SIGTERM (Unix only; Windows taskkill /F gives no code)"),
    };

    /// <summary>文本 help 的退出码表节（"先按码分支，再按 error.type 细分"指引）。</summary>
    public static string HelpTable() =>
        "Exit codes (branch on the exit code first, then on error.type in the --json envelope):\n" +
        string.Join("\n", Table.Select(r =>
            $"  {r.Code.ToString().PadLeft(3)}  {r.Name.PadRight(12)}retry:{(r.Retry ? "yes" : "no ")}  {r.Meaning}"));
}
