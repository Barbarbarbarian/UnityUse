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
        usage: "usl <file> [--code=<source>] [--timeout=N] [--no-pause] [--delete-on-success] [--backend=auto|dispatch|injected]",
        detailDescription: @"Submit a .usl input script for frame-driven execution in Unity.

One accepted run = one task_id (repeat and steps never create sub-Tasks). Wait for
'task completed id=<task_id>' since the response timestamp, or query status --task-id.
Domain reload terminates the run as cancelled/domain_reload (no step resume).

The script executes frame by frame (1-frame gap between lines, click spans
2 frames down->up). Submission parses synchronously — all syntax errors
are reported at once and the script does not start. Single-flight: only one
script at a time. A failing step stops the script by default (early-stop);
suffix a verb with '?' to tolerate failure on that line, '!' to require a
raycast hit. Coordinates are screen pixels, bottom-left origin — prefer
path targets (click Canvas/Panel/Btn); get_object returns screen_rect.

Examples:
  usl Temp/login.usl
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
        var knownFlags = new HashSet<string> { "--code", "--timeout", "--no-pause", "--delete-on-success", "--backend" };
        var boolFlags = new HashSet<string> { "--no-pause", "--delete-on-success" };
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
                var taskId = GetStringProperty(result, "task_id");
                var timestamp = GetStringProperty(doc.RootElement, "timestamp");
                if (!string.IsNullOrEmpty(taskId) && !string.IsNullOrEmpty(timestamp))
                {
                    Console.WriteLine($"Task: {taskId}");
                    Console.WriteLine($"Wait: UnityUse await_log --filter \"task completed id={taskId}\" --since \"{timestamp}\"");
                }
                Console.WriteLine($"Script: {GetStringProperty(result, "script_path") ?? "(inline code)"}");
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
            {
                Console.WriteLine($"{GetStringProperty(r, "status")}: {GetStringProperty(r, "message")}");
                var taskId = GetStringProperty(r, "task_id");
                if (!string.IsNullOrEmpty(taskId))
                    Console.WriteLine($"Task: {taskId}");
            }
            else Console.WriteLine(response);
        });
    }
}
