using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services;

/// <summary>
/// 连接管理器接口
/// </summary>
public interface IConnectionManager
{
    ConnectionState State { get; }
    string? CurrentProject { get; }
    bool IsConnected { get; }

    IReadOnlyList<PipeInfo> ScanPipes(string? query = null, bool includeLan = false);
    Task<IReadOnlyList<PipeInfo>> ScanPipesEnrichedAsync(string? query = null, bool includeLan = false);
    Task<ConnectResult> ConnectAsync(string pipeName, bool includeAddons = false);
    Task<ConnectResult> ConnectTcpAsync(string host, int port, bool includeAddons = false, string? token = null);
    Task DisconnectAsync();
    Task<string?> SendCommandAsync(string command, object? parameters = null, int timeoutMs = 5000);
}

/// <summary>
/// 连接管理器实现
/// </summary>
public class ConnectionManager : IConnectionManager, IDisposable
{
    public const int ConnectTimeoutMs = 10000;
    public const int DefaultTimeoutMs = 5000;
    public const int ScriptExecutionTimeoutMs = 30000;
    public const int ScreenshotTimeoutMs = 15000;

    // Snake case JSON 序列化选项（与 Unity 端 JsonUtility 兼容）
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public string? CurrentProject { get; private set; }
    public bool IsConnected => State == ConnectionState.Connected && (_pipe?.IsConnected ?? false) || (_tcpStream?.CanRead ?? false);
    public bool IsTcp => _tcpStream != null;
    public bool IsRemote => IsTcp && _tcpHost != null && !IsLocalhost(_tcpHost);

    private NamedPipeClientStream? _pipe;
    private TcpClient? _tcpClient;
    private Stream? _tcpStream;
    private string? _tcpHost;
    private readonly object _lock = new();

    // 已建立连接的目标快照（TryGetConnectedTarget 供轮询类调用方逐轮重连——
    // 单实例串行管道下，长等待必须每轮新鲜连接，否则槽位被独占且跨重载即死）
    private string? _connectedPipeName;
    private int? _connectedTcpPort;
    private string? _connectedToken;

    /// <summary>已建立连接的重连目标。NamedPipe 连接后 pipeName 非空；TCP 连接后 tcpHost/tcpPort 非空。
    /// 未连接（或已清理）返回 false。</summary>
    public bool TryGetConnectedTarget(out string? pipeName, out string? tcpHost, out int? tcpPort, out string? token)
    {
        if (_connectedPipeName != null)
        {
            pipeName = _connectedPipeName; tcpHost = null; tcpPort = null; token = null;
            return true;
        }
        if (_tcpHost != null && _connectedTcpPort != null)
        {
            pipeName = null; tcpHost = _tcpHost; tcpPort = _connectedTcpPort; token = _connectedToken;
            return true;
        }
        pipeName = null; tcpHost = null; tcpPort = null; token = null;
        return false;
    }

        /// <summary>
        /// 扫描可用的连接。默认仅枚举本地 NamedPipe（零网络、零等待）；
        /// includeLan=true 时额外发 UDP 探测（v2 probe-response）发现局域网 Player——
        /// 需 Player 侧 UnityUseRuntimeServer 开启 _enableLanDiscovery（默认关，
        /// 2026-10-21 两端显式开启）。IReadOnlyList:急切建表 + 消费方普遍要
        /// Count/索引,免掉各自的 ToList 拷贝
        /// </summary>
        public IReadOnlyList<PipeInfo> ScanPipes(string? query = null, bool includeLan = false)
        {
            var localPipes = NamedPipeEnumerator.ListPipes(query);
            if (!includeLan)
                return localPipes;

            // 远程 UDP 信标发现（失败不影响本地结果）
            List<PipeInfo> remotePipes;
            try
            {
                remotePipes = UdpBeaconListener.Discover(query, timeoutMs: 2000).ToList();
            }
            catch
            {
                remotePipes = new List<PipeInfo>();
            }

        // 合并去重（按 Name 去重，本地优先）
        var seen = new HashSet<string>();
        var results = new List<PipeInfo>();
        foreach (var p in localPipes.Concat(remotePipes))
        {
            if (seen.Add(p.Name))
                results.Add(p);
        }
        return results;
    }

    /// <summary>
    /// 扫描 + 逐实例 ping 富化（2026-10-27 路径寻址）：为每个实例回填 ProjectPath /
    /// UnityVersion / IsEditor / Responding。并行探测（信号量限流），每探针独立连接、
    /// 独立超时；探测失败的实例 Responding=false 仍保留在列表里——"有套接字文件但
    /// 不应答"（主循环被堵/半死进程）本身是要暴露的状态。全量枚举后再按 query 过滤：
    /// 路径匹配只有拿到 ping 的 ProjectPath 才做得了。
    /// </summary>
    public async Task<IReadOnlyList<PipeInfo>> ScanPipesEnrichedAsync(string? query = null, bool includeLan = false)
    {
        var pipes = ScanPipes(null, includeLan);
        await ProbePipesAsync(pipes);

        if (!string.IsNullOrEmpty(query))
        {
            pipes = pipes.Where(p =>
                p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (p.ProjectPath != null && p.ProjectPath.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
        return pipes;
    }

    /// <summary>并行探测全部实例（信号量限流 4，单探针独立超时）。</summary>
    public static async Task ProbePipesAsync(IReadOnlyList<PipeInfo> pipes, int timeoutMs = 3000)
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(pipes.Select(async p =>
        {
            await gate.WaitAsync();
            try { await ProbePipeAsync(p, timeoutMs); }
            catch { p.Responding = false; }
            finally { gate.Release(); }
        }));
    }

    /// <summary>
    /// 单实例探测：连接 + ping + 回填富化字段。只读元数据，全程用独立连接，
    /// 绝不触碰调用方 ConnectionManager 的实例连接状态（_pipe/_tcp*）。
    /// </summary>
    public static async Task ProbePipeAsync(PipeInfo pipe, int timeoutMs = 3000)
    {
        pipe.Responding = false;

        if (pipe.IsRemote)
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await client.ConnectAsync(pipe.Host!, pipe.Port!.Value, cts.Token);
            var stream = client.GetStream();
            var pingRequest = BuildPingJson(includeAddons: false, out var expectedPingId);
            var response = await PipeProtocol.SendAndWaitAsync(stream, pingRequest, cts.Token);
            if (response == null) return;
            ValidateResponseEnvelope(response, expectedPingId);
            // 受保护 Player 对未鉴权 ping 回 AUTH_REQUIRED+nonce：有应答即活，
            // 元数据以信标广播为准（不追加）
            if (ExtractAuthNonce(response) != null)
            {
                pipe.Responding = true;
                return;
            }
            ApplyPing(pipe, ParsePingResponse(response, expectedPingId));
            return;
        }

        var pipeName = pipe.Name.StartsWith(@"\\.\pipe\", StringComparison.Ordinal)
            ? pipe.Name.Substring(@"\\.\pipe\".Length)
            : pipe.Name;
        using var namedPipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var probeCts = new CancellationTokenSource(timeoutMs);
        await namedPipe.ConnectAsync(probeCts.Token);
        var request = BuildPingJson(includeAddons: false, out var pingId);
        var resp = await PipeProtocol.SendAndWaitAsync(namedPipe, request, probeCts.Token);
        if (resp == null) return;
        ApplyPing(pipe, ParsePingResponse(resp, pingId));
    }

    private static void ApplyPing(PipeInfo pipe, PingResponse? ping)
    {
        if (ping == null || !ping.Success) return;
        pipe.Responding = true;
        pipe.ProjectPath = ping.ProjectPath;
        pipe.UnityVersion = ping.UnityVersion;
        pipe.IsEditor = ping.IsEditor;
    }

    /// <summary>
    /// 连接到 Unity 编辑器
    /// </summary>
    public async Task<ConnectResult> ConnectAsync(string pipeName, bool includeAddons = false)
    {
        lock (_lock)
        {
            // 检查连接状态，如果管道已断开则自动清理
            if (State != ConnectionState.Disconnected)
            {
                // 管道实际已断开，自动清理后允许重连
                if (_pipe == null || !_pipe.IsConnected)
                {
                    Logger.Debug("[ConnectionManager] Pipe disconnected, auto-cleanup before reconnect");
                    try { _pipe?.Dispose(); } catch { }
                    _pipe = null;
                    CurrentProject = null;
                    State = ConnectionState.Disconnected;
                }
                else
                {
                    return new ConnectResult
                    {
                        Success = false,
                        Error = "Already connected. Disconnect first."
                    };
                }
            }

            State = ConnectionState.Connecting;
        }

        try
        {
            // 处理管道名称格式
            var actualPipeName = pipeName;
            if (pipeName.StartsWith(@"\\.\pipe\", StringComparison.Ordinal))
            {
                actualPipeName = pipeName.Substring(@"\\.\pipe\".Length);
            }

            Logger.Debug($"[ConnectionManager] Creating pipe client for {actualPipeName}");
            _pipe = new NamedPipeClientStream(".", actualPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

            using var cts = new CancellationTokenSource(ConnectTimeoutMs);
            Logger.Debug("[ConnectionManager] Connecting...");
            await _pipe.ConnectAsync(cts.Token);
            Logger.Debug($"[ConnectionManager] Connected! IsConnected={_pipe.IsConnected}");

            // 发送 ping 命令验证连接
            Logger.Debug("[ConnectionManager] Sending ping...");
            var pingResult = await SendPingAsync(includeAddons);
            Logger.Debug($"[ConnectionManager] Ping result: {pingResult}");
            if (pingResult == null || !pingResult.Success)
            {
                _pipe.Dispose();
                _pipe = null;
                State = ConnectionState.Disconnected;

                // 能走到这里说明管道连接已成功（后台线程在应答），但命令没被处理——
                // 命令处理要经过主线程分发，主循环不转 ping 就永远没有响应。
                // 与"域重载"（管道直接消失）可区分，如实提示最可能的原因
                return new ConnectResult
                {
                    Success = false,
                    Error = "Unity is not processing commands: the pipe is alive and accepts connections, " +
                            "but the editor main loop is not pumping (modal dialog? synchronous import or " +
                            "long-running main-thread work? process suspended?). Dismiss any modal dialog " +
                            "and check the editor/main-thread state, then retry."
                };
            }

            CurrentProject = ExtractProjectName(pipeName);
            State = ConnectionState.Connected;
            _connectedPipeName = actualPipeName;
            _connectedTcpPort = null;
            _connectedToken = null;

            return new ConnectResult
            {
                Success = true,
                ProjectName = CurrentProject,
                UnityVersion = pingResult.UnityVersion,
                RenderPipeline = pingResult.RenderPipeline,
                CurrentScene = pingResult.CurrentScene,
                IsPlaying = pingResult.IsPlaying,
                RunInBackground = pingResult.RunInBackground,
                EditorInteractionMode = pingResult.EditorInteractionMode,
                PackageIsLink = pingResult.PackageIsLink,
                PackagePath = pingResult.PackagePath,
                ProjectPath = pingResult.ProjectPath,
                IsEditor = pingResult.IsEditor,
                Addons = pingResult.Addons
            };
        }
        catch (TimeoutException)
        {
            _pipe?.Dispose();
            _pipe = null;
            State = ConnectionState.Disconnected;

            return new ConnectResult
            {
                Success = false,
                Error = "Connection timed out. The pipe may be busy (another client is connected) or Unity is not responding."
            };
        }
        catch (IOException ex)
        {
            _pipe?.Dispose();
            _pipe = null;
            State = ConnectionState.Disconnected;

            return new ConnectResult
            {
                Success = false,
                Error = $"Pipe error: {ex.Message}. Another client may be using the connection."
            };
        }
        catch (Exception ex)
        {
            _pipe?.Dispose();
            _pipe = null;
            State = ConnectionState.Disconnected;

            return new ConnectResult
            {
                Success = false,
                // 带管道名(2026-10):.NET 管道异常的消息不含路径("Access to the path is denied."
                // 不说是哪个路径),排查 IL 标签/ACL 问题时全靠猜——这里补上
                Error = $"Connection failed (pipe \\\\.\\pipe\\{pipeName}): {ex.Message}" +
                        (ex is UnauthorizedAccessException
                            ? " — if this persists, check the exe's NTFS integrity level (icacls <exe>; Low IL blocks pipes created by other processes)"
                            : "")
            };
        }
    }

    /// <summary>
    /// 通过 TCP 连接到远程 Unity Player。服务端配了配对令牌时自动完成挑战-响应
    /// （token 为空且服务端索要鉴权 → 返回带指引的失败，不静默）。
    /// </summary>
    public async Task<ConnectResult> ConnectTcpAsync(string host, int port, bool includeAddons = false, string? token = null)
    {
        lock (_lock)
        {
            // 清理旧连接
            CleanupConnection();
            State = ConnectionState.Connecting;
        }

        try
        {
            _tcpClient = new TcpClient();
            _tcpHost = host;
            using var cts = new CancellationTokenSource(ConnectTimeoutMs);
            await _tcpClient.ConnectAsync(host, port, cts.Token);
            _tcpStream = _tcpClient.GetStream();

            // ping 验证（含配对鉴权：受保护 Player 对 ping 回 AUTH_REQUIRED+nonce）
            var (pingResult, authError) = await SendPingTcpWithAuthAsync(includeAddons, token);
            if (authError != null)
            {
                CleanupConnection();
                return new ConnectResult { Success = false, Error = authError };
            }
            if (pingResult == null || !pingResult.Success)
            {
                CleanupConnection();
                return new ConnectResult { Success = false, Error = "Failed to communicate with remote Player" };
            }

            CurrentProject = $"{host}:{port}";
            State = ConnectionState.Connected;
            _connectedPipeName = null;
            _connectedTcpPort = port;
            _connectedToken = token;

            return new ConnectResult
            {
                Success = true,
                ProjectName = CurrentProject,
                UnityVersion = pingResult.UnityVersion,
                RenderPipeline = pingResult.RenderPipeline,
                CurrentScene = pingResult.CurrentScene,
                IsPlaying = pingResult.IsPlaying,
                RunInBackground = pingResult.RunInBackground,
                EditorInteractionMode = pingResult.EditorInteractionMode,
                PackageIsLink = pingResult.PackageIsLink,
                PackagePath = pingResult.PackagePath,
                ProjectPath = pingResult.ProjectPath,
                IsEditor = pingResult.IsEditor,
                Addons = pingResult.Addons
            };
        }
        catch (Exception ex)
        {
            CleanupConnection();
            return new ConnectResult { Success = false, Error = $"TCP connection failed: {ex.Message}" };
        }
    }

    /// <summary>
    /// 断开连接
    /// </summary>
    public Task DisconnectAsync()
    {
        lock (_lock)
        {
            CleanupConnection();
        }
        return Task.CompletedTask;
    }

    private void CleanupConnection()
    {
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;

        try { _tcpStream?.Dispose(); } catch { }
        _tcpStream = null;

        try { _tcpClient?.Dispose(); } catch { }
        _tcpClient = null;
        _tcpHost = null;
        _connectedPipeName = null;
        _connectedTcpPort = null;
        _connectedToken = null;

        CurrentProject = null;
        State = ConnectionState.Disconnected;
    }

    private static bool IsLocalhost(string host)
    {
        if (host == "localhost" || host == "127.0.0.1" || host == "::1")
            return true;
        // Check if it's a local IP
        try
        {
            var hostEntry = System.Net.Dns.GetHostEntry(host);
            var localEntry = System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName());
            foreach (var addr in hostEntry.AddressList)
            {
                foreach (var localAddr in localEntry.AddressList)
                {
                    if (addr.Equals(localAddr))
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// 发送命令到 Unity 并等待响应
    /// </summary>
    public async Task<string?> SendCommandAsync(string command, object? parameters = null, int timeoutMs = DefaultTimeoutMs)
    {
        // 判断连接类型
        Stream? stream;
        if (_pipe != null && _pipe.IsConnected)
            stream = _pipe;
        else if (_tcpStream != null && _tcpStream.CanRead)
            stream = _tcpStream;
        else
            throw new InvalidOperationException("Connection to Unity was lost. Reconnect and try again.");

        // 将参数序列化为 JSON 字符串
        // 如果 parameters 是字符串，直接使用（假设已经是 JSON 格式）
        string? parametersJson;
        if (parameters is string str)
        {
            parametersJson = str;
        }
        else if (parameters != null)
        {
            parametersJson = JsonSerializer.Serialize(parameters, JsonOptions);
        }
        else
        {
            parametersJson = null;
        }

        var request = new CommandRequest
        {
            Id = Guid.NewGuid().ToString(),
            Command = command,
            ParametersJson = parametersJson
        };

        var json = JsonSerializer.Serialize(request, JsonOptions);
        Logger.Debug($"[ConnectionManager] Sending command: {json}");

        using var cts = new CancellationTokenSource(timeoutMs);

        // 发送与等响应分两个阶段:发送阶段失败 = 命令未送达(可安全重试,异常类型不变);
        // 发出后等不到响应 = 命令可能已在 Unity 执行/排队,重试会重复副作用——
        // 专用异常让上层重试策略能区分这两种此前无法区分的 OperationCanceledException
        // sentAt 是本机发送时刻（与 Unity 信封 timestamp 同一时区基准）：本地管道上它必然
        // 早于服务端打的一切效应日志，是超时场景下唯一合法的 get_logs/await_log --since 锚。
        var sentAt = DateTime.Now.ToString("o");
        await PipeProtocol.SendAsync(stream, json, cts.Token);

        string? response;
        try
        {
            response = await PipeProtocol.ReceiveAsync(stream, cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new ResponseTimeoutException(
                $"No response from Unity within {timeoutMs}ms (request id={request.Id}, sent at {sentAt}). " +
                "The command WAS sent and may already have been (or still be) executed on the Unity side — do NOT " +
                "blindly retry side-effecting commands. When it finishes, Unity logs the dead response with this " +
                $"request id; await it with await_log --filter \"{request.Id}\" --since \"{sentAt}\", or " +
                $"verify the outcome with get_logs --since \"{sentAt}\" / re-reading the scene state.");
        }
        catch (IOException ex)
        {
            throw new ResponseReceiveException(
                "Connection lost while receiving the response AFTER the command was sent. The command may already " +
                $"have executed on the Unity side; do NOT blindly retry it. Underlying I/O error: {ex.Message}", ex);
        }

        Logger.Debug($"[ConnectionManager] Command response: {response}");

        // EOF 保留既有 null 语义；只有实际收到帧才做信封关联与形状校验。
        if (response != null) ValidateResponseEnvelope(response, request.Id);
        return response;
    }

    private async Task<PingResponse?> SendPingAsync(bool includeAddons = false)
    {
        if (_pipe == null || !_pipe.IsConnected) return null;
        return await DoPing(_pipe, includeAddons);
    }

    private async Task<PingResponse?> SendPingTcpAsync(bool includeAddons = false)
    {
        if (_tcpStream == null || !_tcpStream.CanRead) return null;
        return await DoPing(_tcpStream, includeAddons);
    }

    /// <summary>
    /// 带配对鉴权的 TCP ping（2026-10-27）。返回 (ping, authError)：
    /// authError 非空 = 鉴权不可完成（无 token / proof 被拒），ping 为 null。
    /// </summary>
    private async Task<(PingResponse? ping, string? authError)> SendPingTcpWithAuthAsync(bool includeAddons, string? token)
    {
        var stream = _tcpStream;
        if (stream == null || !stream.CanRead) return (null, null);

        var request = BuildPingJson(includeAddons, out var pingId);
        var response = await PipeProtocol.SendAndWaitAsync(stream, request, new CancellationTokenSource(3000).Token);
        if (response != null) ValidateResponseEnvelope(response, pingId);

        var nonce = ExtractAuthNonce(response);
        if (nonce != null)
        {
            if (string.IsNullOrEmpty(token))
            {
                return (null,
                    "This Player requires a pairing token (AUTH_REQUIRED). Pair with: " +
                    $"pair {host_display()} --token <token>  (token was set on the Player's UnityUseRuntimeServer component)");
            }

            var proof = PairingAuth.ComputeProof(PairingAuth.HashToken(token!), nonce);
            var authRequest = JsonSerializer.Serialize(new CommandRequest
            {
                Id = Guid.NewGuid().ToString(),
                Command = "auth",
                ParametersJson = JsonSerializer.Serialize(new { proof }, JsonOptions)
            }, JsonOptions);
            var authResponse = await PipeProtocol.SendAndWaitAsync(stream, authRequest, new CancellationTokenSource(3000).Token);
            if (authResponse == null || !authResponse.Contains("\"success\":true", StringComparison.Ordinal))
            {
                return (null,
                    "Pairing rejected (AUTH_FAILED): wrong token for this Player. " +
                    "Re-pair with the token set on the Player's UnityUseRuntimeServer component.");
            }

            // 鉴权通过：重新 ping（新 id，旧 id 的响应已被 auth 流程消费）
            response = await PipeProtocol.SendAndWaitAsync(
                stream, BuildPingJson(includeAddons, out pingId), new CancellationTokenSource(3000).Token);
        }

        return (ParsePingResponse(response, pingId), null);

        string host_display() => _tcpHost != null ? $"{_tcpHost}:{(_tcpClient?.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Port ?? 0}" : "<host:port>";
    }

    /// <summary>受保护服务端的 AUTH_REQUIRED 响应（顶层 nonce）→ nonce；否则 null。</summary>
    private static string? ExtractAuthNonce(string? response)
    {
        if (string.IsNullOrEmpty(response) || !response.Contains("AUTH_REQUIRED", StringComparison.Ordinal))
            return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(response);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) &&
                error.TryGetProperty("code", out var code) &&
                code.GetString() == "AUTH_REQUIRED" &&
                root.TryGetProperty("nonce", out var nonce))
            {
                return nonce.GetString();
            }
        }
        catch { /* 帧畸形按非鉴权响应处理 */ }
        return null;
    }

    /// <summary>
    /// 已收到响应帧的关联/形状门。无 id 的旧式 {"Error":"..."} 是 Unity 侧保留契约，
    /// 原样放行；其余帧必须是对本请求的响应，并带布尔 success。EOF(null) 不进入此门。
    /// </summary>
    private static void ValidateResponseEnvelope(string response, string expectedId)
    {
        try
        {
            using var doc = JsonDocument.Parse(response);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ProtocolException("Unity response envelope must be a JSON object");

            if (!root.TryGetProperty("id", out var id) &&
                root.TryGetProperty("Error", out var legacyError) &&
                legacyError.ValueKind == JsonValueKind.String)
            {
                return;
            }

            if (id.ValueKind != JsonValueKind.String || id.GetString() == null)
                throw new ProtocolException("Unity response envelope is missing a string id");

            var actualId = id.GetString()!;
            if (!string.Equals(actualId, expectedId, StringComparison.Ordinal))
            {
                throw new ProtocolException(
                    $"Unity response id mismatch: expected '{expectedId}', received '{actualId}'. " +
                    "The response belongs to a different request and will not be delivered.");
            }

            if (!root.TryGetProperty("success", out var success) ||
                success.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
            {
                throw new ProtocolException("Unity response envelope is missing a boolean success field");
            }
        }
        catch (JsonException ex)
        {
            throw new ProtocolException("Unity response is not valid JSON", ex);
        }
    }

    private static string BuildPingJson(bool includeAddons, out string pingId)
    {
        pingId = Guid.NewGuid().ToString();
        return JsonSerializer.Serialize(new CommandRequest
        {
            Id = pingId,
            Command = "ping",
            ParametersJson = includeAddons ? JsonSerializer.Serialize(new { include_addons = true }, JsonOptions) : null
        }, JsonOptions);
    }

    private static PingResponse? ParsePingResponse(string? response, string expectedId)
    {
        if (response == null) return null;
        ValidateResponseEnvelope(response, expectedId);

        UnityCommandResponse<PingResult>? wrapper;
        try
        {
            wrapper = JsonSerializer.Deserialize<UnityCommandResponse<PingResult>>(response, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new ProtocolException($"Malformed ping response: {ex.Message}", ex);
        }

        if (wrapper == null)
            throw new ProtocolException("Malformed ping response: empty envelope");
        if (!wrapper.Success) return null;
        if (wrapper.Result == null)
            throw new ProtocolException("Malformed ping response: successful envelope has no result");
        if (!string.Equals(wrapper.Result.Status, "ok", StringComparison.Ordinal))
        {
            throw new ProtocolException(
                $"Ping response id '{expectedId}' carried a non-ping result " +
                $"(status '{wrapper.Result.Status ?? "<null>"}')");
        }

        return new PingResponse
        {
            Success = true,
            Status = wrapper.Result.Status,
            Timestamp = wrapper.Result.Timestamp,
            UnityVersion = wrapper.Result.UnityVersion,
            RenderPipeline = wrapper.Result.RenderPipeline,
            CurrentScene = wrapper.Result.CurrentScene,
            IsPlaying = wrapper.Result.IsPlaying,
            RunInBackground = wrapper.Result.RunInBackground,
            EditorInteractionMode = wrapper.Result.EditorInteractionMode,
            PackageIsLink = wrapper.Result.PackageIsLink,
            PackagePath = wrapper.Result.PackagePath,
            ProjectPath = wrapper.Result.ProjectPath,
            IsEditor = wrapper.Result.IsEditor,
            Addons = wrapper.Result.Addons
        };
    }

    private async Task<PingResponse?> DoPing(Stream stream, bool includeAddons = false)
    {
        try
        {
            var request = new CommandRequest
            {
                Id = Guid.NewGuid().ToString(),
                Command = "ping",
                // include_addons=true 时让 Unity 端在 ping 响应中附带 addon 列表（pair 用，普通工具调用不传）
                ParametersJson = includeAddons ? JsonSerializer.Serialize(new { include_addons = true }, JsonOptions) : null
            };

            var json = JsonSerializer.Serialize(request, JsonOptions);
            var response = await PipeProtocol.SendAndWaitAsync(stream, json, new CancellationTokenSource(3000).Token);
            Logger.Debug($"[ConnectionManager] Ping response: {response}");
            return ParsePingResponse(response, request.Id);
        }
        catch (ProtocolException)
        {
            throw;
        }
        catch(Exception e)
        {
            Logger.Error(e.ToString());
            return null;
        }
    }

    private static string ExtractProjectName(string pipeName)
    {
        var name = pipeName;

        if (pipeName.StartsWith("/tmp/", StringComparison.Ordinal))
        {
            name = pipeName.Substring("/tmp/".Length);
        }

        // BaseNameOf 处理 \\.\pipe\ 前缀、unity_use_ 前缀与 2026-10-27 哈希后缀
        return PipeName.BaseNameOf(name);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            CleanupConnection();
        }
        GC.SuppressFinalize(this);
    }
}
