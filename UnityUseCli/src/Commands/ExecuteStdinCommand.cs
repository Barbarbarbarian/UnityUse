using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// execute_stdin command - Execute UCMD code piped via stdin.
/// 人类临时调试最顺手的形态（Get-Content -Raw code.ucmd | unity_use execute_stdin），
/// 也适合任何想避开命令行转义的调用方。与 execute_code 同一执行语义。
/// </summary>
public class ExecuteStdinCommand : UnityCommandBase
{
    public ExecuteStdinCommand() : base(
        name: "execute_stdin",
        description: "Execute UCMD code read from stdin (pipe form of execute_code)",
        usage: "execute_stdin [--context <path>] [--args <json> | --args-file <path>] [--timeout=SEC] < code",
        detailDescription: @"Reads UCMD code from stdin and executes it — identical semantics to
execute_code (same executor, object limit, PARTIAL_RESULTS hint, error
line/column relative to the passed code). Ideal for humans: pipe a script
file without copying it into the Unity project, and for callers that want to
avoid command-line escaping entirely.

Only runs with redirected (piped) stdin; an interactive terminal would block
forever waiting for EOF.

--timeout=SEC overrides the client-side wait (seconds, 1-3600, default 30). The editor
BLOCKS while the script runs synchronously — this only extends how long the client waits.

Examples:
- Get-Content -Raw probe.ucmd | unity_use execute_stdin
- type probe.ucmd | unity_use execute_stdin
- echo 'log(1 + 2);' | unity_use execute_stdin",
        validator: args => true,
        action: ExecuteStdin)
    {
    }

    private static void ExecuteStdin(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--context", "--context_object_path",
            "--args", "--args-file", "--args_file",
            "--timeout"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        if (!Console.IsInputRedirected)
        {
            WriteError("execute_stdin reads piped stdin, but stdin is an interactive terminal. " +
                       "Pipe the code instead (e.g. 'Get-Content -Raw code.ucmd | unity_use execute_stdin') " +
                       "or use 'execute_code --code-b64'.");
            return;
        }

        var code = Console.In.ReadToEnd();
        if (string.IsNullOrWhiteSpace(code))
        {
            WriteError("stdin was empty — nothing to execute");
            return;
        }

        string? contextPath = GetFlag(flags, "--context", "--context_object_path");
        string? argsFile = GetFlag(flags, "--args-file", "--args_file");
        string? argsJson = GetFlag(flags, "--args");
        var timeoutMs = ParseTimeoutFlagMs(GetFlag(flags, "--timeout"));
        if (timeoutMs < 0) return;

        Dictionary<string, object>? scriptArgs = null;
        if (!string.IsNullOrEmpty(argsFile))
        {
            try
            {
                argsJson = File.ReadAllText(argsFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                WriteError($"Failed to read --args-file '{argsFile}': {ex.Message}");
                return;
            }
        }
        if (!string.IsNullOrEmpty(argsJson))
        {
            try
            {
                scriptArgs = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson);
            }
            catch (System.Text.Json.JsonException ex)
            {
                WriteError($"Invalid JSON for --args: {ex.Message}");
                return;
            }
        }

        ExecuteAsync(code, contextPath, scriptArgs, timeoutMs).Wait();
    }

    private static async Task ExecuteAsync(string code, string? contextPath, Dictionary<string, object>? args, int timeoutMs)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ExecuteCodeParameters
            {
                Code = code,
                ContextObjectPath = contextPath,
                Args = args
            };

            var response = await connection.SendCommandAsync("execute_code", parameters, timeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            ExecuteScriptCommand.PrintScriptResult(response);
        });
    }
}
