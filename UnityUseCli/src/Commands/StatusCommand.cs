using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// status command — one-shot read-only snapshot of the connected Unity instance: identity +
/// play/compile (Editor) or device/liveness (Player) + USL, collapsing what used to be a
/// 3-5 command improvised sequence. Sections differ by platform (documented behavior, not
/// absence). Three admission rules (2026-10-31 design): read-only (never triggers
/// compile/import/refresh), per-section degradation (a failing section sets its
/// *_unavailable field instead of failing the command — status is exactly what an agent
/// calls when it suspects the instance is in a weird state, so it must stay usable when
/// things are weird), and cheap.
/// </summary>
public class StatusCommand : UnityCommandBase
{
    public StatusCommand() : base(
        name: "status",
        description: "One-shot read-only snapshot: identity + play/compile (Editor) or device/liveness (Player) + USL",
        usage: "status",
        detailDescription: @"One-shot read-only snapshot of the connected Unity instance. Sections differ by platform:
- Editor: identity (unity version / scene / render pipeline / project path / interaction
  mode / run_in_background / package link) + play (is_paused / is_updating) + compile
  (the relational source-vs-dll mtime verdict refresh_assets carries — read it instead of
  hand-rolled wall-clock thresholds, see SKILL Top Gotcha #11) + usl.
- Player: identity (product / unity / scene / build path / log path) + device/platform
  (platform / device_model / operating_system / screen) + liveness (uptime_seconds for
  restart detection, is_focused — mobile backgrounding suspends the player for real) +
  persistent_data_path (where screenshots/files land) + usl.
Each section degrades independently (a failing section sets *_unavailable, never fails
the whole command). USL state for BOTH platforms lives in the usl section.",
        validator: _ => true,
        action: ExecuteStatus)
    {
    }

    private static void ExecuteStatus(string[] _)
    {
        ExecuteAsync().Wait();
    }

    private static async Task ExecuteAsync()
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("status", null);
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
                var root = doc.RootElement;
                if (root.TryGetProperty("result", out var result) &&
                    result.ValueKind == JsonValueKind.Object)
                {
                    RenderStatus(result);
                }
                else
                {
                    Console.WriteLine(response);
                }
            }
            catch
            {
                Console.WriteLine(response);
            }
        });
    }

    private static void RenderStatus(JsonElement r)
    {
        // Player 变体：身份节键名是 "player"，节集合按平台不同（无 compile/play 补充，多设备/存活面）
        if (r.TryGetProperty("player", out var pl) && pl.ValueKind == JsonValueKind.Object)
        {
            RenderPlayerStatus(pl, r);
            PrintUsl(r);
            return;
        }

        if (r.TryGetProperty("editor", out var ed) && ed.ValueKind == JsonValueKind.Object)
        {
            Console.WriteLine("== editor ==");
            WriteLineStr(ed, "unity_version", "unity");
            WriteLineStr(ed, "current_scene", "scene");
            WriteLineStr(ed, "render_pipeline", "pipeline");
            WriteLineStr(ed, "project_path", "project");
            WriteLineStr(ed, "editor_interaction_mode", "interaction_mode");
            WriteLineBool(ed, "run_in_background", "run_in_background");
            WriteLineBool(ed, "is_playing", "playing");
            if (ed.TryGetProperty("package_is_link", out var plink) &&
                (plink.ValueKind == JsonValueKind.True || plink.ValueKind == JsonValueKind.False))
            {
                var path = ed.TryGetProperty("package_path", out var pp) && pp.ValueKind == JsonValueKind.String
                    ? pp.GetString() : null;
                Console.WriteLine($"package: {(plink.GetBoolean() ? "link (junction/symlink)" : "plain import")}" +
                                  $"{(path != null ? $" at {path}" : "")}");
            }
        }

        Console.WriteLine("== play ==");
        WriteLineBool(r, "is_paused", "paused");
        WriteLineBool(r, "is_updating", "updating");

        if (r.TryGetProperty("compile_unavailable", out var cu) && cu.ValueKind == JsonValueKind.String)
        {
            Console.WriteLine("== compile ==");
            Console.WriteLine($"unavailable: {cu.GetString()}");
        }
        else if (r.TryGetProperty("compile", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            Console.WriteLine("== compile ==");
            WriteLineStr(c, "state", "state");
            if (c.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String)
                Console.WriteLine(n.GetString());
            PrintList(c, "stale_assemblies", "stale");
            PrintList(c, "never_assemblies", "never");
            PrintList(c, "failed_assemblies", "failed");
            WriteLineStr(c, "first_error", "first_error");
        }
        WriteLineBool(r, "compile_requested", "compile_requested");
        WriteLineBool(r, "compile_settling", "compile_settling");
        PrintUsl(r);
    }

    private static void RenderPlayerStatus(JsonElement pl, JsonElement r)
    {
        Console.WriteLine("== player ==");
        WriteLineStr(pl, "product_name", "product");
        WriteLineStr(pl, "unity_version", "unity");
        WriteLineStr(pl, "current_scene", "scene");
        WriteLineStr(pl, "project_path", "build");
        WriteLineStr(pl, "log_file_path", "log");
        WriteLineBool(pl, "run_in_background", "run_in_background");
        WriteLineBool(pl, "is_playing", "playing");
        Console.WriteLine("== device ==");
        WriteLineStr(r, "platform", "platform");
        WriteLineStr(r, "device_model", "device");
        WriteLineStr(r, "device_name", "name");
        WriteLineStr(r, "operating_system", "os");
        WriteLineStr(r, "screen_resolution", "screen");
        Console.WriteLine("== liveness ==");
        if (r.TryGetProperty("uptime_seconds", out var up) && up.ValueKind == JsonValueKind.Number)
            Console.WriteLine($"uptime_seconds: {up.GetDouble()}");
        WriteLineBool(r, "is_focused", "focused");
        WriteLineStr(r, "persistent_data_path", "persistent_data");
    }

    private static void PrintUsl(JsonElement r)
    {
        Console.WriteLine("== usl ==");
        if (r.TryGetProperty("usl_unavailable", out var uu) && uu.ValueKind == JsonValueKind.String)
        {
            Console.WriteLine($"unavailable: {uu.GetString()}");
        }
        else if (r.TryGetProperty("usl", out var us) && us.ValueKind == JsonValueKind.Object)
        {
            WriteLineStr(us, "status", "status");
            WriteLineStr(us, "finished_reason", "finished_reason");
            WriteLineStr(us, "script_path", "script");
            if (us.TryGetProperty("current_line", out var cl) && cl.ValueKind == JsonValueKind.Number &&
                us.TryGetProperty("total_lines", out var tl) && tl.ValueKind == JsonValueKind.Number)
                Console.WriteLine($"line: {cl.GetInt32()}/{tl.GetInt32()}");
            if (us.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.Object &&
                er.TryGetProperty("message", out var em) && em.ValueKind == JsonValueKind.String)
                Console.WriteLine($"error: {em.GetString()}");
        }
    }

    private static void WriteLineStr(JsonElement e, string prop, string label)
    {
        // 空串跳过（first_error / finished_reason 等空值字段不该产出空行噪音）
        if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String &&
            v.GetString() is { Length: > 0 } s)
            Console.WriteLine($"{label}: {s}");
    }

    private static void WriteLineBool(JsonElement e, string prop, string label)
    {
        if (e.TryGetProperty(prop, out var v) &&
            (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
            Console.WriteLine($"{label}: {v.GetBoolean()}");
    }

    private static void PrintList(JsonElement e, string prop, string label)
    {
        if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0)
        {
            var items = new List<string>();
            foreach (var it in v.EnumerateArray()) items.Add(it.GetString() ?? "");
            Console.WriteLine($"{label}: {string.Join(", ", items)}");
        }
    }
}
