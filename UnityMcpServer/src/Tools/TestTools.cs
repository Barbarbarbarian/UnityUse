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
     Description("Scan NUnit tests in the project (asynchronous, returns a task_id immediately). Wait for 'task completed id=<task_id>' or query status(task_id=...). The legacy scan_test finished marker still carries the structured tree (assemblies → fixtures → tests); each assembly is annotated with test_mode (edit/play), and full_name values feed run_tests filters.")]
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
     Description("Run EditMode NUnit tests (asynchronous, returns a task_id immediately). Wait for 'task completed id=<task_id>' or query status(task_id=...). NUnit test failures still complete the Task; infrastructure failures (compile ledger, stale dll, settle timeout, start failure) terminate as failed. The legacy run_tests finished marker carries full failure details. PlayMode is not supported.")]
    public async Task<string> RunTests(
        [Description("Filter by assembly (without the .dll suffix)")] string? assembly_name = null,
        [Description("Filter by fixture (fully qualified class name, e.g. MyGame.PlayerTests)")] string? fixture_name = null,
        [Description("Filter to a specific test case (fully qualified name)")] string? test_name = null,
        [Description("Filter by NUnit [Category]")] string? category_name = null,
        [Description("Test mode: edit (default) / play (not yet supported, returns an error) / both")] TestExecutionMode test_mode = TestExecutionMode.Edit,
        [Description("Skip the dll-freshness guard (D9-R1): by default the run REFUSES when any in-scope assembly's compiled dll is older than its source files — the runner would load the stale dll and report old tests as green. Pass true only when you knowingly want stale results.")] bool force = false,
        [Description("Include the UnityUse tool package's own test assemblies (UnityMcp.Runtime.Tests / UnityMcp.Editor.Tests); default false — they are excluded unless asked")] bool include_tool_tests = false)
    {
        Logger.Debug($"RunTests called, assembly_name={assembly_name}, fixture_name={fixture_name}, test_name={test_name}, category_name={category_name}, test_mode={test_mode}, force={force}, include_tool_tests={include_tool_tests}");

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
                IncludeToolTests = include_tool_tests,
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
