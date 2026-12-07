#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// TCP 传输服务端。实现与 NamedPipeServer 相同的接口，
    /// 用于局域网远程连接（Player → CLI/MCP）。
    /// 协议完全复用：4字节 Int32 LE 长度前缀 + UTF-8 JSON。
    /// </summary>
    internal class TcpTransportServer : INamedPipeServer
    {
        private const string LogPrefix = "[UnityUse-TCP]";
        private const int MaxMessageSize = 256 * 1024;

        public string PipeName => $"tcp://0.0.0.0:{_port}";
        public bool IsRunning => _isRunning;
        public bool IsConnected => _tcpClient?.Connected ?? false;

        public event Action? OnConnected;
        public event Action? OnDisconnected;
        public event Action<string>? OnMessageReceived;

        private readonly int _port;
        /// <summary>配对鉴权（2026-10-27）：pairingHash = sha256(token) 的十六进制串。
        /// null/空 = 不鉴权（协议与历史版本逐字节一致）。仅 TCP 生效——本地管道
        /// 豁免（OS 已做同用户鉴权）。见 PairingAuth 的威胁模型说明。</summary>
        private readonly string? _pairingHash;
        // 每连接鉴权状态（单连接服务器：accept 新连接时重置）
        private string _authNonce = "";
        private bool _authenticated;
        private int _authFailures;
        private const int MaxAuthFailures = 3;
        private TcpListener? _listener;
        private TcpClient? _tcpClient;
        private NetworkStream? _stream;
        private readonly object _lock = new();
        private bool _isRunning;
        private CancellationTokenSource? _cts;
        private Task? _listenTask;

        public TcpTransportServer(int port, string? pairingHashHex = null)
        {
            _port = port;
            _pairingHash = string.IsNullOrEmpty(pairingHashHex) ? null : pairingHashHex;
        }

        public void Start()
        {
            if (_isRunning)
            {
                Debug.LogWarning($"{LogPrefix} Already running on port {_port}");
                return;
            }

            try
            {
                _listener = new TcpListener(IPAddress.Any, _port);
                _listener.Start();
                _isRunning = true;
                _cts = new CancellationTokenSource();
                _listenTask = Task.Run(() => ListenLoop(_cts.Token));
                Debug.Log($"{LogPrefix} Listening on port {_port}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix} Failed to start: {ex.Message}");
            }
        }

        public void Stop()
        {
            if (!_isRunning) return;

            _isRunning = false;
            _cts?.Cancel();

            lock (_lock)
            {
                try { _stream?.Dispose(); } catch { }
                try { _tcpClient?.Dispose(); } catch { }
                try { _listener?.Stop(); } catch { }
                _stream = null;
                _tcpClient = null;
                _listener = null;
            }

            try { _listenTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _listenTask = null;

            Debug.Log($"{LogPrefix} Stopped");
        }

        public void SendMessage(string message, string? commandLabel = null)
        {
            NetworkStream? stream;
            lock (_lock)
            {
                stream = _stream;
                if (stream == null || !stream.CanWrite)
                {
                    Debug.LogWarning($"{LogPrefix} Cannot send: not connected");
                    return;
                }
            }

            try
            {
                var buffer = Encoding.UTF8.GetBytes(message);
                var lengthBytes = BitConverter.GetBytes(buffer.Length);

                // 有界写:对端不读、缓冲填满时不冻结调用线程(主线程=整个 Player)
                var writeTask = Task.Run(() =>
                {
                    stream.Write(lengthBytes, 0, 4);
                    stream.Write(buffer, 0, buffer.Length);
                    stream.Flush();
                });
                if (!writeTask.Wait(WriteTimeoutMs))
                {
                    Debug.LogWarning($"{LogPrefix} Write timed out after {WriteTimeoutMs}ms (client not reading) — dropping connection" +
                                     $" [command: {commandLabel ?? "unknown"}, response {message.Length} chars]{UnityUse.Runtime.Communication.ResponseTrace.Tag(message)}");
                    HandleDisconnection(stream);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} Send failed: {ex.Message}" +
                                 $" [command: {commandLabel ?? "unknown"}, response {message.Length} chars]{UnityUse.Runtime.Communication.ResponseTrace.Tag(message)}");
                HandleDisconnection(stream);
            }
        }

        /// <summary>出站写超时(毫秒):对端不读时放弃连接而不是冻结调用线程。</summary>
        private const int WriteTimeoutMs = 2000;

        private async Task ListenLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _isRunning)
            {
                try
                {
                    // AcceptTcpClientAsync(CancellationToken) 在 Unity .NET 中不可用
                    // 用 Task.Run + Task.WhenAny 实现可取消的 Accept
                    var acceptTask = _listener!.AcceptTcpClientAsync();
                    var winner = await Task.WhenAny(acceptTask, Task.Delay(Timeout.Infinite, ct));
                    if (ct.IsCancellationRequested) break;

                    var client = await acceptTask;

                    // 单连接模式：新连接前断开旧连接
                    lock (_lock)
                    {
                        try { _stream?.Dispose(); } catch { }
                        try { _tcpClient?.Dispose(); } catch { }
                        _tcpClient = client;
                        _stream = client.GetStream();
                    }

                    Debug.Log($"{LogPrefix} Client connected: {client.Client.RemoteEndPoint}" +
                              (_pairingHash != null ? " (auth required)" : ""));
                    _authNonce = PairingAuth.GenerateNonce();
                    _authenticated = false;
                    _authFailures = 0;
                    RuntimeThreadDispatcher.Dispatch(() => OnConnected?.Invoke());

                    await ReadMessagesAsync(ct);
                }
                catch (OperationCanceledException) { break; }
                catch (SocketException ex)
                {
                    Debug.LogWarning($"{LogPrefix} Accept error: {ex.Message}");
                    await Task.Delay(1000, ct);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix} Listen error: {ex.Message}");
                    await Task.Delay(1000, ct);
                }
            }
        }

        private async Task ReadMessagesAsync(CancellationToken ct)
        {
            var lengthBuffer = new byte[4];

            while (!ct.IsCancellationRequested)
            {
                NetworkStream? stream;
                lock (_lock) { stream = _stream; }
                if (stream == null || !stream.CanRead) break;

                try
                {
                    // 读取 4 字节长度前缀
                    var totalRead = 0;
                    while (totalRead < 4)
                    {
                        // 不把 ct 传给 ReadAsync：Unity Mono 下带真实 CancellationToken 的
                        // NetworkStream.ReadAsync 会收不到已到达的数据（2026-10-27 无头鉴权
                        // 测试实测卡死首读）。取消语义由 Stop() 释放流触发的 IO 异常兜底。
                        var bytesRead = await stream.ReadAsync(lengthBuffer, totalRead, 4 - totalRead);
                        if (bytesRead == 0) { HandleDisconnection(); return; }
                        totalRead += bytesRead;
                    }

                    var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
                    if (messageLength < 0 || messageLength > MaxMessageSize)
                    {
                        // 断连而非按声称长度排空:坏连接一个垃圾头就能冻结读循环
                        //(期间 accept 停摆,后续客户端全部连不上)。帧失步即弃连接
                        Debug.LogError($"{LogPrefix} Invalid message length {messageLength} — disconnecting client");
                        HandleDisconnection();
                        return;
                    }

                    // 读取消息体
                    var messageBuffer = new byte[messageLength];
                    totalRead = 0;
                    while (totalRead < messageLength)
                    {
                        var bytesRead = await stream.ReadAsync(messageBuffer, totalRead, messageLength - totalRead);
                        if (bytesRead == 0) { HandleDisconnection(); return; }
                        totalRead += bytesRead;
                    }

                    var message = Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
                    if (_pairingHash != null && !HandleAuthGate(message))
                        continue; // 帧已被鉴权门消费（AUTH_REQUIRED 回执/auth 校验/三击断连）——
                                  // continue 而非 return：断连场景门内已释放流，下一轮判空自然退出；
                                  // return 会放弃读取本连接的后续帧（auth 帧将永远无人应答）
                    RuntimeThreadDispatcher.Dispatch(() => OnMessageReceived?.Invoke(message));
                }
                catch (OperationCanceledException) { break; }
                catch (IOException ex) when (ex.InnerException is SocketException se
                                             && se.SocketErrorCode == SocketError.OperationAborted)
                {
                    // Stop() 的 Dispose 与挂起的重叠读竞速时，Windows 以 ERROR_OPERATION_ABORTED
                    // 中止读（消息文本随系统 locale 变化——用 SocketErrorCode 结构化判定，勿改消息匹配）。
                    // 连接终结是正常生命周期事件：静默断连（与 bytesRead==0 同路径），不以 Error
                    // 级别占用用户 Console（NU-144 同族教训）。
                    HandleDisconnection();
                    break;
                }
                catch (ObjectDisposedException)
                {
                    // 同族：Stop() 已 Dispose 流而读调用仍发起/在飞——生命周期终结，静默断连
                    HandleDisconnection();
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix} Read error: {ex.Message}");
                    HandleDisconnection();
                    break;
                }
            }
        }

        /// <summary>
        /// 鉴权门（2026-10-27）：服务端配置了 pairingHash 时，未通过鉴权的连接只接受
        /// auth 命令；其余命令一律回 AUTH_REQUIRED（携带本连接的一次性 nonce），协议
        /// 对旧客户端保持可解释（明确的错误而非挂起）。proof 校验失败累计 3 次断连。
        /// 返回 true = 帧应继续进入正常命令分发；false = 已被门内消费或连接已断。
        /// </summary>
        private bool HandleAuthGate(string message)
        {
            if (_authenticated) return true; // 已鉴权：全部放行（含迟到的重复 auth，交命令层报未知命令）
            try
            {
                var frame = Newtonsoft.Json.Linq.JObject.Parse(message);
                var id = frame["id"]?.ToString() ?? "";
                var command = frame["command"]?.ToString() ?? "";

                if (command == "auth")
                {
                    var proof = "";
                    try
                    {
                        var pj = frame["parameters_json"]?.ToString();
                        if (!string.IsNullOrEmpty(pj))
                            proof = Newtonsoft.Json.Linq.JObject.Parse(pj!)["proof"]?.ToString() ?? "";
                    }
                    catch { /* 参数畸形按空 proof 处理 */ }

                    var expected = PairingAuth.ComputeProof(_pairingHash!, _authNonce);
                    if (proof.Length == expected.Length && PairingAuth.FixedTimeEquals(proof, expected))
                    {
                        _authenticated = true;
                        Debug.Log($"{LogPrefix} Client authenticated");
                        SendMessage("{\"id\":\"" + JsonEscape.Escape(id) + "\",\"success\":true,\"result\":{\"authenticated\":true}}");
                        return false; // auth 帧到此为止，不进命令分发
                    }

                    _authFailures++;
                    Debug.LogWarning($"{LogPrefix} Auth failed ({_authFailures}/{MaxAuthFailures})");
                    if (_authFailures >= MaxAuthFailures)
                    {
                        SendMessage("{\"id\":\"" + JsonEscape.Escape(id) +
                                    "\",\"success\":false,\"error\":{\"code\":\"AUTH_FAILED\"," +
                                    "\"message\":\"Too many failed auth attempts - disconnecting.\"}}");
                        HandleDisconnection();
                        return false;
                    }
                    SendMessage("{\"id\":\"" + JsonEscape.Escape(id) +
                                "\",\"success\":false,\"error\":{\"code\":\"AUTH_FAILED\"," +
                                "\"message\":\"Invalid pairing proof. Compute proof = sha256(pairingHashHex + nonce); " +
                                "pairingHashHex = sha256(token).\"}}");
                    return false;
                }

                // 未鉴权的普通命令：回 AUTH_REQUIRED + 本连接 nonce（客户端据此补 auth）
                SendMessage("{\"id\":\"" + JsonEscape.Escape(id) +
                            "\",\"success\":false,\"error\":{\"code\":\"AUTH_REQUIRED\"," +
                            "\"message\":\"This Player requires a pairing token. Send command 'auth' with " +
                            "parameters_json {\\\"proof\\\":\\\"<sha256(pairingHashHex+nonce)>\\\"} (pairingHashHex = sha256(token), hex lowercase).\"}," +
                            "\"nonce\":\"" + _authNonce + "\"}");
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} Auth gate parse error: {ex.Message}");
                return _authenticated; // 帧畸形且未鉴权：丢弃；已鉴权：放行（后续层报协议错）
            }
        }

        private async Task DrainAsync(NetworkStream stream, int remaining, CancellationToken ct)
        {
            if (remaining <= 0) return;
            var buf = new byte[Math.Min(remaining, 8192)];
            while (remaining > 0)
            {
                var n = await stream.ReadAsync(buf, 0, Math.Min(buf.Length, remaining), ct);
                if (n == 0) break;
                remaining -= n;
            }
        }

        /// <summary>
        /// 带身份校验的断连:写旧流失败/超时时只清理"仍是当前流"的连接,
        /// 避免迟到的写异常误杀刚接入的新客户端
        /// </summary>
        private void HandleDisconnection(NetworkStream sender)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(_stream, sender)) return;
            }
            HandleDisconnection();
        }

        private void HandleDisconnection()
        {
            lock (_lock)
            {
                try { _stream?.Dispose(); } catch { }
                try { _tcpClient?.Dispose(); } catch { }
                _stream = null;
                _tcpClient = null;
            }
            RuntimeThreadDispatcher.Dispatch(() => OnDisconnected?.Invoke());
        }
    }
}
