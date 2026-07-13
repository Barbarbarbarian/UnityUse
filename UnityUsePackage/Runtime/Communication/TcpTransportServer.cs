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
    public class TcpTransportServer : INamedPipeServer
    {
        private const string LogPrefix = "[UnityMCP-TCP]";
        private const int MaxMessageSize = 256 * 1024;

        public string PipeName => $"tcp://0.0.0.0:{_port}";
        public bool IsRunning => _isRunning;
        public bool IsConnected => _tcpClient?.Connected ?? false;

        public event Action? OnConnected;
        public event Action? OnDisconnected;
        public event Action<string>? OnMessageReceived;

        private readonly int _port;
        private TcpListener? _listener;
        private TcpClient? _tcpClient;
        private NetworkStream? _stream;
        private readonly object _lock = new();
        private bool _isRunning;
        private CancellationTokenSource? _cts;
        private Task? _listenTask;

        public TcpTransportServer(int port)
        {
            _port = port;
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

        public void SendMessage(string message)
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
                stream.Write(lengthBytes, 0, 4);
                stream.Write(buffer, 0, buffer.Length);
                stream.Flush();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} Send failed: {ex.Message}");
                HandleDisconnection();
            }
        }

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

                    Debug.Log($"{LogPrefix} Client connected: {client.Client.RemoteEndPoint}");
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
                        var bytesRead = await stream.ReadAsync(lengthBuffer, totalRead, 4 - totalRead, ct);
                        if (bytesRead == 0) { HandleDisconnection(); return; }
                        totalRead += bytesRead;
                    }

                    var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
                    if (messageLength < 0 || messageLength > MaxMessageSize)
                    {
                        Debug.LogError($"{LogPrefix} Invalid message length: {messageLength}");
                        await DrainAsync(stream, messageLength > 0 ? messageLength : 0, ct);
                        continue;
                    }

                    // 读取消息体
                    var messageBuffer = new byte[messageLength];
                    totalRead = 0;
                    while (totalRead < messageLength)
                    {
                        var bytesRead = await stream.ReadAsync(messageBuffer, totalRead, messageLength - totalRead, ct);
                        if (bytesRead == 0) { HandleDisconnection(); return; }
                        totalRead += bytesRead;
                    }

                    var message = Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
                    RuntimeThreadDispatcher.Dispatch(() => OnMessageReceived?.Invoke(message));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix} Read error: {ex.Message}");
                    HandleDisconnection();
                    break;
                }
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
