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
     Description("Scan NUnit tests in the project (asynchronous, returns a stub immediately). The return value is a stub (with timestamp); the scan executes asynchronously driven by the frame loop, and on completion a marker is emitted via Debug.Log: [UnityUse] ===== scan_test finished: {...} =====. Poll with get_logs(since: \"<timestamp>\", filter: \"scan_test finished\") to collect the structured tree (assemblies → fixtures → tests). Each assembly is annotated with a test_mode field (edit/play). The full_name values in the result can be used directly as run_tests filter parameters.")]
    public async Task<string> ScanTests(
        [Description("Filter to a specific assembly (without the .dll suffix)")] string? assembly_name = null,
        [Description("Filter by NUnit [Category]")] string? category_name = null,
        [Description("Test mode: edit / play / both (default edit; affects discovery only, not execution)")] TestExecutionMode test_mode = TestExecutionMode.Edit)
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
     Description("Run EditMode NUnit tests (asynchronous, returns a stub immediately). The return value is a stub (with timestamp); tests execute asynchronously in the background, and on completion a marker is emitted via Debug.Log: [UnityUse] ===== run_tests finished: {...} =====. Poll with get_logs(since: \"<timestamp>\", filter: \"run_tests finished\") to collect the structured results. PlayMode is not yet supported (domain reload loses the callbacks); passing play returns an error.")]
    public async Task<string> RunTests(
        [Description("Filter by assembly (without the .dll suffix)")] string? assembly_name = null,
        [Description("Filter by fixture (fully qualified class name, e.g. MyGame.PlayerTests)")] string? fixture_name = null,
        [Description("Filter to a specific test case (fully qualified name)")] string? test_name = null,
        [Description("Filter by NUnit [Category]")] string? category_name = null,
        [Description("Test mode: edit (default) / play (not yet supported, returns an error) / both")] TestExecutionMode test_mode = TestExecutionMode.Edit,
        [Description("Skip the dll-freshness guard (D9-R1): by default the run REFUSES when any in-scope assembly's compiled dll is older than its source files — the runner would load the stale dll and report old tests as green. Pass true only when you knowingly want stale results.")] bool force = false)
    {
        Logger.Debug($"RunTests called, assembly_name={assembly_name}, fixture_name={fixture_name}, test_name={test_name}, category_name={category_name}, test_mode={test_mode}, force={force}");

        return await ExecuteAsync(async connection =>
        {
            var parameters = new RunTestsParameters
            {
                TestMode = test_mode.ToString().ToLowerInvariant(),
                AssemblyName = assembly_name,
                FixtureName = fixture_name,
                TestName = test_name,
                CategoryName = category_name,
                Force = force,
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
