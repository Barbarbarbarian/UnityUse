using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// fill_input_field command - Fill an input field's text (arrange semantics)
/// </summary>
public class FillInputFieldCommand : UnityCommandBase
{
    public FillInputFieldCommand() : base(
        name: "fill_input_field",
        alias: "fill",
        description: "Fill an input field's text (TMP_InputField / InputField, arrange semantics)",
        usage: "fill_input_field <path|--id=N> --value=<text> [--submit]",
        detailDescription: @"Fill a TMP_InputField or UnityEngine.UI.InputField by path or instance id.

Semantics: arrange — programmatic assignment bypasses character validation and
length limits. Use it to set up ""field already has this value"" preconditions;
do NOT use it to test how the game handles typed input (that requires the future
input-script 'type' verb).

Events: assignment fires onValueChanged; onEndEdit/onSubmit do NOT fire from
assignment — pass --submit to also fire them (needed when the game commits the
value on end-edit / Enter). Filling an identical value is a no-op
(value_changed=false, no events).

Examples:
  fill_input_field ""Canvas/Dialog/NameField"" --value=""Player One""
  fill_input_field --id=123456 --value=""hello"" --submit",
        validator: args => args.Length > 0,
        action: ExecuteFill)
    {
    }

    private static void ExecuteFill(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var knownFlags = new HashSet<string> { "--id", "--value", "--submit" };
        var boolFlags = new HashSet<string> { "--submit" };
        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null)
        {
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var paramDict = new Dictionary<string, object?>();

        if (positionals.Count > 0) paramDict["path"] = positionals[0];
        var fillIdStr = GetFlag(flags, "--id");
        if (fillIdStr != null)
        {
            if (!int.TryParse(fillIdStr, out var id))
            {
                WriteError($"Invalid value for --id: '{fillIdStr}' (expected an integer InstanceId; use a path positional for paths)");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            paramDict["instance_id"] = id;
        }

        var value = GetFlag(flags, "--value");
        if (value == null)
        {
            WriteError("--value=<text> is required");
            ExitCodes.ExitWithCurrentCode();
            return;
        }
        paramDict["value"] = value;

        if (flags.ContainsKey("--submit")) paramDict["submit"] = true;

        if (!paramDict.ContainsKey("path") && !paramDict.ContainsKey("instance_id"))
        {
            WriteError("fill_input_field requires a target: <path> or --id=N");
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = JsonSerializer.Serialize(paramDict, JsonOptions);
            var response = await connection.SendCommandAsync("fill_inputfield", parameters);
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

                var success = GetBoolProperty(result, "success");
                if (!success)
                {
                    WriteError(GetStringProperty(result, "error") ?? "fill failed", "unity");
                    ExitCodes.ExitWithCurrentCode();
                    return;
                }

                if (!GetBoolProperty(result, "value_changed"))
                {
                    Console.WriteLine($"No change: {GetStringProperty(result, "target_path")} " +
                                      $"already had this value (no events fired)");
                    return;
                }

                Console.WriteLine($"Filled: {GetStringProperty(result, "target_path")} " +
                                  $"(type: {GetStringProperty(result, "field_type")}, " +
                                  $"was: {GetStringProperty(result, "previous_value") ?? "''"})");

                Console.WriteLine($"Events: {GetStringProperty(result, "events_fired") ?? FormatEvents(result)}");

                var note = GetStringProperty(result, "note");
                if (note != null)
                    Console.WriteLine($"Note: {note}");
            }
            catch
            {
                Console.WriteLine(response);
            }
        });
    }

    private static string FormatEvents(JsonElement result)
    {
        if (result.TryGetProperty("events_fired", out var events) && events.ValueKind == JsonValueKind.Array)
        {
            return string.Join(",", events.EnumerateArray().Select(e => e.GetString()));
        }
        return "-";
    }
}
