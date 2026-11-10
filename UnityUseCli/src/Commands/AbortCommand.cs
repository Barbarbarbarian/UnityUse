using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// abort command - cancel an asynchronous task (any kind) by task_id
/// </summary>
public class AbortCommand : UnityCommandBase
{
    public AbortCommand() : base(
        name: "abort",
        description: "Cancel a task by task_id (USL runs abort for real; queued intents are removed; mid-flight work is honestly refused)",
        usage: "abort [task_id]",
        detailDescription: @"Cancel the task identified by task_id. Without an argument, aborts the
currently running USL script (single-flight: at most one exists).

What abort can and cannot do (reported honestly per task):
- run_usl          -> really aborts at the next frame boundary; held inputs released
- queued intents   -> removed from the queue before starting; terminal state 'cancelled'
                      (error.type=aborted_by_user) + abort marker naming the task
- already running  -> REFUSED: compiles/tests/screenshot runs cannot be cancelled
                      mid-flight (Unity exposes no way); they finish on their own —
                      await 'task completed id=<task_id>' for the real outcome
- finished tasks   -> idempotent no-op ('already_completed' / 'already_failed' / ...)

Find task ids: status --tasks. Examples:
  abort usl_20261110T081500.123Z
  abort            # abort the running USL",
        validator: args => args.Length <= 1,
        action: ExecuteAbort)
    {
    }

    private static void ExecuteAbort(string[] args)
    {
        ExecuteAsync(args).Wait();
    }

    private static async Task ExecuteAsync(string[] args)
    {
        var paramDict = args.Length > 0
            ? new Dictionary<string, object?> { ["task_id"] = args[0] }
            : new Dictionary<string, object?>();

        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = JsonSerializer.Serialize(paramDict, JsonOptions);
            var response = await connection.SendCommandAsync("abort", parameters);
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
            var status = GetStringProperty(r, "status");
            var taskId = GetStringProperty(r, "task_id");
            var message = GetStringProperty(r, "message");
            Console.WriteLine($"{status}{(string.IsNullOrEmpty(taskId) ? "" : $" id={taskId}")}");
            if (!string.IsNullOrEmpty(message)) Console.WriteLine($"  {message}");
        });
    }
}
