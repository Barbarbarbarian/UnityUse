using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// scan_test command - Scan for NUnit tests in the project (async stub, results via get_logs)
/// </summary>
public class ScanTestCommand : UnityCommandBase
{
    public ScanTestCommand() : base(
        name: "scan_test",
        description: "Scan for EditMode NUnit tests (async — returns stub; poll get_logs for results)",
        usage: "scan_test [--assembly=NAME] [--category=NAME] [--test-mode=edit|play|both]",
        detailDescription: @"Scan for NUnit tests asynchronously. Returns a stub immediately with a timestamp.

Scanning runs on the next editor frame via Unity's TestRunnerApi (frame-driven async).
When scanning completes, a marker is written to the Unity Console log:
  [UnityUse] ===== scan_test finished: {""assemblies"":[...],""total_test_count"":N} =====

Use get_logs --since <timestamp> --filter ""scan_test finished"" to poll for results.

Parameters (all optional):
- assembly:   Filter by assembly name (e.g., ""MyGame.Tests"", without .dll suffix)
- category:   Filter by NUnit [Category] attribute
- test-mode:  Test modes to scan: ""edit"" (default), ""play"", or ""both""
              Note: PlayMode scan does not enter PlayMode — it only discovers test metadata.

Each assembly in the result includes a test_mode field (""edit"" or ""play"").
Full qualified names (full_name) can be used directly with run_tests --fixture or --test.",
        validator: args => true,
        action: ExecuteScanTests)
    {
    }

    private static void ExecuteScanTests(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--assembly", "--category", "--test-mode"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        var assemblyName = GetFlag(flags, "--assembly");
        var categoryName = GetFlag(flags, "--category");
        var testMode = GetFlag(flags, "--test-mode") ?? "edit";

        ExecuteAsync(assemblyName, categoryName, testMode).Wait();
    }

    private static async Task ExecuteAsync(string? assemblyName, string? categoryName, string testMode)
    {
        await ExecuteWithConnectionAsync(async connection =>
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
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintScanTestsResult(response);
        });
    }

    private static void PrintScanTestsResult(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (CheckAndWriteError(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var result) ||
                result.ValueKind != JsonValueKind.Object) return;

            var status = GetStringProperty(result, "status") ?? "";
            var message = GetStringProperty(result, "message") ?? "";
            var timestamp = GetStringProperty(result, "timestamp") ?? "";

            if (status == "error")
            {
                WriteError(message, "unity");
                return;
            }

            Console.WriteLine(message);

            if (!string.IsNullOrEmpty(timestamp))
            {
                Console.WriteLine($"timestamp: {timestamp}");
                Console.WriteLine($"(poll with: get_logs --since \"{timestamp}\" --filter \"scan_test finished\")");
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }
}

/// <summary>
/// run_tests command - Run EditMode NUnit tests (async stub, results via get_logs)
/// </summary>
public class RunTestsCommand : UnityCommandBase
{
    public RunTestsCommand() : base(
        name: "run_tests",
        description: "Run EditMode NUnit tests (async — returns stub; poll get_logs for results)",
        usage: "run_tests [--assembly=NAME] [--fixture=NAME] [--test=NAME] [--category=NAME] [--include-tool-tests] [--force]",
        detailDescription: @"Run EditMode NUnit tests asynchronously. Returns a stub immediately with a timestamp.

Tests execute on the next editor frame via EditorApplication.delayCall.
When tests complete, a marker is written to the Unity Console log:
  [UnityUse] ===== run_tests finished: {""passed"":N,""failed"":M,...} =====

Use get_logs --since <timestamp> --filter ""run_tests finished"" to poll for results.

Default scope: a bare run_tests (no filters) EXCLUDES the tool package's own test
assemblies — you run YOUR project's tests, not the tool's (the marker carries a note
line when exclusion applies). Pass --include-tool-tests to run everything. Explicit
--assembly/--fixture/--test/--category is taken as informed choice and never filtered.

Parameters (all optional — omitting runs project-side EditMode tests):
- assembly: Filter by assembly name (e.g., ""MyGame.Tests"")
- fixture:  Filter by fixture full qualified name (e.g., ""MyGame.PlayerTests"")
- test:     Filter by exact test full qualified name
- category: Filter by NUnit [Category] attribute
- include-tool-tests: also run the tool package's own tests (boolean, =true/=false/=1/=0)
- force:    Skip BOTH fake-green guards (boolean). By default the run refuses when the
  target assembly failed to compile, or when its compiled dll is older than its source
  files — in both cases the runner would silently run stale/missing tests and report
  them green. Pass --force only when you knowingly want that.

Note: run_tests refuses to start while the active scene has unsaved changes (Unity's
test runner would pop a BLOCKING save dialog) — save or discard the scene first.

PlayMode tests are NOT currently supported (Unity domain reload causes callback loss).",
        validator: args => true,
        action: ExecuteRunTests)
    {
    }

    private static void ExecuteRunTests(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--assembly", "--fixture", "--test", "--category", "--include-tool-tests", "--force"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-tool-tests", "--force"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        var assemblyName = GetFlag(flags, "--assembly");
        var fixtureName = GetFlag(flags, "--fixture");
        var testName = GetFlag(flags, "--test");
        var categoryName = GetFlag(flags, "--category");
        var includeToolTests = GetBoolFlag(flags, "--include-tool-tests");
        var force = GetBoolFlag(flags, "--force");

        ExecuteAsync(assemblyName, fixtureName, testName, categoryName, includeToolTests, force).Wait();
    }

    private static async Task ExecuteAsync(
        string? assemblyName, string? fixtureName,
        string? testName, string? categoryName, bool includeToolTests, bool force)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new RunTestsParameters
            {
                TestMode = "edit",
                AssemblyName = assemblyName,
                FixtureName = fixtureName,
                TestName = testName,
                CategoryName = categoryName,
                IncludeToolTests = includeToolTests,
                Force = force,
            };

            var response = await connection.SendCommandAsync("run_tests", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintRunTestsResult(response);
        });
    }

    private static void PrintRunTestsResult(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (CheckAndWriteError(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var result) ||
                result.ValueKind != JsonValueKind.Object) return;

            var status = GetStringProperty(result, "status") ?? "";
            var message = GetStringProperty(result, "message") ?? "";
            var timestamp = GetStringProperty(result, "timestamp") ?? "";

            if (status == "error")
            {
                WriteError(message, "unity");
                return;
            }

            Console.WriteLine(message);

            if (!string.IsNullOrEmpty(timestamp))
            {
                Console.WriteLine($"timestamp: {timestamp}");
                Console.WriteLine($"(poll with: get_logs --since \"{timestamp}\" --filter \"run_tests finished\")");
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }
}
