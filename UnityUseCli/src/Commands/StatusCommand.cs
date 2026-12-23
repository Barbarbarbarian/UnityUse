using System.Text.Json;
using UnityUse.Cli.CliFramework;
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
        description: "One-shot read-only snapshot, or query asynchronous tasks by Task ID",
        usage: "status [--task-id ID | --tasks]",
        detailDescription: @"One-shot read-only snapshot of the connected Unity instance. Sections differ by platform:
- Editor: identity (unity version / scene / render pipeline / project path / interaction
  mode / run_in_background / package link + the UnityUse package version — a version-skew
  line flags it when it differs from this CLI's version: align by updating the older side)
  + play (is_paused /
  is_updating) + compile
  (the relational source-vs-dll mtime verdict refresh_assets carries — read it instead of
  hand-rolled wall-clock thresholds, see SKILL Top Gotcha #11) + usl.
- Player: identity (product / unity / scene / build path / log path) + device/platform
  (platform / device_model / operating_system / screen) + liveness (uptime_seconds for
  restart detection, is_focused — mobile backgrounding suspends the player for real) +
  persistent_data_path (where screenshots/files land) + usl.
Each section degrades independently (a failing section sets *_unavailable, never fails
the whole command). USL state for BOTH platforms lives in the usl section.

Task selectors:
- status --task-id <id>  returns one task, including its terminal result when retained.
- status --tasks         lists active and recent tasks; useful when the initial stub response was lost.
Task IDs are the only agent-facing lifecycle handles; wire request IDs stay internal.",
        validator: _ => true,
        action: ExecuteStatus)
    {
    }

    private static void ExecuteStatus(string[] args)
    {
        var flags = ParseFlags(args,
            new HashSet<string> { "--task-id", "--tasks" },
            new HashSet<string> { "--tasks" },
            out var positionals);
        if (flags == null) return;

        var taskId = GetFlag(flags, "--task-id");
        var listTasks = flags.ContainsKey("--tasks");
        if (positionals.Count > 0 || (taskId != null && listTasks))
        {
            WriteError("Usage: status [--task-id ID | --tasks]", "cli");
            return;
        }
        if (taskId != null && taskId.Length == 0)
        {
            WriteError("--task-id requires a non-empty Task ID", "cli");
            return;
        }

        string? parametersJson = null;
        if (taskId != null) parametersJson = JsonSerializer.Serialize(new { task_id = taskId }, JsonOptions);
        else if (listTasks) parametersJson = JsonSerializer.Serialize(new { tasks = true }, JsonOptions);
        ExecuteAsync(parametersJson).Wait();
    }

    private static async Task ExecuteAsync(string? parametersJson)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var response = await connection.SendCommandAsync("status", parametersJson);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            try
            {
                // NU-192：真代差时在 --json 文档上补两字段（cli_version / version_skew）——
                // 同版与不可比（Player、旧包缺 package_version）保持零新增输出
                if (CliOptions.JsonMode)
                {
                    var injected = InjectVersionSkew(response);
                    if (injected != null)
                    {
                        Console.WriteLine(injected);
                        return;
                    }
                }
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

    /// <summary>
    /// NU-192：--json 文档的代差补注。只在「成功响应 + 编辑器变体 + package_version 在场
    /// 且与 CLI 版本不等」时触发：在根对象末尾追加 cli_version 与 version_skew 两个字段。
    /// 同版 / 不可比（Player、旧包缺字段）→ 零新增（「同版零新增输出」对两种模式同构）。
    /// 字符串拼接而非重序列化：原文档字节原样保留，TS 引擎做同一拼接即可逐字节一致；
    /// 冒号后带空格的形态与 version 命令的输出一致（golden 归一化规则按该形态匹配）。
    /// </summary>
    private static string? InjectVersionSkew(string response)
    {
        try
        {
            using var doc = JsonDocument.Parse(response);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object) return null;
            if (!result.TryGetProperty("editor", out var ed) || ed.ValueKind != JsonValueKind.Object) return null;
            if (!ed.TryGetProperty("package_version", out var pv) || pv.ValueKind != JsonValueKind.String ||
                pv.GetString() is not { Length: > 0 } pkg || pkg == CliFramework.CliVersion.Version)
                return null;

            var trimmed = response.TrimEnd();
            if (!trimmed.EndsWith("}")) return null;
            return trimmed[..^1] +
                   $", \"cli_version\": \"{CliFramework.CliVersion.Version}\", \"version_skew\": true}}";
        }
        catch (JsonException)
        {
            return null; // 非常规信封：交给原样输出路径
        }
    }

    private static void RenderStatus(JsonElement r)
    {
        if (r.TryGetProperty("task", out var task) && task.ValueKind == JsonValueKind.Object)
        {
            RenderTask(task);
            return;
        }
        if (r.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tasks.EnumerateArray()) RenderTask(item);
            if (tasks.GetArrayLength() == 0) Console.WriteLine("No active or recent tasks.");
            return;
        }
        if (r.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.False)
        {
            Console.WriteLine("Task not found or no longer retained.");
            return;
        }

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
                // NU-129：包版本与 CLI 的 version 并报，可对出「CLI 已更新、工程里的包还是旧版」
                var pkgVersion = ed.TryGetProperty("package_version", out var pv) && pv.ValueKind == JsonValueKind.String &&
                                 !string.IsNullOrEmpty(pv.GetString())
                    ? $" v{pv.GetString()}" : "";
                Console.WriteLine($"package: {(plink.GetBoolean() ? "link (junction/symlink)" : "plain import")}" +
                                  $"{(path != null ? $" at {path}" : "")}{pkgVersion}");
                // NU-192：代差是行为怪异的第一嫌疑（新命令不存在、新 hint 不出现、协议行为
                // 不一致）——agent 不会主动对数，并排展示之外主动比一次。只报「不等」，
                // 不判方向（prerelease/build 元数据解析有坑，v1 裁决）
                if (pv.ValueKind == JsonValueKind.String && pv.GetString() is { Length: > 0 } pkg &&
                    pkg != CliFramework.CliVersion.Version)
                {
                    Console.WriteLine($"version skew: CLI {CliFramework.CliVersion.Version} vs package {pkg} — " +
                                      "align by updating the older side (CLI: release page; package: UPM/archive)");
                }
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
            PrintList(c, "blocked_assemblies", "blocked (not compiled this round — upstream failed, fix the failed ones first)");
            WriteLineStr(c, "first_error", "first_error");
        }
        WriteLineBool(r, "compile_requested", "compile_requested");
        WriteLineBool(r, "compile_settling", "compile_settling");
        PrintUsl(r);
    }

    private static void RenderTask(JsonElement task)
    {
        WriteLineStr(task, "task_id", "task");
        WriteLineStr(task, "kind", "kind");
        WriteLineStr(task, "status", "status");
        WriteLineStr(task, "phase", "phase");
        WriteLineStr(task, "scheduled_at", "scheduled");
        WriteLineStr(task, "started_at", "started");
        WriteLineStr(task, "completed_at", "completed");
        if (task.TryGetProperty("result", out var result) && result.ValueKind != JsonValueKind.Null)
            Console.WriteLine($"result: {result.GetRawText()}");
        if (task.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            Console.WriteLine($"error: {error.GetRawText()}");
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
            WriteLineStr(us, "task_id", "task");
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
