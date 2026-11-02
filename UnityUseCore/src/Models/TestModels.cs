namespace UnityUse.Core.Models;

/// <summary>
/// scan_test 命令参数
/// </summary>
public class ScanTestsParameters
{
    /// <summary>
    /// 测试模式："edit"（仅 EditMode，默认）、"play"（仅 PlayMode）、"both"（两者）。
    /// PlayMode 仅影响发现（scan），不影响执行（run_tests 仍不支持 PlayMode 执行）。
    /// </summary>
    public string TestMode { get; set; } = "edit";

    public string? AssemblyName { get; set; }
    public string? CategoryName { get; set; }
}

/// <summary>
/// run_tests 命令参数
/// </summary>
public class RunTestsParameters
{
    /// <summary>
    /// 测试模式："edit"（EditMode，默认）或 "play"（PlayMode，暂不支持）
    /// </summary>
    public string TestMode { get; set; } = "edit";

    public string? AssemblyName { get; set; }
    public string? FixtureName { get; set; }
    public string? TestName { get; set; }
    public string? CategoryName { get; set; }

    /// <summary>恢复全量：裸 run_tests 默认排除工具包自有测试程序集（CLI 的 --include-tool-tests）。</summary>
    public bool IncludeToolTests { get; set; }

    /// <summary>D9-R1（2026-10-30）：跳过 dll 时效守卫（源文件新于已编译 dll 时拒绝执行）的知情逃生口（CLI 的 --force）。</summary>
    public bool Force { get; set; }
}

// ──────────────────────────────────────────────
// scan_test 响应模型
// ──────────────────────────────────────────────

/// <summary>
/// 单个测试用例信息
/// </summary>
public class TestInfo
{
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public List<string> Categories { get; set; } = new();
}

/// <summary>
/// 测试夹具（类）信息
/// </summary>
public class TestFixtureInfo
{
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public int TestCount { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<TestInfo> Tests { get; set; } = new();
}

/// <summary>
/// 测试程序集信息
/// </summary>
public class TestAssemblyInfo
{
    public string Name { get; set; } = "";
    public int TestCount { get; set; }
    public List<TestFixtureInfo> Fixtures { get; set; } = new();
}

/// <summary>
/// scan_test 命令即时响应（stub）。扫描通过帧驱动异步执行，
/// Agent 通过 get_logs --since &lt;timestamp&gt; --filter "scan_test finished" 轮询结果。
/// 结果 JSON 结构见 marker log，包含 assemblies / total_test_count 等字段。
/// </summary>
public class ScanTestsResponse
{
    public bool Success { get; set; }
    public string Status { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string CompletionMarker { get; set; } = "";
    public string Timestamp { get; set; } = "";
    public string Message { get; set; } = "";
}

// ──────────────────────────────────────────────
// run_tests 响应模型
// ──────────────────────────────────────────────

/// <summary>
/// run_tests 命令即时响应（stub）。测试在后台异步执行，
/// Agent 通过 get_logs --since &lt;timestamp&gt; --filter "run_tests finished" 轮询结果。
/// </summary>
public class RunTestsResponse
{
    public bool Success { get; set; }
    public string Status { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string CompletionMarker { get; set; } = "";
    public string Timestamp { get; set; } = "";
    public string Message { get; set; } = "";
}

/// <summary>
/// 测试失败详情（嵌入在 marker log 的 JSON 中）
/// </summary>
public class TestFailureInfo
{
    public string Name { get; set; } = "";
    public string Message { get; set; } = "";
    public string StackTrace { get; set; } = "";
}

/// <summary>
/// 测试运行结果（嵌入在 marker log 的 JSON 中）
/// </summary>
public class TestRunResultData
{
    public string TaskId { get; set; } = "";
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public int Total { get; set; }
    public double DurationMs { get; set; }
    public List<TestFailureInfo>? Failures { get; set; }
}
