using System.Text;
using System.Text.Json;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// execute_code command - Execute inline UCMD code (no script file round-trip).
/// 2026-10：评测实证探针/验证类调用占 ~60% 且全是 1-3 行短脚本——文件形态迫使
/// agent 每次"写文件→执行"两次调用，还带来 Temp 垃圾与 --delete-on-success 陷阱。
/// 内联形态与 execute_script 走同一执行器（对象上限/PARTIAL_RESULTS/错误行号相对传入代码）。
/// </summary>
public class ExecuteCodeCommand : UnityCommandBase
{
    public ExecuteCodeCommand() : base(
        name: "execute_code",
        description: "Execute inline UCMD code (no script file needed)",
        usage: "execute_code [--code <code> | --code-b64 <base64>] [--context <path>] [--args <json> | --args-file <path>] [--timeout=SEC]",
        detailDescription: @"Execute inline UCMD code — same executor and semantics as execute_script
(object-creation limit, PARTIAL_RESULTS hint, error line/column relative to the
passed code), minus everything file-specific: no path sandbox (code never
touches the filesystem), no --delete-on-success, no Temp/ERROR copy.

Payload forms:
- --code <code>           single-line code. CAVEAT: Windows command-line parsing
  (CommandLineToArgvW) consumes backslashes before quotes — code containing
  quotes needs heavy escaping. Prefer --code-b64 or execute_stdin for
  multi-line / quote-bearing / non-ASCII code.
- --code-b64 <base64>     UTF-8 base64 of the code (decoded client-side; the
  mainstay form for multi-line and Unicode payloads — zero shell escaping).
- a bare positional argument is also accepted as inline code.

Timeout:
- --timeout=SEC  client-side wait for this call (seconds, 1-3600, default 30). The editor
  BLOCKS while the script runs synchronously — this only extends how long the client
  waits. For longer jobs sink the async work into package Editor code + poll a log marker.

Audit trail: inline code has no disk trail; the Unity console echoes the code
on every execution (success and failure, truncated to ~500 chars) — fetchable
via get_logs --filter ""execute_code"".

Examples:
- unity_use execute_code --code 'log(1 + 2);'
- unity_use execute_code --code-b64 <base64>
- unity_use execute_code 'var v = 3; return v * 2;'   # positional form",
        validator: args => args.Length >= 1,
        action: ExecuteCode)
    {
    }

    private static void ExecuteCode(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Usage: execute_code [--code <code> | --code-b64 <base64>] [--context <path>] [--args <json> | --args-file <path>]");
            Console.WriteLine("         execute_code --code-b64 <base64>   # multi-line / quotes / Unicode — no shell escaping");
            Console.WriteLine("         Get-Content -Raw code.ucmd | unity_use execute_stdin   # pipe a file");
            return;
        }

        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--code", "--code-b64", "--code_b64",
            "--context", "--context_object_path",
            "--args", "--args-file", "--args_file",
            "--timeout"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? code = GetFlag(flags, "--code");
        string? codeB64 = GetFlag(flags, "--code-b64", "--code_b64");
        // 裸位置参数也接受为内联代码（探针场景最顺手）
        if (code == null && positionals.Count > 0)
            code = positionals[0];

        string? contextPath = GetFlag(flags, "--context", "--context_object_path");
        string? argsFile = GetFlag(flags, "--args-file", "--args_file");
        string? argsJson = GetFlag(flags, "--args");
        var timeoutMs = ParseTimeoutFlagMs(GetFlag(flags, "--timeout"));
        if (timeoutMs < 0) return;

        if (codeB64 != null)
        {
            try
            {
                // 容忍换行包裹的 base64；与 --code 同时给出时 b64 优先（不可逆形态更可信）
                code = Encoding.UTF8.GetString(Convert.FromBase64String(CleanBase64(codeB64)));
            }
            catch (FormatException ex)
            {
                WriteError($"Invalid --code-b64 payload: {ex.Message}");
                return;
            }
        }

        if (string.IsNullOrEmpty(code))
        {
            WriteError("Missing code: pass --code, --code-b64, or a positional argument (or pipe to execute_stdin)");
            return;
        }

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
                scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson);
            }
            catch (JsonException)
            {
                try
                {
                    var normalized = ExecuteScriptCommand.NormalizeJsonArgs(argsJson);
                    scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(normalized);
                }
                catch (JsonException ex)
                {
                    WriteError($"Invalid JSON for --args: {ex.Message}");
                    WriteError($"Received: {argsJson}");
                    return;
                }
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

    /// <summary>base64 里的换行/空格是复制粘贴的常见污染，解码前清掉。</summary>
    private static string CleanBase64(string b64) => new string(b64.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
