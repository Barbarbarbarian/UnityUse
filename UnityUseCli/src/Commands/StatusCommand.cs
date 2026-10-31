using System.Text.Json;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// status command — one-shot read-only snapshot of the connected editor: identity + play +
/// compile verdict + USL, collapsing what used to be a 3-5 command improvised sequence.
/// Three admission rules (2026-10-31 design): read-only (never triggers compile/import/refresh),
/// per-section degradation (a failing section sets its *_unavailable field instead of failing
/// the command — status is exactly what an agent calls when it suspects the editor is in a
/// weird state, so it must stay usable when things are weird), and cheap. Editor-only
/// (Players don't compile; USL is experimental) — Player connections get unknown-command.
/// </summary>
public class StatusCommand : UnityCommandBase
{
    public StatusCommand() : base(
        name: "status",
        description: "One-shot read-only editor snapshot: identity + play + compile verdict + USL",
        usage: "status",
        detailDescription: @"One-shot read-only snapshot of the connected editor. Sections:
- editor: unity version / scene / render pipeline / project path / interaction mode /
  run_in_background / package link form (is_playing included here)
- play: is_paused / is_updating (is_playing lives in the editor section)
- compile: the same relational source-vs-dll mtime verdict refresh_assets carries
  (state: up_to_date | stale | never | failed + note); plus compile_requested /
  compile_settling from the compile gate. Read this instead of hand-rolled
  wall-clock thresholds (see refresh_assets docs / SKILL Top Gotcha #11).
- usl: usl_status snapshot (experimental tier); unavailable reason on failure.
Each section degrades independently (a failing section sets *_unavailable, never
fails the whole command). Editor-only — Player connections get unknown-command.",
        validator: _ => true,
        action: Execute)
    {
    }

    private static void Execute(string[] _)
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
            if (ed.TryGetProperty("package_is_link", out var pl) &&
                (pl.ValueKind == JsonValueKind.True || pl.ValueKind == JsonValueKind.False))
            {
                var path = ed.TryGetProperty("package_path", out var pp) && pp.ValueKind == JsonValueKind.String
                    ? pp.GetString() : null;
                Console.WriteLine($"package: {(pl.GetBoolean() ? "link (junction/symlink)" : "plain import")}" +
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
