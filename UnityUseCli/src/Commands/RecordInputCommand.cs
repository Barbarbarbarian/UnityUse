using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// record_input command - Control UIS input recording (start/pause/resume/stop/discard/status)
/// </summary>
public class RecordInputCommand : UnityCommandBase
{
    public RecordInputCommand() : base(
        name: "record_input",
        alias: "rec",
        description: "Control input recording (record user input to a .uis script)",
        usage: "record_input <start|pause|resume|stop|discard|status> [--out=DIR]",
        detailDescription: @"Control the UIS input recorder.

Actions:
- start    Begin recording (play mode + Input System required)
- pause    Suspend capture (gap is NOT recorded — splice semantics)
- resume   Continue after pause
- stop     Finish and save to <dir>/recorded_<timestamp>.uis (default InputRecordings/);
           prints the generated script to stdout for immediate reuse
- discard  Finish without saving
- status   Current state, elapsed capture time, action count

Examples:
  record_input start
  record_input stop
  record_input stop --out=Temp",
        validator: args => args.Length > 0,
        action: ExecuteRecord)
    {
    }

    private static void ExecuteRecord(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var flags = ParseFlags(args, new HashSet<string> { "--out", "--dir" }, new HashSet<string>(), out var positionals);
        if (flags == null)
        {
            Environment.Exit(1);
            return;
        }

        var action = positionals.Count > 0 ? positionals[0] : "status";
        var paramDict = new Dictionary<string, object?> { ["action"] = action };
        var outDir = GetFlag(flags, "--out") ?? GetFlag(flags, "--dir");
        if (outDir != null) paramDict["output_path"] = outDir;

        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("record_input", JsonSerializer.Serialize(paramDict, JsonOptions));
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }
            if (EmitRawJsonIfEnabled(response)) return;
            if (ProcessResponse(response)) return;

            using var doc = JsonDocument.Parse(response);
            if (!doc.RootElement.TryGetProperty("result", out var r))
            {
                Console.WriteLine(response);
                return;
            }

            if (!GetBoolProperty(r, "success"))
            {
                WriteError(GetStringProperty(r, "error") ?? "record_input failed", "unity");
                Environment.Exit(1);
                return;
            }

            var state = GetStringProperty(r, "state") ?? "idle";
            switch (state)
            {
                case "idle" when action == "stop":
                {
                    Console.WriteLine($"Saved: {GetStringProperty(r, "output_path")}");
                    Console.WriteLine(GetStringProperty(r, "message"));
                    var script = GetStringProperty(r, "script");
                    if (script != null)
                    {
                        Console.WriteLine("────── script ──────");
                        Console.Write(script);
                        Console.WriteLine("────────────────────");
                    }
                    break;
                }
                default:
                    Console.WriteLine($"State:    {state}");
                    Console.WriteLine($"Elapsed:  {GetStringProperty(r, "elapsed_ms")}ms   " +
                                      $"actions: {GetStringProperty(r, "actions")}   frames: {GetStringProperty(r, "frames")}");
                    if (GetStringProperty(r, "output_path") is { Length: > 0 } p)
                        Console.WriteLine($"Output:   {p}");
                    break;
            }
        });
    }
}
