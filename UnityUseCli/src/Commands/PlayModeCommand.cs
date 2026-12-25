using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// play_mode command - Enter/exit Unity Play mode (Editor only)
/// </summary>
public class PlayModeCommand : UnityCommandBase
{
    public PlayModeCommand() : base(
        name: "play_mode",
        alias: "play",
        description: "Enter/exit Play mode (Editor only; entering triggers a domain reload — pipe briefly disconnects; exiting does not)",
        usage: "play_mode [--action=enter|exit|toggle]",
        detailDescription: @"Switch Play mode in the Unity Editor.

Semantics: 'respond first, switch next frame'. The command returns a stub immediately;
the actual switch is scheduled via the pending-action queue. Entering Play mode triggers
a domain reload (the pipe disconnects briefly and reconnects); exiting does not
(verified on Unity 2022.3 — the pipe stays up unless something else reloads the domain).

Confirmation: the response carries a task_id that survives the reload it triggers — await
  await_log --since <response timestamp> --filter ""task completed id=<task_id>""
or query status --task-id <task_id>.",
        validator: _ => true,
        action: ExecutePlayMode)
    {
    }

    private static void ExecutePlayMode(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var knownFlags = new HashSet<string> { "--action" };
        var boolFlags = new HashSet<string>();
        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null)
        {
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var action = GetFlag(flags, "--action") ?? "toggle";

        // 先发送命令并立即释放连接——关键：等待轮询绝不能持有连接，
        // 管道服务器是单连接串行的，持有主连接会让所有轮询连接排队到超时
        string? status = null;
        string? targetMode = null;
        var sent = await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = JsonSerializer.Serialize(new { action }, JsonOptions);
            var response = await connection.SendCommandAsync("play_mode", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return false;
            }

            try
            {
                if (EmitRawJsonIfEnabled(response)) return true;
                if (ProcessResponse(response)) return false;

                using var doc = JsonDocument.Parse(response);
                if (doc.RootElement.TryGetProperty("result", out var result))
                {
                    status = GetStringProperty(result, "status");
                    targetMode = GetStringProperty(result, "mode");
                    var message = GetStringProperty(result, "message");
                    if (message != null) Console.WriteLine(message);
                    var taskId = GetStringProperty(result, "task_id");
                    var timestamp = GetStringProperty(doc.RootElement, "timestamp");
                    if (!string.IsNullOrEmpty(taskId) && !string.IsNullOrEmpty(timestamp))
                    {
                        Console.WriteLine($"Task: {taskId}");
                        Console.WriteLine($"Wait: UnityUse await_log --filter \"task completed id={taskId}\" --since \"{timestamp}\" --timeout 150");
                    }
                }
            }
            catch
            {
                Console.WriteLine(response);
                return false;
            }
            return true;
        });

    }

}