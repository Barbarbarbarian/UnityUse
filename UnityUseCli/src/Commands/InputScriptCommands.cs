using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// usl command - Submit a USL sequence script (.usl timeline) for frame-driven execution
/// </summary>
public class UslCommand : UnityCommandBase
{
    public UslCommand() : base(
        name: "usl",
        description: "Run a USL sequence script (frame-driven input timeline; see usl_ref)",
        usage: "usl <file> [--code=<source>] [--timeout=N] [--wait] [--no-pause] [--delete-on-success] [--backend=auto|dispatch|injected]",
        detailDescription: @"Submit a .usl input script for frame-driven execution in Unity.

The script executes frame by frame (1-frame gap between lines, click spans
2 frames down->up). Submission parses synchronously — all syntax errors are
reported at once and the script does not start. Single-flight: only one
script at a time. A failing step stops the script by default (early-stop);
suffix a verb with '?' to tolerate failure on that line, '!' to require a
raycast hit. Coordinates are screen pixels, bottom-left origin — prefer
path targets (click Canvas/Panel/Btn); get_object returns screen_rect.

Examples:
  usl Temp/login.usl --wait
  usl --code=""click @Canvas/HUD/StartBtn""
  usl spam.usl --timeout=120 --no-pause",
        validator: args => args.Length > 0,
        action: ExecuteInputScript)
    {
    }

    private static void ExecuteInputScript(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var knownFlags = new HashSet<string> { "--code", "--timeout", "--wait", "--no-pause", "--delete-on-success", "--backend" };
        var boolFlags = new HashSet<string> { "--wait", "--no-pause", "--delete-on-success" };
        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null)
        {
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var paramDict = new Dictionary<string, object?>();
        if (positionals.Count > 0) paramDict["script_path"] = positionals[0];
        var code = GetFlag(flags, "--code");
        if (code != null) paramDict["code"] = code;
        if (int.TryParse(GetFlag(flags, "--timeout"), out var timeout)) paramDict["timeout_sec"] = timeout;
        if (flags.ContainsKey("--no-pause")) paramDict["pause_on_finish"] = false;
        if (flags.ContainsKey("--delete-on-success")) paramDict["delete_on_success"] = true;
        var backendPref = GetFlag(flags, "--backend");
        if (backendPref != null) paramDict["backend"] = backendPref;

        if (!paramDict.ContainsKey("script_path") && !paramDict.ContainsKey("code"))
        {
            WriteError("usl requires a script: <file> or --code=<source>");
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var wait = flags.ContainsKey("--wait");

        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = JsonSerializer.Serialize(paramDict, JsonOptions);
            var response = await connection.SendCommandAsync("run_usl", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            try
            {
                if (EmitRawJsonIfEnabled(response)) return;
                if (ProcessResponse(response)) return;

                using var doc = JsonDocument.Parse(response);
                if (!doc.RootElement.TryGetProperty("result", out var result))
                {
                    Console.WriteLine(response);
                    return;
                }

                if (!GetBoolProperty(result, "success"))
                {
                    // 解析错误：全量列出
                    if (result.TryGetProperty("parse_errors", out var errs) && errs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var e in errs.EnumerateArray())
                        {
                            var line = e.TryGetProperty("line", out var l) ? l.GetInt32() : 0;
                            var msg = e.TryGetProperty("message", out var m) ? m.GetString() : "";
                            var hint = e.TryGetProperty("hint", out var h) ? h.GetString() : null;
                            Console.WriteLine($"  L{line}: {msg}");
                            if (hint != null) Console.WriteLine($"      hint: {hint}");
                        }
                    }
                    WriteError(GetStringProperty(result, "error") ?? "run_usl failed", "unity");
                    ExitCodes.ExitWithCurrentCode();
                    return;
                }

                Console.WriteLine($"Started: {GetNum(result, "total_lines")} lines " +
                                  $"(backend: {GetStringProperty(result, "backend")})");
                Console.WriteLine($"Poll: usl_status | logs: --filter \"usl finished\"");
                Console.WriteLine($"Script: {GetStringProperty(result, "script_path") ?? "(inline code)"}");

                if (wait)
                {
                    // 简单轮询：同连接上查 status（CLI 单连接场景没有 MCP 的信号量问题）
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.Elapsed.TotalSeconds < 120)
                    {
                        await Task.Delay(300);
                        var statusResp = await connection.SendCommandAsync("usl_status", null);
                        if (statusResp == null) continue;
                        using var sd = JsonDocument.Parse(statusResp);
                        if (sd.RootElement.TryGetProperty("result", out var st))
                        {
                            var status = GetStringProperty(st, "status");
                            if (status is "completed" or "failed" or "aborted")
                            {
                                Console.WriteLine($"Final: {status} (reason: {GetStringProperty(st, "finished_reason")})");
                                if (st.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object)
                                {
                                    var line = errObj.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : 0;
                                    var msg = errObj.TryGetProperty("message", out var m) ? m.GetString() : null;
                                    if (msg != null) Console.WriteLine($"Error: L{line} {msg}");
                                }
                                if (status is "failed" or "aborted")
                                {
                                    // 2026-10-28 拍板：未完成（failed/aborted）即失败 unity=1，且补 stderr 信封
                                    var reason = GetStringProperty(st, "finished_reason");
                                    WriteError($"run_usl script {status}" +
                                               (reason != null ? $" (reason: {reason})" : "") +
                                               " — use usl_status / get_logs for details", "unity");
                                    ExitCodes.ExitWithCurrentCode();
                                }
                                return;
                            }
                        }
                    }
                    // 等待超时（2026-10-28 拍板）：timeout=5——脚本可能仍在跑，但 --wait 的目标未达成
                    WriteError("run_usl --wait timed out after 120s (script may still be running; poll usl_status)", "timeout");
                }
            }
            catch
            {
                Console.WriteLine(response);
            }
        });
    }

    private static string GetNum(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble().ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
            JsonValueKind.String => v.GetString() ?? "",
            _ => ""
        };
    }
}

/// <summary>
/// usl_status command - Query USL sequence script status
/// </summary>
public class UslStatusCommand : UnityCommandBase
{
    public UslStatusCommand() : base(
        name: "usl_status",
        description: "Query USL sequence script status (progress / final result)",
        usage: "usl_status",
        detailDescription: @"Returns the current input script state:
status (idle/running/completed/failed/aborted), current_line/total_lines,
finished_reason, error (four elements), failures (? downgraded warnings).",
        validator: args => true,
        action: ExecuteStatus)
    {
    }

    private static void ExecuteStatus(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("usl_status", null);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            if (EmitRawJsonIfEnabled(response)) return;
            if (ProcessResponse(response)) return;

            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var r))
            {
                Console.WriteLine($"Status:    {GetStringProperty(r, "status")}" +
                                  (GetStringProperty(r, "finished_reason") is { Length: > 0 } rr ? $" ({rr})" : ""));
                if (GetInt(r, "total_lines") > 0)
                    Console.WriteLine($"Progress:  line {GetInt(r, "current_line")}/{GetInt(r, "total_lines")}, " +
                                      $"{GetNum(r, "events_dispatched")} events, {GetNum(r, "elapsed_ms")}ms");
                if (r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object)
                {
                    Console.WriteLine($"Error:     L{GetInt(e, "line")} {GetStringProperty(e, "verb")}: {GetStringProperty(e, "message")}");
                    var ctx = GetStringProperty(e, "context");
                    if (ctx != null) Console.WriteLine($"Context:   {ctx}");
                    var remedy = GetStringProperty(e, "remedy");
                    if (remedy != null) Console.WriteLine($"Remedy:    {remedy}");
                }
                if (r.TryGetProperty("failures", out var f) && f.ValueKind == JsonValueKind.Array)
                    foreach (var item in f.EnumerateArray())
                        Console.WriteLine($"Failure:   {item.GetString()}");
            }
            else Console.WriteLine(response);
        });
    }

    private static string GetNum(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble().ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
            JsonValueKind.String => v.GetString() ?? "",
            _ => ""
        };
    }

    private static int GetInt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
}

/// <summary>
/// usl_abort command - Abort the running USL sequence script
/// </summary>
public class UslAbortCommand : UnityCommandBase
{
    public UslAbortCommand() : base(
        name: "usl_abort",
        description: "Abort the running input script (releases held inputs)",
        usage: "usl_abort",
        detailDescription: "Takes effect at the next frame boundary; held keys/buttons are released.",
        validator: args => true,
        action: ExecuteAbort)
    {
    }

    private static void ExecuteAbort(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("usl_abort", null);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }
            if (EmitRawJsonIfEnabled(response)) return;
            if (ProcessResponse(response)) return;

            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("result", out var r))
                Console.WriteLine($"{GetStringProperty(r, "status")}: {GetStringProperty(r, "message")}");
            else Console.WriteLine(response);
        });
    }
}
