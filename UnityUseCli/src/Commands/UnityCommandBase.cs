using System.Text.Json;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Services;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// Base class for Unity commands, providing common connection and command logic.
/// 支持 NamedPipe（本地）和 TCP（远程）两种连接方式。
/// </summary>
public abstract class UnityCommandBase : Command
{
    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    protected UnityCommandBase(string name, string description, string usage,
        Func<string[], bool> validator, Action<string[]> action, string? detailDescription = null, string? alias = null)
        : base(name, description, usage, validator, action, detailDescription, alias)
    {
    }

    /// <summary>
    /// 获取连接目标并自动连接。
    /// 返回已连接的 ConnectionManager（调用方负责 Dispose），或 null 表示连接失败。
    /// </summary>
    private static async Task<ConnectionManager?> GetConnectedAsync()
    {
        var config = ConfigManager.LoadConnection();

        // 已配置 TCP 连接
        if (config != null && config.IsTcp)
        {
            var conn = new ConnectionManager();
            var result = await conn.ConnectTcpAsync(config.Host!, config.Port!.Value);
            if (result.Success) return conn;

            WriteError($"TCP connection failed: {result.Error}");
            conn.Dispose();
            return null;
        }

        // 已配置 NamedPipe 连接，或自动发现
        string? pipeName = null;
        bool isAutoConnect = false;

        if (config != null && !string.IsNullOrEmpty(config.Name) && !config.IsTcp)
        {
            // 验证已配置的管道是否仍存在。refresh 触发重编译时管道会短暂消失，
            // 给一个宽限轮询窗口吸收短编译；绝不静默改连到别的项目——agent 反馈：
            // refresh 后被自动重连到错误实例，在错误的项目里执行了脚本。
            const int maxWaitMs = 20000;
            const int pollMs = 500;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<PipeInfo> availablePipes;

            while (true)
            {
                using var scanConn = new ConnectionManager();
                availablePipes = scanConn.ScanPipes().ToList();

                if (availablePipes.Any(p => p.Name == config.Name))
                {
                    pipeName = config.Name;
                    break;
                }

                if (sw.ElapsedMilliseconds >= maxWaitMs) break;
                await Task.Delay(pollMs);
            }

            if (pipeName == null)
            {
                var others = availablePipes.Where(p => !p.IsRemote).Select(p => p.ProjectName).ToList();
                if (others.Count > 0)
                {
                    WriteError($"Paired Unity instance '{config.Name}' is not available (recompiling after refresh?). " +
                               $"Other instance(s) running: {string.Join(", ", others)}. " +
                               "Retry in a moment, or run 'pair <pipe_name>' to switch explicitly.");
                    return null;
                }

                Console.WriteLine("Previously connected Unity instance is no longer available.");
                ConfigManager.ClearConnection();

                // 没有任何实例在运行：走自动发现（会报 No local instances 引导 pair）
                var autoPipe = TryAutoConnect(availablePipes);
                if (autoPipe != null)
                {
                    pipeName = autoPipe.Name;
                    isAutoConnect = true;
                }
            }
        }
        else
        {
            // 无配置，自动发现
            using var scanConn = new ConnectionManager();
            var availablePipes = scanConn.ScanPipes().ToList();

            // 如果唯一的实例是远程 TCP，自动连接
            if (availablePipes.Count == 1 && availablePipes[0].IsRemote)
            {
                var conn = new ConnectionManager();
                var result = await conn.ConnectTcpAsync(availablePipes[0].Host!, availablePipes[0].Port!.Value);
                if (result.Success)
                {
                    ConfigManager.SaveConnection($"{availablePipes[0].Host}:{availablePipes[0].Port}");
                    return conn;
                }
                WriteError($"Connection failed: {result.Error}");
                conn.Dispose();
                return null;
            }

            var autoPipe = TryAutoConnect(availablePipes);
            if (autoPipe != null)
            {
                pipeName = autoPipe.Name;
                isAutoConnect = true;
            }
        }

        if (pipeName == null) return null;

        var connection = new ConnectionManager();
        var connectResult = await connection.ConnectAsync(pipeName);
        if (!connectResult.Success)
        {
            WriteError($"Connection failed: {connectResult.Error}");
            connection.Dispose();
            return null;
        }

        if (isAutoConnect)
            PrintConnectionInfo(connectResult);

        return connection;
    }

    private static PipeInfo? TryAutoConnect(List<PipeInfo> pipes)
    {
        var localPipes = pipes.Where(p => !p.IsRemote).ToList();
        if (localPipes.Count == 0)
        {
            WriteError("No local Unity instances found. Run 'pair' command first.");
            return null;
        }
        if (localPipes.Count > 1)
        {
            WriteError($"Multiple Unity instances found ({pipes.Count}). Run 'pair' command to select one.");
            return null;
        }

        Console.WriteLine($"Auto-connecting to: {localPipes[0].ProjectName}");
        ConfigManager.SaveConnection(localPipes[0].Name);
        return localPipes[0];
    }

    /// <summary>
    /// 判断异常是否属于"管道被域重载断开"——这类瞬时故障值得自动重试一次。
    /// 业务异常（脚本运行时错误等）会作为响应内容返回，不会以异常形式抛到这里。
    /// </summary>
    private static bool IsTransientPipeError(Exception ex)
    {
        return ex is OperationCanceledException
            || ex is System.IO.IOException
            || ex is TimeoutException
            || (ex is InvalidOperationException ioe && ioe.Message.Contains("Connection to Unity was lost"));
    }

    /// <summary>
    /// Execute a command that requires connection (with return value).
    /// 域重载（编译/进出 Play）会让管道短暂断开，紧接其后的首次调用常以
    /// OperationCanceledException/IOException 失败——这里自动重试一次。
    /// </summary>
    protected static async Task<T?> ExecuteWithConnectionAsync<T>(Func<ConnectionManager, Task<T?>> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            var connection = await GetConnectedAsync();
            if (connection == null) return default;

            try
            {
                return await action(connection);
            }
            catch (Exception ex) when (attempt < 1 && IsTransientPipeError(ex))
            {
                // 仅连接/通信阶段的瞬时故障重试一次；命令已发到 Unity 但响应丢失时不重试
                // （因为不知道 Unity 是否已执行——盲目重跑可能重复操作）
                connection.Dispose();
                Console.Error.WriteLine($"(transient pipe error: {ex.GetType().Name}; waiting for Unity to recover and retrying once...)");
                await Task.Delay(3000);
                continue;
            }
            finally
            {
                connection.Dispose();
            }
        }
    }

    /// <summary>
    /// Execute a command that requires connection
    /// </summary>
    protected static async Task ExecuteWithConnectionAsync(Func<ConnectionManager, Task> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            var connection = await GetConnectedAsync();
            if (connection == null)
            {
                Environment.Exit(1);
                return;
            }

            try
            {
                await action(connection);
                return;
            }
            catch (Exception ex) when (attempt < 1 && IsTransientPipeError(ex))
            {
                connection.Dispose();
                Console.Error.WriteLine($"(transient pipe error: {ex.GetType().Name}; waiting for Unity to recover and retrying once...)");
                await Task.Delay(3000);
                continue;
            }
            catch (Exception ex)
            {
                WriteError(ex.Message);
                Environment.Exit(1);
                return;
            }
            finally
            {
                connection.Dispose();
            }
        }
    }

    private static void PrintConnectionInfo(ConnectResult result)
    {
        if (!string.IsNullOrEmpty(result.UnityVersion))
            Console.WriteLine($"Unity version: {result.UnityVersion}");
        if (!string.IsNullOrEmpty(result.RenderPipeline))
            Console.WriteLine($"Render pipeline: {result.RenderPipeline}");
        if (!string.IsNullOrEmpty(result.CurrentScene))
            Console.WriteLine($"Current scene: {result.CurrentScene}");
        if (result.IsPlaying)
            Console.WriteLine("Play mode: Playing");
    }

    protected static void WriteJson(object? obj)
    {
        if (obj == null) { Console.WriteLine("null"); return; }
        var json = JsonSerializer.Serialize(obj, JsonOptions);
        Console.WriteLine(json);
    }

    protected static void WriteError(string message)
    {
        var originalColor = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Error: {message}");
        Console.ForegroundColor = originalColor;
    }

    /// <summary>
    /// 统一处理 Unity 响应：显示 reminder（如有）+ 检查外层错误。
    /// 每个命令在 SendCommandAsync 返回后调用一次。
    /// 返回 true 表示响应是错误（调用方应 return 不再处理）；false 表示成功。
    /// </summary>
    protected static bool ProcessResponse(string jsonStr)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // 1. 显示 reminder（Unity 端 10% 概率附加，鼓励复用 addon）
            if (root.TryGetProperty("_reminder", out var reminderElem) &&
                reminderElem.ValueKind == JsonValueKind.String)
            {
                var reminder = reminderElem.GetString();
                if (!string.IsNullOrEmpty(reminder))
                {
                    var origColor = Console.ForegroundColor;
                    Console.ForegroundColor = ConsoleColor.DarkGray; // 低对比度，不抢眼
                    Console.WriteLine(reminder);
                    Console.ForegroundColor = origColor;
                }
            }

            // 2. 检查外层 success
            if (root.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorObj))
                    WriteError(ExtractErrorMessage(errorObj));
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 从 error JSON 元素提取消息（兼容 string / {message: ...} / object 格式）。
    /// </summary>
    protected static string ExtractErrorMessage(JsonElement errorElem)
    {
        if (errorElem.ValueKind == JsonValueKind.Object)
            return GetStringProperty(errorElem, "message") ?? "Unknown error";
        if (errorElem.ValueKind == JsonValueKind.String)
            return errorElem.GetString() ?? "Unknown error";
        return "Unknown error";
    }

    /// <summary>旧名兼容：委托到 ProcessResponse（3 个命令已用此名，保持不破坏）。</summary>
    protected static bool CheckAndWriteError(string jsonStr) => ProcessResponse(jsonStr);

    protected static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString();
        return null;
    }

    protected static bool GetBoolProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop)) return prop.ValueKind == JsonValueKind.True;
        return false;
    }

    protected static bool? GetNullableBoolProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.True) return true;
            if (prop.ValueKind == JsonValueKind.False) return false;
            if (prop.ValueKind == JsonValueKind.Null) return null;
        }
        return null;
    }

    protected static int GetIntProperty(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
            return prop.GetInt32();
        return 0;
    }

    #region 参数解析（ParseFlags / GetFlag）

    protected static Dictionary<string, string>? ParseFlags(
        string[] args,
        HashSet<string> knownFlags,
        HashSet<string> boolFlags,
        out List<string> positionals)
    {
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.StartsWith("--"))
            {
                var eqIdx = arg.IndexOf('=');
                var flagName = eqIdx >= 0 ? arg.Substring(0, eqIdx) : arg;

                if (!knownFlags.Contains(flagName))
                {
                    WriteUnknownOption(flagName, knownFlags);
                    return null;
                }

                if (eqIdx >= 0)
                {
                    flags[flagName] = arg.Substring(eqIdx + 1);
                }
                else if (boolFlags.Contains(flagName))
                {
                    flags[flagName] = "true";
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                {
                    flags[flagName] = args[++i];
                }
                else
                {
                    WriteError($"Option {flagName} requires a value");
                    return null;
                }
            }
            else if (arg.StartsWith("-") && arg.Length > 1)
            {
                if (!knownFlags.Contains(arg))
                {
                    WriteUnknownOption(arg, knownFlags);
                    return null;
                }

                if (boolFlags.Contains(arg))
                {
                    flags[arg] = "true";
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                {
                    flags[arg] = args[++i];
                }
                else
                {
                    WriteError($"Option {arg} requires a value");
                    return null;
                }
            }
            else
            {
                positionals.Add(arg);
            }
        }

        return flags;
    }

    protected static string? GetFlag(Dictionary<string, string> flags, params string[] names)
    {
        foreach (var name in names)
        {
            if (flags.TryGetValue(name, out var value))
                return value;
        }
        return null;
    }

    private static void WriteUnknownOption(string option, HashSet<string> knownFlags)
    {
        string? suggestion = null;
        int minDist = int.MaxValue;
        foreach (var known in knownFlags)
        {
            var dist = LevenshteinDistance(option, known);
            if (dist < minDist && dist <= 3)
            {
                minDist = dist;
                suggestion = known;
            }
        }

        if (suggestion != null)
            WriteError($"Unknown option: {option}. Did you mean {suggestion}?");
        else
            WriteError($"Unknown option: {option}");
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var m = a.Length;
        var n = b.Length;
        var dp = new int[m + 1, n + 1];

        for (int i = 0; i <= m; i++) dp[i, 0] = i;
        for (int j = 0; j <= n; j++) dp[0, j] = j;

        for (int i = 1; i <= m; i++)
        {
            for (int j = 1; j <= n; j++)
            {
                var cost = char.ToLower(a[i - 1]) == char.ToLower(b[j - 1]) ? 0 : 1;
                dp[i, j] = Math.Min(
                    Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                    dp[i - 1, j - 1] + cost);
            }
        }

        return dp[m, n];
    }

    /// <summary>
    /// 从 flag 字典中取值，支持多别名（取第一个命中的）。
    /// </summary>
    protected static string? ExtractTypeNameArgs(string typeArgument, object[] args)
    {
        if (!string.IsNullOrEmpty(typeArgument))
            return typeArgument;

        if (args != null && args.Length > 0)
        {
            if (args[0] is string s)
                return s;
        }

        return null;
    }

    #endregion
}
