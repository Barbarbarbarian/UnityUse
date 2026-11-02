using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// click_ui command - Click a UI element via event dispatch
/// </summary>
public class ClickUiCommand : UnityCommandBase
{
    public ClickUiCommand() : base(
        name: "click_ui",
        alias: "click",
        description: "Click a UI element (event dispatch backend: raycast validation + pointer event sequence)",
        usage: "click_ui <path|--id=N> [--pos=x,y] [--button=left|right|middle] [--no-raycast] [--require-hit] [--real]",
        detailDescription: @"Click a uGUI element by path or instance id, or at an explicit screen position.

Backend: dispatch — computes the target's screen center, validates via EventSystem
raycast (reports what is on top / whether the target is blocked), then dispatches
PointerEnter/Down/Up/Click through ExecuteEvents. Works in Editor (edit + play mode)
and in built Players.

This exercises handler chains and raycast occlusion, but does NOT go through input
modules or drive Update-loop Input.mousePosition polling — use --real for the injected
backend (one USL Task spanning two frames; wait for task completed id=<task_id>).

Examples:
  click_ui ""Canvas/Panel/OKButton""
  click_ui --id=123456
  click_ui --pos=960,540
  click_ui ""Canvas/Item"" --button=right
  click_ui ""Canvas/Blocked"" --require-hit
  click_ui ""Canvas/PlayBtn"" --real",
        validator: args => args.Length > 0,
        action: ExecuteClickUi)
    {
    }

    private static void ExecuteClickUi(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var knownFlags = new HashSet<string>
            { "--id", "--pos", "--button", "--no-raycast", "--require-hit", "--real", "--space" };
        var boolFlags = new HashSet<string> { "--no-raycast", "--require-hit", "--real" };
        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null)
        {
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var paramDict = new Dictionary<string, object?>();

        if (positionals.Count > 0) paramDict["path"] = positionals[0];
        var clickIdStr = GetFlag(flags, "--id");
        if (clickIdStr != null)
        {
            if (!int.TryParse(clickIdStr, out var id))
            {
                WriteError($"Invalid value for --id: '{clickIdStr}' (expected an integer InstanceId; use a path positional for paths)");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            paramDict["instance_id"] = id;
        }

        var pos = GetFlag(flags, "--pos");
        if (!string.IsNullOrEmpty(pos))
        {
            var parts = pos!.Split(',');
            // InvariantCulture:数值点号在 fr/de 等区域是逗号,当前区域解析会拒绝 "960.5"
            if (parts.Length != 2 ||
                !float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var px) ||
                !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var py))
            {
                WriteError($"Invalid --pos format '{pos}'. Expected --pos=x,y (e.g. --pos=960,540)");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            paramDict["x"] = px;
            paramDict["y"] = py;
        }

        var button = GetFlag(flags, "--button");
        if (button != null) paramDict["button"] = button;
        if (flags.ContainsKey("--no-raycast")) paramDict["no_raycast"] = true;
        if (flags.ContainsKey("--require-hit")) paramDict["require_hit"] = true;
        if (flags.ContainsKey("--real")) paramDict["real"] = true;
        var space = GetFlag(flags, "--space");
        if (space != null) paramDict["space"] = space;

        if (!paramDict.ContainsKey("path") && !paramDict.ContainsKey("instance_id") && !paramDict.ContainsKey("x"))
        {
            WriteError("click_ui requires a target: <path>, --id=N, or --pos=x,y");
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = JsonSerializer.Serialize(paramDict, JsonOptions);
            var response = await connection.SendCommandAsync("click_ui", parameters);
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
                    WriteError(GetStringProperty(result, "error") ?? "click failed", "unity");
                    ExitCodes.ExitWithCurrentCode();
                    return;
                }

                Console.WriteLine($"Clicked: {GetStringProperty(result, "target_path")} " +
                                  $"at {FormatPos(result)} (backend: {GetStringProperty(result, "backend")})");
                var taskId = GetStringProperty(result, "task_id");
                var timestamp = GetStringProperty(doc.RootElement, "timestamp");
                if (!string.IsNullOrEmpty(taskId) && !string.IsNullOrEmpty(timestamp))
                    Console.WriteLine($"Task: {taskId} (wait: await_log --filter \"task completed id={taskId}\" --since \"{timestamp}\")");

                var raycastTop = GetStringProperty(result, "raycast_top_path");
                if (raycastTop != null)
                    Console.WriteLine($"Raycast top: {raycastTop}");

                var warning = GetStringProperty(result, "warning");
                if (warning != null)
                    Console.WriteLine($"Warning: {warning}");

                Console.WriteLine($"Handlers: {GetStringProperty(result, "handlers_invoked") ?? FormatHandlers(result)}");
            }
            catch
            {
                Console.WriteLine(response);
            }
        });
    }

    private static string FormatPos(JsonElement result)
    {
        if (result.TryGetProperty("screen_pos", out var pos) && pos.ValueKind == JsonValueKind.Array)
        {
            var items = pos.EnumerateArray().ToArray();
            if (items.Length == 2)
                return $"({items[0].GetSingle():F0},{items[1].GetSingle():F0})";
        }
        return "(?,?)";
    }

    private static string FormatHandlers(JsonElement result)
    {
        if (result.TryGetProperty("handlers_invoked", out var handlers) &&
            handlers.ValueKind == JsonValueKind.Array)
        {
            return string.Join(",", handlers.EnumerateArray().Select(h => h.GetString()));
        }
        return "-";
    }
}
