using System.IO;
using System.Text;
using System.Text.Encodings.Web;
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
    protected static async Task<ConnectionManager?> GetConnectedAsync()
    {
        string? savedBypass = null;
        ConfigManager.TryLoadConnection(out var config, out var configFileProblem);
        if (configFileProblem != null)
        {
            // 文件在但读不了（半截 JSON/手工坏转义）：披露后按无配置走 auto-pair，
            // 歧义错误里带上原因（B 的暗面——评测实测静默绕过三轮才定位到坏文件）
            savedBypass = configFileProblem;
            Console.Error.WriteLine($"(saved connection UNREADABLE: {configFileProblem}; falling back to auto-pairing)");
        }

        // 已配置 TCP 连接
        if (config != null && config.IsTcp)
        {
            var conn = new ConnectionManager();
            var result = await conn.ConnectTcpAsync(config.Host!, config.Port!.Value, token: config.Token);
            if (result.Success) return conn;

            WriteError($"TCP connection failed: {result.Error}", "connection");
            conn.Dispose();
            return null;
        }

        // 已配置 NamedPipe 连接，或自动发现。解析顺序（2026-10-28 定序，评测回归 A）：
        // ①保存连接优先——管道存在即用（宽限窗口吸收域重载/自愈改名迁移）；
        // ②保存连接不可用（宽限+自愈穷尽）才 auto-pair，原因响亮披露（savedBypass）；
        // ③auto-pair 歧义才报 "Specify one"（cwd 规则只在 ② 之后介入，永不抢跑）。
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
            IReadOnlyList<PipeInfo> availablePipes = Array.Empty<PipeInfo>();
            var firstPoll = true;

            while (true)
            {
                using var scanConn = new ConnectionManager();
                // 首轮富化扫描：配置名消失时要按 project_path 自愈（哈希改名迁移/项目移动）
                availablePipes = firstPoll
                    ? await scanConn.ScanPipesEnrichedAsync()
                    : scanConn.ScanPipes();
                firstPoll = false;

                if (availablePipes.Any(p => p.Name == config.Name))
                {
                    pipeName = config.Name;
                    break;
                }

                // 自愈（仅首轮判定，零额外等待）：域重载窗口内一个实例都没有不会误触发；
                // project_path 精确命中（旧配置退化按基名）= 同一工程的改名迁移，改写配置继续。
                // 命中即 stderr 响亮宣布——绝不静默换目标。
                var healed = PairingPolicy.ReresolveConfig(config, availablePipes);
                if (healed != null)
                {
                    ConfigManager.SaveConnection(healed);
                    Console.Error.WriteLine(
                        $"(re-paired by project path: '{config.Name}' -> '{healed.Name}'" +
                        (healed.ProjectPath != null ? $" — {healed.ProjectPath}" : "") + ")");
                    pipeName = healed.Name;
                    break;
                }

                if (sw.ElapsedMilliseconds >= maxWaitMs) break;
                await Task.Delay(pollMs);
            }

            if (pipeName == null)
            {
                // A 修复（2026-10-28 评测回归）：保存连接经 20s 宽限与自愈仍不可用——
                // 不再硬错终止，降级到下方 auto-pair（cwd 规则照常：唯一才自动连，
                // 歧义则报错），被绕过的保存连接与原因响亮披露（B）。绝不静默换目标。
                var projectLive = config.ProjectPath != null && availablePipes.Any(p =>
                    p.ProjectPath != null && PipeName.SamePath(p.ProjectPath, config.ProjectPath));
                savedBypass = config.ProjectPath != null && !projectLive
                    ? $"saved connection '{config.Name}' points at project '{config.ProjectPath}' which is not live (closed or moved)"
                    : $"saved connection '{config.Name}' did not match any live instance after the 20s grace window (reload longer than usual / not responding)";
                Console.Error.WriteLine(
                    $"({savedBypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)");
            }
        }

        if (pipeName == null)
        {
            // 自动发现（无配置，或保存连接不可用降级而来。富化扫描：自动配对要
            // project_path 做 cwd 消歧与落盘锚点）。2026-10-21 起默认仅本地管道：
            // 不向局域网发 UDP 探测（远程 Player 用 pair <host>:port 或 scan --include-lan）
            using var scanConn = new ConnectionManager();
            var probed = await scanConn.ScanPipesEnrichedAsync();

            // 唯一远程实例保持"唯一即连"语义
            if (probed.Count == 1 && probed[0].IsRemote)
            {
                var conn = new ConnectionManager();
                var result = await conn.ConnectTcpAsync(probed[0].Host!, probed[0].Port!.Value); // token 无法自动获得：受保护 Player 会返回明确指路（pair --token）
                if (result.Success)
                {
                    ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                    {
                        Name = $"{probed[0].Host}:{probed[0].Port}",
                        Host = probed[0].Host,
                        Port = probed[0].Port,
                        ProjectPath = result.ProjectPath
                    }));
                    return conn;
                }
                WriteError($"Connection failed: {result.Error}", "connection");
                conn.Dispose();
                return null;
            }

            // 自动配对策略（2026-10-27）：单实例直接配；多实例仅当 cwd 唯一包含于某工程时消歧，
            // 命中响亮宣布（打错了当场能看见），否则结构化报错列全部实例的路径
            var target = PairingPolicy.Resolve(null, probed, Environment.CurrentDirectory);
            switch (target.Kind)
            {
                case PairTargetKind.Single or PairTargetKind.CwdUnique:
                    var pipe = target.Pipe!;
                    pipeName = pipe.Name;
                    isAutoConnect = true;
                    Console.Error.WriteLine(
                        $"Auto-connecting to: {pipe.ProjectName} ({pipe.ProjectPath ?? pipe.Name})" +
                        (probed.Count > 1
                            ? $" — {probed.Count - 1} other instance(s) live; use 'pair <project-path-or-pipe-name>' to switch"
                            : "") +
                        (savedBypass != null
                            ? $" — replacing the unavailable saved pairing{(config != null ? $" ('{config.Name}')" : "")}"
                            : ""));
                    ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                    {
                        Name = pipe.Name,
                        ProjectPath = pipe.ProjectPath
                    }));
                    break;
                case PairTargetKind.Ambiguous:
                    // B（2026-10-28）：从保存连接降级而来时，一条错误同时说清两件事——
                    // 保存连接为何被绕过 + auto-pair 为何不能唯一决断，免三轮诊断
                    WriteError(
                        (savedBypass != null ? savedBypass + "; auto-pairing found " : "Multiple Unity instances found ") +
                        $"{probed.Count} instances and the working directory does not uniquely identify one. " +
                        "Specify one: pair <project-path-or-pipe-name>\n" + PairingPolicy.FormatCandidates(probed), "connection");
                    return null;
                default: // None（本地实例为零）
                    // NU-190：分诊——编辑器在跑但管道零个时指路装包（pair 此时同样连不上，
                    // 不再误导 "Run 'pair'"）；编辑器没开则保留旧文案与 pair 指引
                    if (UnityPresence.IsUnityRunning())
                    {
                        WriteError(
                            (savedBypass != null ? savedBypass + "; and no other local instance is live. " : "") +
                            UnityPresence.NoInstancesMessage(true), "connection");
                    }
                    else
                    {
                        WriteError(
                            (savedBypass != null ? savedBypass + "; and no other local instance is live. " : "") +
                            "No local Unity instances found. Run 'pair' command first.", "connection");
                    }
                    return null;
            }
        }

        if (pipeName == null) return null; // switch 已覆盖全部失败路径（响亮 return）——防御性兜底，正常不可达

        // 连接 + ping 验证，带限次重试：域重载窗口内管道可能"存在但握手被打断"
        // （refresh_assets 触发重载后紧接的下一条命令最常见）。仅当配对管道仍存活时
        // 才重试——存活说明编辑器在恢复中；消失则交给上面的宽限轮询/错误提示。
        // 此前这里一次失败直接返回 null，绕过了 ExecuteWithConnectionAsync 的瞬态重试。
        ConnectionManager? connection = null;
        ConnectResult? connectResult = null;
        for (var attempt = 0; ; attempt++)
        {
            var candidate = new ConnectionManager();
            var result = await candidate.ConnectAsync(pipeName);
            if (result.Success)
            {
                connection = candidate;
                connectResult = result;
                break;
            }

            candidate.Dispose();

            bool pipeStillExists;
            using (var probe = new ConnectionManager())
            {
                pipeStillExists = probe.ScanPipes().Any(p => p.Name == pipeName);
            }

            if (attempt >= 2 || !pipeStillExists)
            {
                WriteError($"Connection failed: {result.Error}", "connection");
                return null;
            }

            Console.Error.WriteLine($"(connection attempt {attempt + 1} failed during reload window; retrying...)");
            await Task.Delay(3000);
        }

        if (isAutoConnect && connectResult != null)
            PrintConnectionInfo(connectResult);

        return connection;
    }

    // 实例清单格式化统一在 PairingPolicy.FormatCandidates（Core 层，CLI/MCP 共用）

    /// <summary>
    /// 判断异常是否属于"管道被域重载断开"——这类瞬时故障值得自动重试一次。
    /// 业务异常（脚本运行时错误等）会作为响应内容返回，不会以异常形式抛到这里。
    /// 唯一实现在 Core 的 <see cref="TransientPipeError.IsTransient"/>（与 MCP Server 共用）。
    /// </summary>
    private static bool IsTransientPipeError(Exception ex) => TransientPipeError.IsTransient(ex);

    /// <summary>
    /// 重试耗尽后的瞬态失败分类提示。管道仍存活（连接层由后台线程应答）而命令不被处理，
    /// 是"主循环被堵"的指纹（模态弹窗/同步导入/长主线程任务/进程挂起）——与域重载（管道消失）区分开，
    /// 让 agent 知道该去检查实际阻塞原因而不是干等重试。
    /// </summary>
    private static string FormatUnresponsiveError(Exception ex)
    {
        bool pipeAlive = false;
        var config = ConfigManager.LoadConnection();
        var pairedName = config != null && !config.IsTcp ? config.Name : null;
        if (!string.IsNullOrEmpty(pairedName))
        {
            try
            {
                using var probe = new ConnectionManager();
                pipeAlive = probe.ScanPipes().Any(p => p.Name == pairedName);
            }
            catch { /* 探测失败不影响提示 */ }
        }

        var state = pipeAlive
            ? "the pipe is alive but Unity is not processing commands (main loop blocked — " +
              "likely a modal dialog, synchronous import/long main-thread work, or a suspended editor process)"
            : "the Unity listener is gone (domain reload in progress, or the project was closed)";

        return $"Unity is not responding ({ex.GetType().Name}: {ex.Message}). Based on pipe state, {state}.\n" +
               "Dismiss any modal dialog and check the editor/main-thread state before retrying. Pairing is kept.";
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
            catch (ResponseReceiveException ex)
            {
                // 接收期故障发生在命令送达之后；与发送前 IOException 分开，绝不自动重试
                WriteError(ex.Message, "connection");
                return default;
            }
            catch (ResponseTimeoutException ex)
            {
                // 命令已发出但等不到响应:可能已执行,绝不自动重试(否则副作用翻倍)
                WriteError(ex.Message, "timeout");
                return default;
            }
            catch (ProtocolException ex)
            {
                WriteError(ex.Message, "protocol");
                return default;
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
            catch (Exception ex) when (IsTransientPipeError(ex))
            {
                // 重试后仍失败：按管道存活状态分类提示（模态弹窗 vs 域重载）
                WriteError(FormatUnresponsiveError(ex), "connection");
                return default;
            }
            catch (Exception ex)
            {
                // 兜底:任何逃逸异常都收进失败信封(保持 --json 的 stdout 单文档契约),
                // 不再漏到 CommandInterpreter 变成 stdout 文本
                WriteError(ex.Message, "connection");
                return default;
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
                ExitCodes.ExitWithCurrentCode();
                return;
            }

            try
            {
                await action(connection);
                return;
            }
            catch (ResponseReceiveException ex)
            {
                WriteError(ex.Message, "connection");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            catch (ResponseTimeoutException ex)
            {
                // 命令已发出但等不到响应:可能已执行,绝不自动重试(否则副作用翻倍)
                WriteError(ex.Message, "timeout");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            catch (ProtocolException ex)
            {
                WriteError(ex.Message, "protocol");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            catch (Exception ex) when (attempt < 1 && IsTransientPipeError(ex))
            {
                connection.Dispose();
                Console.Error.WriteLine($"(transient pipe error: {ex.GetType().Name}; waiting for Unity to recover and retrying once...)");
                await Task.Delay(3000);
                continue;
            }
            catch (Exception ex) when (IsTransientPipeError(ex))
            {
                // 重试后仍失败：按管道存活状态分类提示（模态弹窗 vs 域重载）
                WriteError(FormatUnresponsiveError(ex), "connection");
                ExitCodes.ExitWithCurrentCode();
                return;
            }
            catch (Exception ex)
            {
                WriteError(ex.Message, "connection");
                ExitCodes.ExitWithCurrentCode();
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
        // 连接上下文是闲聊信息：走 stderr，不混入命令数据（stdout）
        if (!string.IsNullOrEmpty(result.UnityVersion))
            Console.Error.WriteLine($"Unity version: {result.UnityVersion}");
        if (!string.IsNullOrEmpty(result.RenderPipeline))
            Console.Error.WriteLine($"Render pipeline: {result.RenderPipeline}");
        if (!string.IsNullOrEmpty(result.CurrentScene))
            Console.Error.WriteLine($"Current scene: {result.CurrentScene}");
        if (result.IsPlaying)
            Console.Error.WriteLine("Play mode: Playing");
    }

    protected static void WriteJson(object? obj)
    {
        if (obj == null) { Console.WriteLine("null"); return; }
        var json = JsonSerializer.Serialize(obj, JsonOptions);
        Console.WriteLine(json);
    }

    /// <summary>
    /// JSON 模式输出管线：Unity 原始响应归一化后输出。三种失败形态统一提升为标准信封——
    /// 1) 旧式异常包装 {"Error": "..."}（CommandHandler 捕获 handler 异常 / 未知命令 / 响应超限）
    /// 2) 顶层 success=false（防御：兼容未来/历史的顶层失败形态）
    /// 3) 业务失败藏在 result 里（result.success=false，或 result 带 error 且无 success 护栏——
    ///    如 get_logs 的非法 regex、Runtime 端 {error: ...} 匿名返回、execute_script 的 errors[]）
    /// 失败信封 {"id","success":false,"error":{"message","type"},"_reminder"}，错误细节不再留在顶层
    /// Error 字段；result 等原字段保留在信封之后（execute_script 失败时的 errors/llm_hints 仍可读）。
    /// 成功路径做两个契约变换：componentDetails[].property_entries → properties（结构化数组替代拼接文本）、
    /// children_summary → children（get_object --children 的导航摘要）。失败置退出码 1。
    /// 无需归一/变换的响应原样输出（保持与 Unity 响应 byte-identical）。
    /// </summary>
    protected static bool EmitRawJsonIfEnabled(string jsonStr)
    {
        if (!CliOptions.JsonMode) return false;

        // 协议层错误已类型化(ProtocolException 在 ExecuteWithConnectionAsync 统一包信封),
        // 此处不再有 "ERROR:" 裸串混入数据通道
        JsonDocument doc;
        try { doc = JsonDocument.Parse(jsonStr); }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr); // 非法 JSON 原样输出，交由调用方排查
            return true;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                Console.WriteLine(jsonStr);
                return true;
            }

            var failed = DetectResponseFailure(root, out var errorMessage, out var errorType);
            if (!failed && !ResultNeedsTransform(root))
            {
                Console.WriteLine(jsonStr);
                return true;
            }

            if (failed) Environment.ExitCode = ExitCodes.Unity;

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms, RelaxedWriterOptions))
            {
                WriteNormalizedResponse(writer, root, failed, errorMessage, errorType);
            }
            Console.WriteLine(Encoding.UTF8.GetString(ms.ToArray()));
        }
        return true;
    }

    /// <summary>非 ASCII 不转义（与 Unity 端 Newtonsoft 输出一致），避免中文物体名变成 \uXXXX。</summary>
    private static readonly JsonWriterOptions RelaxedWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 判定响应是否失败（三种形态，见 EmitRawJsonIfEnabled 注释），失败时提取 message 与 type。
    /// NU-142：message 提取增加 result.message 兜底（run_tests 的同步预检拒绝、PlayMode
    /// 拒绝等业务结果只有 message 没有 error 字段——此前落到通用 "command failed"，
    /// 真实原因要手动再查一次原始响应）；type 优先取 result.error_type（Unity 侧预检
    /// 拒绝的类型槽，如 dirty_scene）与 error.type，兜底 "unity"。
    /// NU-177：protected——文本模式的业务失败检测（get_logs 等自定义渲染命令）与
    /// --json 归一路径必须共用同一份三形态决策，两种模式对同一响应结论相反即契约违约。
    /// </summary>
    protected static bool DetectResponseFailure(JsonElement root, out string message, out string errorType)
    {
        errorType = "unity";
        if (root.TryGetProperty("Error", out var legacy) && legacy.ValueKind == JsonValueKind.String)
        {
            message = legacy.GetString() ?? "Unknown error";
            return true;
        }

        if (root.TryGetProperty("success", out var rootSuccess) && rootSuccess.ValueKind == JsonValueKind.False)
        {
            message = ExtractErrorMessageFrom(root) ?? "command failed";
            errorType = ExtractErrorTypeFrom(root) ?? errorType;
            return true;
        }

        if (root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object)
        {
            var hasSuccess = result.TryGetProperty("success", out var businessSuccess);
            var businessFail = hasSuccess && businessSuccess.ValueKind == JsonValueKind.False;
            if (!businessFail && !hasSuccess &&
                result.TryGetProperty("error", out var resultError) &&
                resultError.ValueKind != JsonValueKind.Null)
            {
                businessFail = true; // Runtime 端 {error: ...} 匿名返回没有 success 字段
            }

            if (businessFail)
            {
                message = ExtractErrorMessageFrom(result)
                    ?? ExtractResultMessage(result)
                    ?? ExtractFirstError(result)
                    ?? "command failed";
                errorType = ExtractErrorTypeFrom(result) ?? errorType;
                return true;
            }
        }

        message = "";
        return false;
    }

    /// <summary>NU-142：result.message 兜底（业务结果的平铺消息字段，run_tests 预检拒绝等）。</summary>
    private static string? ExtractResultMessage(JsonElement elem)
    {
        return elem.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;
    }

    /// <summary>
    /// NU-142：错误类型提取——error.type（string 或 object 内）或 result.error_type（Unity 侧
    /// 预检拒绝的类型槽）；无则 null（调用方保持默认 "unity"）。
    /// </summary>
    private static string? ExtractErrorTypeFrom(JsonElement elem)
    {
        if (elem.TryGetProperty("error", out var error))
        {
            if (error.ValueKind == JsonValueKind.String) return null; // 旧式裸串错误无类型
            if (error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String)
                return t.GetString();
        }
        if (elem.TryGetProperty("error_type", out var et) && et.ValueKind == JsonValueKind.String)
            return et.GetString();
        return null;
    }

    /// <summary>从元素的 error 属性提取消息（string / {message} 兼容），无则 null。</summary>
    private static string? ExtractErrorMessageFrom(JsonElement elem)
    {
        if (!elem.TryGetProperty("error", out var error)) return null;
        if (error.ValueKind == JsonValueKind.String) return error.GetString();
        if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) &&
            m.ValueKind == JsonValueKind.String)
            return m.GetString();
        return null;
    }

    /// <summary>execute_script 风格：errors[0].message。</summary>
    private static string? ExtractFirstError(JsonElement result)
    {
        if (result.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in errors.EnumerateArray())
            {
                var m = GetStringProperty(e, "message");
                if (!string.IsNullOrEmpty(m)) return m;
            }
        }
        return null;
    }

    /// <summary>result 是否含需要 --json 契约变换的结构（结构化属性条目 / 子物体摘要）。</summary>
    private static bool ResultNeedsTransform(JsonElement root)
    {
        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            return false;

        if (result.TryGetProperty("children_summary", out _)) return true;

        if (result.TryGetProperty("componentDetails", out var details) && details.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in details.EnumerateArray())
                if (d.TryGetProperty("property_entries", out _)) return true;
        }
        return false;
    }

    private static void WriteNormalizedResponse(Utf8JsonWriter writer, JsonElement root, bool failed,
        string errorMessage, string errorType)
    {
        writer.WriteStartObject();
        if (failed)
        {
            // 固定信封顺序：id / success / error / _reminder；result 及其余原字段随后保留（信息不丢）
            if (root.TryGetProperty("id", out var id))
            {
                writer.WritePropertyName("id");
                id.WriteTo(writer);
            }
            else
            {
                writer.WriteNull("id");
            }

            writer.WriteBoolean("success", false);

            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteString("message", errorMessage);
            // NU-142：type 来自响应的类型槽（result.error_type，如 run_tests 的 dirty_scene）
            // 或既有 error.type；无槽位时保持 "unity"
            writer.WriteString("type", errorType);
            // 与信封契约同步（2026-10-28）：error 对象携带类型化退出码两标量
            writer.WriteNumber("exit_code", ExitCodes.Unity);
            writer.WriteBoolean("retryable", false);
            writer.WriteEndObject();

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name is "id" or "success" or "error" or "Error" or "_reminder") continue;
                writer.WritePropertyName(prop.Name);
                WriteValueTransformed(writer, prop.Value);
            }

            writer.WriteNull("_reminder");
        }
        else
        {
            foreach (var prop in root.EnumerateObject())
            {
                writer.WritePropertyName(prop.Name);
                WriteValueTransformed(writer, prop.Value);
            }
        }
        writer.WriteEndObject();
    }

    /// <summary>
    /// --json 契约变换（对象值）：children_summary → children；componentDetails[].property_entries → properties。
    /// 不含目标结构的值原样写出。
    /// </summary>
    private static void WriteValueTransformed(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            value.WriteTo(writer);
            return;
        }

        var hasChildrenSummary = value.TryGetProperty("children_summary", out _);
        var hasComponentDetails = value.TryGetProperty("componentDetails", out var details) &&
                                  details.ValueKind == JsonValueKind.Array;
        if (!hasChildrenSummary && !hasComponentDetails)
        {
            value.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (var prop in value.EnumerateObject())
        {
            if (prop.Name == "children_summary")
            {
                writer.WritePropertyName("children");
                prop.Value.WriteTo(writer);
            }
            else if (prop.Name == "componentDetails" && prop.Value.ValueKind == JsonValueKind.Array)
            {
                writer.WritePropertyName("componentDetails");
                writer.WriteStartArray();
                foreach (var detail in prop.Value.EnumerateArray())
                    WriteComponentDetailTransformed(writer, detail);
                writer.WriteEndArray();
            }
            else
            {
                writer.WritePropertyName(prop.Name);
                prop.Value.WriteTo(writer);
            }
        }
        writer.WriteEndObject();
    }

    /// <summary>properties 拼接文本被 property_entries 结构化数组取代（重命名为 properties）。</summary>
    private static void WriteComponentDetailTransformed(Utf8JsonWriter writer, JsonElement detail)
    {
        if (detail.ValueKind != JsonValueKind.Object ||
            !detail.TryGetProperty("property_entries", out var entries) ||
            entries.ValueKind != JsonValueKind.Array)
        {
            detail.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (var prop in detail.EnumerateObject())
        {
            if (prop.Name is "properties" or "property_entries") continue;
            writer.WritePropertyName(prop.Name);
            prop.Value.WriteTo(writer);
        }
        // 契约形态：properties = [{key, value, display}]，value 为裸值（null = 该类型无法忠实表达，读 display）
        writer.WritePropertyName("properties");
        entries.WriteTo(writer);
        writer.WriteEndObject();
    }

    protected static void WriteError(string message, string type = "cli") =>
        ExitCodes.WriteError(message, type);

    // ── flag 值严格解析(2026-10 反馈完整性批次) ──
    // 此前各命令 `if (TryParse(...)) x = v` 静默吞掉非法值继续用默认值执行:
    // --include-inactive=0 会解析失败静默保持 true(结果集混入 inactive 物体),
    // --depth=abc 静默用 1,命令"成功"但参数没生效。统一改为报错 + 退出。

    /// <summary>
    /// execute 系命令共用的 --timeout=SEC 解析（2026-10-29 D1 轻量版）：客户端等待毫秒数。
    /// 秒，1-3600；默认 ScriptExecutionTimeoutMs（30s）。返回 -1 表示已报错（cli=2），调用方直接返回。
    /// 注意只延长客户端等待——脚本同步占用主线程，编辑器在执行期间冻结；更长的任务走
    /// "异步下沉到包 Editor 代码 + 日志 marker 轮询"模式（见 SKILL Unattended 小节）。
    /// </summary>
    protected static int ParseTimeoutFlagMs(string? raw)
    {
        if (raw == null) return ConnectionManager.ScriptExecutionTimeoutMs;
        if (!int.TryParse(raw, out var sec) || sec is < 1 or > 3600)
        {
            WriteError($"Invalid --timeout '{raw}' (expected seconds 1-3600; default 30). " +
                       "For longer jobs sink the async work into package Editor code and poll a log marker via get_logs --filter");
            return -1;
        }
        return sec * 1000;
    }

    /// <summary>整型 flag:值存在且合法则赋值;存在但非法时报错并返回 false(调用方 return)。</summary>
    protected static bool ParseIntFlag(string? raw, string flagName, ref int value)
    {
        if (raw == null) return true;
        if (int.TryParse(raw, out var parsed)) { value = parsed; return true; }
        WriteError($"Invalid value for {flagName}: '{raw}' (expected an integer)");
        return false;
    }

    /// <summary>可空整型 flag(int?):同 <see cref="ParseIntFlag"/>。</summary>
    protected static bool ParseIntFlag(string? raw, string flagName, ref int? value)
    {
        if (raw == null) return true;
        if (int.TryParse(raw, out var parsed)) { value = parsed; return true; }
        WriteError($"Invalid value for {flagName}: '{raw}' (expected an integer)");
        return false;
    }

    /// <summary>布尔 flag:非法值(如数字 0/1)报错而不是静默保持默认。</summary>
    protected static bool ParseBoolFlag(string? raw, string flagName, ref bool value)
    {
        if (raw == null) return true;
        if (bool.TryParse(raw, out var parsed)) { value = parsed; return true; }
        WriteError($"Invalid value for {flagName}: '{raw}' (expected true or false)");
        return false;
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

            // 1. 显示 reminder（Unity 端 10% 概率附加，鼓励复用 addon）。
            //    走 stderr：stdout 只保留命令数据，机器消费者（jq/行数统计）不被随机插行毒化
            if (root.TryGetProperty("_reminder", out var reminderElem) &&
                reminderElem.ValueKind == JsonValueKind.String)
            {
                var reminder = reminderElem.GetString();
                if (!string.IsNullOrEmpty(reminder))
                {
                    var origColor = Console.ForegroundColor;
                    Console.ForegroundColor = ConsoleColor.DarkGray; // 低对比度，不抢眼
                    Console.Error.WriteLine(reminder);
                    Console.ForegroundColor = origColor;
                }
            }

            // 2. 检查外层 success
            if (root.TryGetProperty("success", out var successElem) &&
                successElem.ValueKind == JsonValueKind.False)
            {
                if (root.TryGetProperty("error", out var errorObj))
                    WriteError(ExtractErrorMessage(errorObj), "unity");
                return true;
            }
            return false;
        }
        catch
        {
            // 解析失败此前返回 false——调用方把协议垃圾当"正常数据"继续打印，损坏被伪装成
            // "成功但内容乱码"（silent_failure 审查 2026-10-28 的唯一真缺陷）。
            // 改为明确报错并返回 true（已处理），调用方停止把响应当数据打印。
            var head = jsonStr.Length > 120 ? jsonStr.Substring(0, 120) + "..." : jsonStr;
            WriteError($"Unity response is not valid JSON: {head}", "protocol");
            return true;
        }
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

    /// <summary>
    /// 异步桩响应（scan_tests / run_tests：立即返回 task_id，结果靠轮询）的文本渲染。两条命令的
    /// 响应信封同形（status / message / task_id / timestamp），各自曾带一份逐字节相同的打印方法。
    /// </summary>
    protected static void PrintTestTaskStub(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (CheckAndWriteError(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var result) ||
                result.ValueKind != JsonValueKind.Object) return;

            var status = GetStringProperty(result, "status") ?? "";
            var message = GetStringProperty(result, "message") ?? "";
            var taskId = GetStringProperty(result, "task_id");
            var timestamp = GetStringProperty(root, "timestamp");

            if (status == "error")
            {
                WriteError(message, "unity");
                return;
            }

            Console.WriteLine(message);
            if (!string.IsNullOrEmpty(taskId) && !string.IsNullOrEmpty(timestamp))
            {
                Console.WriteLine($"Task: {taskId}");
                Console.WriteLine($"Wait: UnityUse await_log --filter \"task completed id={taskId}\" --since \"{timestamp}\"");
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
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

    /// <summary>
    /// 读一个"字符串或字符串数组"形态的属性并渲染成一行：字符串原样；数组逗号拼接；
    /// 缺失或其他类型返回 "-"。（click_ui 的 handlers_invoked、fill_input_field 的 events_fired
    /// 曾各带一份相同实现，只差属性名。）
    /// </summary>
    protected static string GetStringOrArrayProperty(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return "-";
        if (prop.ValueKind == JsonValueKind.String) return prop.GetString() ?? "-";
        if (prop.ValueKind == JsonValueKind.Array)
            return string.Join(",", prop.EnumerateArray().Select(e => e.GetString()));
        return "-";
    }

    /// <summary>
    /// execute_code / execute_script / execute_stdin 共用的 --args / --args-file 解析：
    /// --args-file 优先（从文件读 JSON，绕开 Windows 命令行对反斜杠+引号的转义地狱），严格 JSON
    /// 解析失败后走 NormalizeJsonArgs 兜底（PowerShell/CMD 外层引号风格）。三条命令曾各抄一份，
    /// execute_stdin 份在拷贝中丢了兜底——同样的单引号转义 JSON 两条命令成功、第三条失败。
    /// 返回 false = 已写错误，调用方直接 return。
    /// </summary>
    protected static bool TryParseScriptArgs(string? argsFile, string? argsJson, out Dictionary<string, object>? scriptArgs)
    {
        scriptArgs = null;
        if (!string.IsNullOrEmpty(argsFile))
        {
            try
            {
                argsJson = File.ReadAllText(argsFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                WriteError($"Failed to read --args-file '{argsFile}': {ex.Message}");
                return false;
            }
        }
        if (string.IsNullOrEmpty(argsJson)) return true;
        try
        {
            scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(argsJson);
            return true;
        }
        catch (JsonException)
        {
            try
            {
                var normalized = NormalizeJsonArgs(argsJson);
                scriptArgs = JsonSerializer.Deserialize<Dictionary<string, object>>(normalized);
                return true;
            }
            catch (JsonException ex)
            {
                WriteError($"Invalid JSON for --args: {ex.Message}");
                WriteError($"Received: {argsJson}");
                return false;
            }
        }
    }

    /// <summary>
    /// click_ui / fill_input_field 共用的 --id 解析：非空时解析为 int 写入 instance_id，
    /// 非整数写错误并返回 false（两份拷贝曾含同款报错文案）。
    /// </summary>
    protected static bool TryAddInstanceIdParam(Dictionary<string, object?> paramDict, string? idStr)
    {
        if (idStr == null) return true;
        if (!int.TryParse(idStr, out var id))
        {
            WriteError($"Invalid value for --id: '{idStr}' (expected an integer InstanceId; use a path positional for paths)");
            return false;
        }
        paramDict["instance_id"] = id;
        return true;
    }

    protected static string NormalizeJsonArgs(string argsJson)
    {
        argsJson = argsJson.Trim();

        // 1. Remove outer single quotes: '{"name":"Enemy"}' -> {"name":"Enemy"}
        // NU-174：单字符引号（--args '"' / --args "'"）对同一字符 StartsWith/EndsWith 同时
        // 成立，[1..^1] 会切出负长度崩溃——长度 < 2 不剥离，留给 JSON 解析报用法错误
        if (argsJson.Length >= 2 && argsJson.StartsWith('\'') && argsJson.EndsWith('\''))
        {
            argsJson = argsJson[1..^1];
        }
        // 2. Remove outer double quotes: "{\"name\":\"Enemy\"}" -> {\"name\":\"Enemy\"}
        else if (argsJson.Length >= 2 && argsJson.StartsWith('"') && argsJson.EndsWith('"'))
        {
            argsJson = argsJson[1..^1];
        }

        // 3. Unescape backslash-escaped quotes (PowerShell style): {\"name\":\"Enemy\"} -> {"name":"Enemy"}
        argsJson = argsJson.Replace("\\\"", "\"");

        return argsJson;
    }

    protected static async Task ExecuteCodeAsync(string code, string? contextPath, Dictionary<string, object>? args, int timeoutMs)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new ExecuteCodeParameters
            {
                Code = code,
                ContextObjectPath = contextPath,
                Args = args
            };

            var response = await connection.SendCommandAsync("execute_code", parameters, timeoutMs);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            ExecuteScriptCommand.PrintScriptResult(response);
        });
    }

    #region 配置保存回显

    /// <summary>
    /// 保存连接配置后回显"目录新建"提示（2026-10-24）：.unityuse 跟随进程 CWD，
    /// shell 一旦 cd 漂移配置就静默落在错误位置——新建时把完整路径亮给 agent。
    /// 文本模式走 stdout；JSON 模式走 stderr（stdout 契约是单个可解析 JSON 文档）。
    /// </summary>
    protected static void ReportConfigDirCreated(string? dirCreatedNote)
    {
        if (dirCreatedNote == null) return;
        if (CliOptions.JsonMode) Console.Error.WriteLine(dirCreatedNote);
        else Console.WriteLine(dirCreatedNote);
    }

    #endregion

    #region 参数解析（ParseFlags / GetFlag）

    /// <summary>
    /// optionalNumericFlags：=N 始终记录 N；空格形式只在下一 token 为整数时消费它，
    /// 否则记录空字符串，由调用方应用自己的默认值，避免吞掉 positional target 或后续 flag。
    /// </summary>
    protected static Dictionary<string, string>? ParseFlags(
        string[] args,
        HashSet<string> knownFlags,
        HashSet<string> boolFlags,
        out List<string> positionals,
        HashSet<string>? optionalNumericFlags = null)
    {
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            // 选项 token：--xxx 与单横线 -x 同一套 =值拆分（NU-175：usage 明写 -t=<TypeName>，
            // 此前单横线不拆 =，-t=Button 被当整个选项名报 Unknown option）。裸 "-" 与纯负数
            // 不是选项——后者是常见的位置参数（负 InstanceId）
            var isDoubleDash = arg.StartsWith("--", StringComparison.Ordinal);
            var isSingleDash = !isDoubleDash && arg.Length > 1 && arg.StartsWith('-') && !IsNumber(arg);
            if (isDoubleDash || isSingleDash)
            {
                var eqIdx = arg.IndexOf('=');
                var flagName = eqIdx >= 0 ? arg.Substring(0, eqIdx) : arg;
                var optionalNumeric = optionalNumericFlags?.Contains(flagName) == true;

                if (!knownFlags.Contains(flagName))
                {
                    WriteUnknownOption(flagName, knownFlags);
                    return null;
                }

                if (eqIdx >= 0)
                {
                    var value = arg.Substring(eqIdx + 1);
                    if (optionalNumeric)
                    {
                        flags[flagName] = value;
                    }
                    else if (boolFlags.Contains(flagName))
                    {
                        // bool 开关的显式赋值形式（2026-10 修复）：--flag=true|false（大小写不敏感，1/0 亦接受）。
                        // 此前 =value 原样入表而调用点按"出现即 true"消费，--flag=false 被静默强制为 true；
                        // 非法值（如 =yes）也一并显式报错，不再静默吞掉
                        if (!TryNormalizeBoolSwitchValue(value, out var normalized))
                        {
                            WriteError($"Invalid value for {flagName}: '{value}' (expected true or false; 1 or 0 also accepted)");
                            return null;
                        }
                        flags[flagName] = normalized;
                    }
                    else
                    {
                        flags[flagName] = value;
                    }
                }
                else if (optionalNumeric)
                {
                    if (i + 1 < args.Length && IsNumber(args[i + 1]))
                        flags[flagName] = args[++i];
                    else
                        flags[flagName] = "";
                }
                else if (boolFlags.Contains(flagName))
                {
                    flags[flagName] = "true";
                }
                else if (i + 1 < args.Length && IsArgValue(args[i + 1]))
                {
                    flags[flagName] = args[++i];
                }
                else
                {
                    WriteError($"Option {flagName} requires a value");
                    return null;
                }
            }
            else
            {
                // 含裸负数（如 get_object -14568）：负的 InstanceId 常见，此前被当成
                // 未知选项拒绝（agent 反馈）。纯数字 token 一律按位置参数处理
                positionals.Add(arg);
            }
        }

        return flags;
    }

    /// <summary>纯（含负号的）整数 token，如 "-14568" / "12345"。</summary>
    private static bool IsNumber(string s) => s.Length > 1 && s[0] == '-' && int.TryParse(s, out _)
                                              || int.TryParse(s, out _);

    /// <summary>选项的空格形式取值是否合法：非 "-" 开头，或负数（如 --id -14568）。</summary>
    private static bool IsArgValue(string s) => !s.StartsWith('-') || IsNumber(s);

    protected static string? GetFlag(Dictionary<string, string> flags, params string[] names)
    {
        foreach (var name in names)
        {
            if (flags.TryGetValue(name, out var value))
                return value;
        }
        return null;
    }

    /// <summary>
    /// 读取 bool 开关（2026-10 修复配套）：缺失 → false；"true"/"false" → 对应值。
    /// ParseFlags 已把裸开关记为 "true"、=1/=0 规范化为 "true"/"false"，正常路径不会
    /// 走到报错分支；防御：值不可解析（如该 flag 未按 bool 开关注册）时 WriteError
    /// 并返回 false——不再出现"只要出现就为 true"的静默反语义。
    /// </summary>
    protected static bool GetBoolFlag(Dictionary<string, string> flags, params string[] names)
    {
        var raw = GetFlag(flags, names);
        if (raw == null) return false;
        if (TryNormalizeBoolSwitchValue(raw, out var normalized)) return normalized == "true";
        WriteError($"Invalid value for {names[0]}: '{raw}' (expected true or false; 1 or 0 also accepted)");
        return false;
    }

    /// <summary>bool 开关赋值的合法值：true/false（大小写不敏感）与 1/0；统一规范化为小写 "true"/"false"。</summary>
    private static bool TryNormalizeBoolSwitchValue(string raw, out string normalized)
    {
        switch (raw.ToLowerInvariant())
        {
            case "true":
            case "1":
                normalized = "true";
                return true;
            case "false":
            case "0":
                normalized = "false";
                return true;
            default:
                normalized = "";
                return false;
        }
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

    /// <summary>
    /// 失败披露的对象行（NU-127）：计数加最后 3 个名字。失败前已创建几十上百个对象时，逐条清单会把
    /// 真正的 Errors 挤出首屏，而且与末尾的 LAST_CREATED_OBJECTS hint 重复；完整列表在 --json 里。
    /// protected 而非 private：CliArgumentTests 经 ParserProbe 探针锁定格式。
    /// </summary>
    protected static string FormatObjectsSummary(List<string> names, int truncatedCreations)
    {
        truncatedCreations = Math.Max(0, truncatedCreations);
        var shown = names.Skip(Math.Max(0, names.Count - 3)).ToList();
        var detail = shown.Count == 0
            ? ""
            : names.Count > 3
                ? $" (last: {string.Join(", ", shown)} — the full list is in --json)"
                : $" ({string.Join(", ", shown)})";
        var truncation = truncatedCreations > 0
            ? $" [+{truncatedCreations} creations not listed by the 200-entry budget]"
            : "";
        return $"Objects created/modified before the failure: {names.Count + truncatedCreations}{detail}{truncation}";
    }

    /// <summary>
    /// 大小写不敏感 Levenshtein（unknown-option 的 did-you-mean 用）。与包侧
    /// FuzzyHint.Distance 是同一算法的镜像实现——CLI 与包跨程序集互不可引用（NU-89 的
    /// 共享源码方案落地前只能各留一份），两侧由同一组测试向量锁定（CliArgumentTests 与
    /// 包侧 FuzzyHintTests 共享向量集）：改动任一侧必须同步实现与向量。
    /// </summary>
    protected static int LevenshteinDistance(string a, string b)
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
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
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
