using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class TestTools : StatelessToolBase
{
    private const string ScanTestsMarker = "scan_test finished";
    private const string RunTestsMarker = "run_tests finished";

    [McpServerTool(Title = "Scan Tests", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("扫描项目中的 NUnit 测试（异步，立即返回 stub）。返回值是 stub（含 timestamp），扫描通过帧驱动异步执行，完成后通过 Debug.Log 输出 marker：[UnityUse] ===== scan_test finished: {...} =====。使用 get_logs(since: \"<timestamp>\", filter: \"scan_test finished\") 轮询获取结构化树（assemblies → fixtures → tests）。每个程序集标注 test_mode 字段（edit/play）。结果中的 full_name 可直接用于 run_tests 的筛选参数。")]
    public async Task<string> ScanTests(
        [Description("过滤指定程序集（不含 .dll 后缀）")] string? assembly_name = null,
        [Description("过滤 NUnit [Category]")] string? category_name = null,
        [Description("测试模式：edit / play / both（默认 edit；仅影响发现，不影响执行）")] TestExecutionMode test_mode = TestExecutionMode.Edit)
    {
        Logger.Debug($"ScanTests called, assembly_name={assembly_name}, category_name={category_name}, test_mode={test_mode}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ScanTestsParameters
            {
                TestMode = test_mode.ToString().ToLowerInvariant(),
                AssemblyName = assembly_name,
                CategoryName = category_name,
            };

            var response = await connection.SendCommandAsync("scan_test", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool(Title = "Run Tests", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false),
     Description("运行 EditMode NUnit 测试（异步，立即返回 stub）。返回值是 stub（含 timestamp），测试在后台异步执行，完成后通过 Debug.Log 输出 marker：[UnityUse] ===== run_tests finished: {...} =====。使用 get_logs(since: \"<timestamp>\", filter: \"run_tests finished\") 轮询获取结构化结果。PlayMode 暂不支持（域重载导致回调丢失），传入 play 会返回错误。")]
    public async Task<string> RunTests(
        [Description("过滤程序集（不含 .dll 后缀）")] string? assembly_name = null,
        [Description("过滤夹具（全限定类名，如 MyGame.PlayerTests）")] string? fixture_name = null,
        [Description("过滤特定用例（全限定名）")] string? test_name = null,
        [Description("过滤 NUnit [Category]")] string? category_name = null,
        [Description("测试模式：edit（默认）/ play（暂不支持，返回错误）/ both")] TestExecutionMode test_mode = TestExecutionMode.Edit)
    {
        Logger.Debug($"RunTests called, assembly_name={assembly_name}, fixture_name={fixture_name}, test_name={test_name}, category_name={category_name}, test_mode={test_mode}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new RunTestsParameters
            {
                TestMode = test_mode.ToString().ToLowerInvariant(),
                AssemblyName = assembly_name,
                FixtureName = fixture_name,
                TestName = test_name,
                CategoryName = category_name,
            };

            var response = await connection.SendCommandAsync("run_tests", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }
}
