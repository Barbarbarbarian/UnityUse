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
        description: "Enter/exit Play mode (Editor only; triggers domain reload — pipe briefly disconnects)",
        usage: "play_mode [--action=enter|exit|toggle] [--wait] [--timeout=SEC]",
        detailDescription: @"Switch Play mode in the Unity Editor.

Semantics: 'respond first, switch next frame'. The command returns a stub immediately;
the actual switch is scheduled via the pending-action queue. Both entering and exiting
Play mode trigger a domain reload (the pipe disconnects briefly and reconnects).

Confirmation (either):
  1. --wait: the CLI polls ping until is_playing matches the target (default timeout 120s)
  2. get_logs --filter ""play mode changed"" — SessionInfo logs every transition

Examples:
  play_mode --action=enter
  play_mode --action=enter --wait
  play_mode --action=exit --wait --timeout=180",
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
        var knownFlags = new HashSet<string> { "--action", "--wait", "--timeout" };
        var boolFlags = new HashSet<string> { "--wait" };
        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null)
        {
            ExitCodes.ExitWithCurrentCode();
            return;
        }

        var action = GetFlag(flags, "--action") ?? "toggle";
        var wait = flags.ContainsKey("--wait");
        var timeoutSec = 120;
        var timeoutStr = GetFlag(flags, "--timeout");
        if (timeoutStr != null)
        {
            if (!int.TryParse(timeoutStr, out var t) || t <= 0)
            {
                WriteError($"Invalid value for --timeout: '{timeoutStr}' (expected a positive number of seconds)");
                return;
            }
            timeoutSec = t;
        }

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
                }
            }
            catch
            {
                Console.WriteLine(response);
                return false;
            }
            return true;
        });

        if (!sent || !wait || status != "scheduled" || targetMode == null) return;
        await WaitForModeAsync(targetMode, timeoutSec);
    }

    /// <summary>--wait：轮询 ping 的 is_playing 直到与目标模式一致（每次轮询独立短连接）。</summary>
    private static async Task WaitForModeAsync(string targetMode, int timeoutSec)
    {
        var expectPlaying = targetMode == "play";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 轮询进度是闲聊信息：走 stderr，stdout 只保留命令数据
        Console.Error.WriteLine($"Waiting for play mode = {targetMode} (timeout {timeoutSec}s)...");
        while (sw.Elapsed.TotalSeconds < timeoutSec)
        {
            await Task.Delay(1000);
            // 每次轮询新建连接：域重载期间管道短暂断开，连接层自带 20s 宽限重连
            using var pollConn = new ConnectionManager();
            var config = ConfigManager.LoadConnection();
            if (config == null || config.IsTcp || string.IsNullOrEmpty(config.Name)) break;

            ConnectResult connectResult;
            string? pingResponse;
            try
            {
                connectResult = await pollConn.ConnectAsync(config.Name);
                pingResponse = connectResult.Success
                    ? await pollConn.SendCommandAsync("ping", null)
                    : null;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"  poll {sw.Elapsed.TotalSeconds:F0}s: exception {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (!connectResult.Success || pingResponse == null)
            {
                Console.Error.WriteLine($"  poll {sw.Elapsed.TotalSeconds:F0}s: connect={connectResult.Success} (reloading?)");
                continue;
            }

            try
            {
                using var pingDoc = JsonDocument.Parse(pingResponse);
                if (pingDoc.RootElement.TryGetProperty("result", out var pingResult) &&
                    pingResult.TryGetProperty("is_playing", out var playingElem))
                {
                    var isPlaying = playingElem.ValueKind == JsonValueKind.True;
                    Console.Error.WriteLine($"  poll {sw.Elapsed.TotalSeconds:F0}s: is_playing={isPlaying} (expect {expectPlaying})");
                    if (isPlaying == expectPlaying)
                    {
                        Console.Error.WriteLine($"Play mode is now: {targetMode} (took {sw.Elapsed.TotalSeconds:F1}s)");
                        return;
                    }
                }
                else
                {
                    Console.Error.WriteLine($"  poll {sw.Elapsed.TotalSeconds:F0}s: ping response missing is_playing");
                }
            }
            catch
            {
                Console.Error.WriteLine($"  poll {sw.Elapsed.TotalSeconds:F0}s: ping parse failed");
            }
        }

        WriteError($"Timeout after {timeoutSec}s waiting for play mode = {targetMode}. " +
                   "Check get_logs for details.", "timeout");
        ExitCodes.ExitWithCurrentCode();
    }
}