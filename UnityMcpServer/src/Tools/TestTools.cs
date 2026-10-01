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

    [McpServerTool, Description("扫描项目中的 NUnit 测试（异步，立即返回 stub）。\n\n" +
        "可选参数：assembly_name 过滤指定程序集（不含 .dll 后缀）、category_name 过滤 NUnit [Category]、" +
        "test_mode 指定模式（edit/play/both，默认 edit）。PlayMode 仅影响发现，不影响执行。\n\n" +
        "返回值是 stub（含 timestamp），扫描通过帧驱动异步执行，完成后通过 Debug.Log 输出 marker：" +
        "[UnityUse] ===== scan_test finished: {...} =====。\n" +
        "使用 get_logs(since: \"<timestamp>\", filter: \"scan_test finished\") 轮询获取结构化树（assemblies → fixtures → tests）。" +
        "每个程序集标注 test_mode 字段（edit/play）。结果中的 full_name 可直接用于 run_tests 的筛选参数。")]
    public async Task<string> ScanTests(string? assemblyName = null, string? categoryName = null, string testMode = "edit")
    {
        Logger.Debug($"ScanTests called, assemblyName={assemblyName}, categoryName={categoryName}, testMode={testMode}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new ScanTestsParameters
            {
                TestMode = testMode,
                AssemblyName = assemblyName,
                CategoryName = categoryName,
            };

            var response = await connection.SendCommandAsync("scan_test", parameters);
            if (response == null)
            {
                return JsonSerializer.Serialize(new ErrorResponse { Error = "No response from Unity" }, JsonOptions);
            }

            return response;
        });
    }

    [McpServerTool, Description("运行 EditMode NUnit 测试（异步，立即返回 stub）。\n\n" +
        "参数：assembly_name 过滤程序集、fixture_name 过滤夹具（全限定类名，如 MyGame.PlayerTests）、" +
        "test_name 过滤特定用例（全限定名）、category_name 过滤 NUnit [Category]。\n\n" +
        "返回值是 stub（含 timestamp），测试在后台异步执行，完成后通过 Debug.Log 输出 marker：" +
        "[UnityUse] ===== run_tests finished: {...} =====。\n" +
        "使用 get_logs(since: \"<timestamp>\", filter: \"run_tests finished\") 轮询获取结构化结果。\n" +
        "PlayMode 暂不支持（域重载导致回调丢失），传入 test_mode=\"play\" 会返回错误。")]
    public async Task<string> RunTests(
        string? assemblyName = null,
        string? fixtureName = null,
        string? testName = null,
        string? categoryName = null,
        string testMode = "edit")
    {
        Logger.Debug($"RunTests called, assemblyName={assemblyName}, fixtureName={fixtureName}, testName={testName}, categoryName={categoryName}, testMode={testMode}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new RunTestsParameters
            {
                TestMode = testMode,
                AssemblyName = assemblyName,
                FixtureName = fixtureName,
                TestName = testName,
                CategoryName = categoryName,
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
