using System;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityMcp.Editor
{
    /// <summary>
    /// 命名管道服务端实现
    /// </summary>
    public class NamedPipeServer : INamedPipeServer
    {
        private const string LogPrefix = "[UnityMCP]";
        private const int BufferSize = 4096;

        public string PipeName { get; }
        public bool IsRunning => _isRunning;
        public bool IsConnected => _pipeStream?.IsConnected ?? false;

        public event Action? OnConnected;
        public event Action? OnDisconnected;
        public event Action<string>? OnMessageReceived;

        private NamedPipeServerStream? _pipeStream;
        private bool _isRunning;
        private CancellationTokenSource? _cancellationToken;
        private Task? _connectionTask;

        public NamedPipeServer(string pipeName)
        {
            PipeName = pipeName;
        }

        public void Start()
        {
            if (_isRunning)
            {
                Debug.LogWarning($"{LogPrefix} NamedPipeServer is already running");
                return;
            }

            _isRunning = true;
            _cancellationToken = new CancellationTokenSource();

            // 在后台线程启动监听
            _connectionTask = Task.Run(() => ListenForConnectionsAsync(_cancellationToken.Token));

            Debug.Log($"{LogPrefix} NamedPipeServer started on {PipeName}");
        }

        public void Stop()
        {
            if (!_isRunning) return;

            _isRunning = false;
            _cancellationToken?.Cancel();

            try
            {
                _pipeStream?.Dispose();
            }
            catch { }

            _pipeStream = null;

            Debug.Log($"{LogPrefix} NamedPipeServer stopped");
        }

        public void SendMessage(string message)
        {
            if (_pipeStream == null || !_pipeStream.IsConnected)
            {
                Debug.LogWarning($"{LogPrefix} Cannot send message: not connected");
                return;
            }

            try
            {
                var buffer = Encoding.UTF8.GetBytes(message);
                var lengthBytes = BitConverter.GetBytes(buffer.Length);

                // 先发送长度，再发送内容
                _pipeStream.Write(lengthBytes, 0, 4);
                _pipeStream.Write(buffer, 0, buffer.Length);
                _pipeStream.Flush();
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix} Failed to send message: {ex.Message}");
                HandleDisconnection();
            }
        }

        private async Task ListenForConnectionsAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested && _isRunning)
            {
                try
                {
                    // 创建新的管道实例
                    _pipeStream = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Message,
                        PipeOptions.Asynchronous
                    );

                    Debug.Log($"{LogPrefix} Waiting for connection on {PipeName}");

                    // 等待客户端连接
                    await _pipeStream.WaitForConnectionAsync(cancellationToken);

                    Debug.Log($"{LogPrefix} Client connected");
                    OnConnected?.Invoke();

                    // 开始读取消息
                    await ReadMessagesAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix} Connection error: {ex.Message}");

                    // 短暂等待后重试
                    await Task.Delay(1000, cancellationToken);
                }
            }
        }

        private async Task ReadMessagesAsync(CancellationToken cancellationToken)
        {
            var lengthBuffer = new byte[4];
            var messageBuffer = new byte[BufferSize];

            while (!cancellationToken.IsCancellationRequested && _pipeStream?.IsConnected == true)
            {
                try
                {
                    // 读取消息长度
                    var bytesRead = await _pipeStream.ReadAsync(lengthBuffer, 0, 4, cancellationToken);
                    if (bytesRead < 4)
                    {
                        HandleDisconnection();
                        break;
                    }

                    var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
                    if (messageLength > BufferSize)
                    {
                        Debug.LogError($"{LogPrefix} Message too large: {messageLength}");
                        continue;
                    }

                    // 读取消息内容
                    bytesRead = await _pipeStream.ReadAsync(messageBuffer, 0, messageLength, cancellationToken);
                    if (bytesRead < messageLength)
                    {
                        HandleDisconnection();
                        break;
                    }

                    var message = Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
                    OnMessageReceived?.Invoke(message);
                }
                catch (OperationCanceledException)
                {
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

        private void HandleDisconnection()
        {
            try
            {
                _pipeStream?.Dispose();
            }
            catch { }

            _pipeStream = null;
            OnDisconnected?.Invoke();
        }
    }
}