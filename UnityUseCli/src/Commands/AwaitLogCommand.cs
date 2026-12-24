using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// await_log command — 阻塞等待日志条目出现（D13，BioMed 2026-10-30 评测；评审放行的
/// 冻结例外）。stub+timestamp+marker 契约的消费端此前全靠 agent 手搓
/// "sleep N; get_logs --since --filter" 循环（两场会话 30+ 次，sleep 时长靠猜）。
///
/// 设计定稿（2026-10-30 讨论）：
/// - 独立动词而非 get_logs --wait：await 等"别的命令产出的外部事件"（等世界），
///   与 play_mode --wait 等"自身效果"（等自己）语义不同；且退出契约无条件（命中=0，
///   超时=5），避免同一命令因旗标而双态。
/// - --since 可选：给 = 免竞态锚点（传异步命令 stub 返回的时间戳——快操作会在 agent
///   一轮推理时间内跑完，marker 先于本命令落地，发出时刻下界会漏）；缺省 = "等下一次
///   出现"（首轮以已存在的最新匹配为地板，等严格更新的条目——无时钟参与）。
/// - 客户端层轮询现有 get_logs wire 命令，零 Unity 侧改动。
/// </summary>
public class AwaitLogCommand : UnityCommandBase
{
    public AwaitLogCommand() : base(
        name: "await_log",
        description: "Block until a console log entry matches, or time out (exit 5)",
        usage: "await_log --filter REGEX [--since TS] [--level=LEVEL] [--exclude=REGEX] [--timeout=SEC] [--count=N]",
        detailDescription: @"Wait for a console log line instead of hand-rolling sleep+get_logs polls.

Two intents, two forms:
- Async-command marker (run_tests/refresh_assets/play_mode): pass the STUB's
  timestamp via --since — fast operations finish within one agent reasoning
  turn, so the marker may already be in the log before this call; anchoring at
  the operation start (the stub ts) never misses it:
    UnityUse run_tests --assembly=Foo.Tests        -> stub returns <ts>
    UnityUse await_log --since ""<ts>"" --filter ""run_tests finished""
- Next occurrence (no --since): waits for the NEXT entry matching --filter —
  the floor is the newest EXISTING match at first poll, so stale markers from
  earlier runs never false-hit.

Exit codes: 0 = matched (lines printed); 5 (timeout, retryable) = no match
within --timeout; 3 = connection lost.

Parameters:
- filter: Regex the message must match (REQUIRED — the marker pattern)
- since: ISO 8601 timestamp floor (any response's envelope timestamp; see above)
- level / exclude: same semantics as get_logs
- timeout: wait budget in seconds, 1-600 (default 60)
- count: max matched lines to return (default 5; waits for the FIRST match,
  then returns up to count matches at or after it)

Examples:
- await_log --filter ""run_tests finished"" --since 2026-10-30T11:29:48.5566864+08:00
- await_log --filter ""Screenshot finished"" --timeout 120",
        validator: args => true,
        action: ExecuteAwait)
    {
    }

    private static void ExecuteAwait(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--filter", "--since", "--level", "--exclude", "--timeout", "--count"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var flags = ParseFlags(args, knownFlags, boolFlags, out _);
        if (flags == null) return;

        var filter = GetFlag(flags, "--filter");
        if (string.IsNullOrEmpty(filter))
        {
            WriteError("await_log requires --filter (the marker pattern). Without a pattern any log line would match.");
            return;
        }

        var since = GetFlag(flags, "--since");
        if (!string.IsNullOrEmpty(since) && !DateTime.TryParse(since, out _))
        {
            WriteError($"Invalid --since timestamp: '{since}' (expected ISO 8601, e.g. the envelope timestamp of any prior response)");
            return;
        }

        var timeoutSec = 60;
        var timeoutStr = GetFlag(flags, "--timeout");
        if (!ParseIntFlag(timeoutStr, "--timeout", ref timeoutSec)) return;
        if (timeoutSec < 1 || timeoutSec > 600)
        {
            WriteError($"--timeout expects seconds 1-600, got {timeoutSec}. Longer waits belong to host-side scheduling; the exit code on timeout is 5 (retryable), so chained short waits are the resilient pattern.");
            return;
        }

        var count = 5;
        var countStr = GetFlag(flags, "--count");
        if (!ParseIntFlag(countStr, "--count", ref count)) return;

        var level = GetFlag(flags, "--level") ?? "all";
        var exclude = GetFlag(flags, "--exclude");

        ExecuteAsync(filter!, since, level, exclude, timeoutSec, count).Wait();
    }

    private static async Task ExecuteAsync(string filter, string? since, string level, string? exclude, int timeoutSec, int count)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);

        // 首连解析目标（保存配置/auto-pair）。NU-134：失败不再即刻退出——refresh_assets
        // 紧跟 await_log 时，首连恰好撞进导入/编译/域重载窗口（管道活着但主循环不泵命令）
        // 是常态而非异常：轮询循环对同一状态每轮都在重试，首连没有理由例外。deadline 内
        // 始终解析不到实例才按 timeout（exit 5，可重试）退出并带可达性说明；每个解析尝试
        // 的具体失败原因由 GetConnectedAsync 自己打 stderr。目标锁定首个成功解析的实例
        // （下方轮询内不重新解析，避免 auto-pair 把等待静默切到另一实例——反模式 8）。
        // 注：单次解析内部自带宽限/重试（保存连接 20s 宽限 + 握手 2×3s），可能越过
        // deadline 才返回——越过幅度有界（≤ 一轮解析时长），等待型命令可接受
        ConnectionManager? first = null;
        var resolutionNoted = false;
        while (true)
        {
            first = await GetConnectedAsync();
            if (first != null) break;
            if (DateTime.UtcNow >= deadline)
            {
                WriteError($"await_log could not resolve a Unity instance within {timeoutSec}s " +
                           "(reloading, closed, or main loop stalled; per-attempt reasons above). " +
                           "Exit 5 = retryable: re-run as-is once the editor responds.",
                    "timeout");
                return;
            }
            if (!resolutionNoted)
            {
                Console.Error.WriteLine(
                    "(await_log: instance resolution failed — retrying until the deadline; per-attempt reasons above)");
                resolutionNoted = true;
            }
            await Task.Delay(500);
        }
        if (!first.TryGetConnectedTarget(out var pipeName, out var tcpHost, out var tcpPort, out var token))
        {
            WriteError("Connected, but the instance did not expose a reconnect target", "connection");
            ExitCodes.ExitWithCurrentCode();
            return;
        }
        first.Dispose();

        // 无 --since 的地板：首个成功轮询里最新匹配的时间戳（"等下一次出现"）
        DateTime? nextOccurrenceFloor = null;
        var firstPoll = string.IsNullOrEmpty(since);
        var polls = 0;
        var connectedPolls = 0;

        // 新鲜连接轮询（六件套第 3 件，判例 4 [修正] 的落地）：每轮独立 connect → 查 → 断。
        // ① 单实例串行管道下，轮询间隙的槽位对其他客户端可用——旧实现整个等待独占连接，
        //    其他调用全部排队饿死；② 编辑器域重载杀连接时下一轮自然重连——跨重载等待成立
        //    （旧实现响应 null 即 exit 3，就地死亡）。目标锁定首连实例：轮询内不重新解析，
        //    避免 auto-pair 把等待静默切到另一个实例（反模式 8）。
        while (true)
        {
            polls++;
            string? response = null;
            var pollSw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var conn = new ConnectionManager();
                var cr = pipeName != null
                    ? await conn.ConnectAsync(pipeName)
                    : await conn.ConnectTcpAsync(tcpHost!, tcpPort!.Value, token: token);
                if (cr.Success)
                {
                    connectedPolls++;
                    response = await conn.SendCommandAsync("get_logs", new GetLogsParameters
                    {
                        Count = 100,
                        Level = level,
                        Filter = filter,
                        Exclude = exclude,
                        Since = since,
                    });
                }
                else
                {
                    Logger.Debug($"[await_log] poll {polls}: connect failed — {cr.Error}");
                }
            }
            catch (Exception ex)
            {
                // 重载/断连窗口：下一轮再试（deadline 兜底）；失败原因 DEBUG 自志（客户端侧死亡取证）
                Logger.Debug($"[await_log] poll {polls}: attempt threw after {pollSw.ElapsedMilliseconds}ms — {ex.GetType().Name}: {ex.Message}");
            }

            var (matchedCount, floor) = (0, (DateTime?)null);
            if (response != null)
            {
                var (matched, floor2) = ExtractMatches(response, firstPoll, nextOccurrenceFloor, count);
                firstPoll = false;
                matchedCount = matched.Count;
                if (matched.Count > 0)
                {
                    // 等到了就是成功：首连/轮询窗口里的连接失败经 WriteError 留下过类型化退出码
                    //（进入 Play 的域重载窗口里首连撞上"主循环不泵命令"是常态），不复位的话
                    // stdout 是成功文档、进程却以 3（连接丢失，retryable）退出——按退出码分支的
                    // 调用方会把一次成功的等待当成失败重试
                    Environment.ExitCode = ExitCodes.Success;
                    PrintMatched(matched, sw.Elapsed.TotalMilliseconds, since, nextOccurrenceFloor);
                    return;
                }
                nextOccurrenceFloor = floor2;
            }
            Logger.Debug($"[await_log] poll {polls}: connect+query {pollSw.ElapsedMilliseconds}ms, " +
                         $"resp={(response != null ? response.Length.ToString() : "null")}, matched={matchedCount}, total {sw.Elapsed.TotalSeconds:F1}s");


            if (DateTime.UtcNow >= deadline)
            {
                var reachability = connectedPolls == 0
                    ? " The editor was unreachable for the entire window (reloading, closed, or main loop stalled)."
                    : "";
                WriteError($"await_log timed out after {timeoutSec}s waiting for /{filter}/" +
                           (since != null ? $" since {since}" : " (next occurrence)") +
                           $".{reachability} Exit 5 = retryable: re-run as-is, or pass the earlier response's envelope timestamp via --since.",
                    "timeout");
                return;
            }
            await Task.Delay(500);
        }
    }

    /// <summary>从 get_logs 响应提取命中条目；返回（命中列表，更新后的下一出现地板）。
    /// floorPoll=true 时只记地板（已存在的最新匹配）不算命中——缺省模式首轮，等"下一次出现"。</summary>
    private static (List<JsonElement> matched, DateTime? floor) ExtractMatches(
        string jsonStr, bool floorPoll, DateTime? currentFloor, int count)
    {
        var matched = new List<JsonElement>();
        DateTime? newFloor = currentFloor;
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            if (!doc.RootElement.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("logs", out var logs) ||
                logs.ValueKind != JsonValueKind.Array)
                return (matched, newFloor);

            foreach (var entry in logs.EnumerateArray())
            {
                var tsStr = GetStringProperty(entry, "timestamp");
                if (tsStr == null || !DateTime.TryParse(tsStr, out var ts)) continue;

                if (floorPoll)
                {
                    // 缺省模式首轮：只记地板（已存在的最新匹配），不算命中——等"下一次"
                    if (newFloor == null || ts > newFloor) newFloor = ts;
                    continue;
                }
                if (currentFloor != null && ts <= currentFloor) continue;

                matched.Add(entry.Clone());
                if (matched.Count >= count) break;
            }
        }
        catch (JsonException)
        {
            // 响应异常：留给下一轮或超时，不在此炸（与 get_logs 的协议错误处理分工：
            // 持续异常最终由超时/连接层披露）
        }
        return (matched, newFloor);
    }

    private static void PrintMatched(List<JsonElement> matched, double waitedMs, string? since, DateTime? floor)
    {
        if (CliOptions.JsonMode)
        {
            // 合成 get_logs 同形单文档（stdout 恒为可解析 JSON 的契约）
            using var ms = new MemoryStream();
            using (var writer = new System.Text.Json.Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("id", System.Guid.NewGuid().ToString());
                writer.WriteBoolean("success", true);
                writer.WritePropertyName("result");
                writer.WriteStartObject();
                writer.WritePropertyName("logs");
                writer.WriteStartArray();
                foreach (var e in matched) e.WriteTo(writer);
                writer.WriteEndArray();
                writer.WriteNumber("count", matched.Count);
                writer.WriteNumber("waited_ms", Math.Round(waitedMs));
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            Console.WriteLine(System.Text.Encoding.UTF8.GetString(ms.ToArray()));
            return;
        }

        foreach (var e in matched)
        {
            var ts = GetStringProperty(e, "timestamp") ?? "?";
            var lvl = GetStringProperty(e, "level") ?? "?";
            var msg = GetStringProperty(e, "message") ?? "";
            Console.WriteLine($"{ts} [{lvl}] {msg}");
        }
        Console.WriteLine($"\nMatched {matched.Count} entr{(matched.Count == 1 ? "y" : "ies")} after waiting {waitedMs / 1000.0:F1}s" +
            (since != null ? $" (since {since})" : floor != null ? " (next occurrence)" : ""));
    }
}
