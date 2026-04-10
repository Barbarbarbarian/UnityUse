using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Editor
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

        /// <summary>
        /// 是否启用详细日志（短连接模式下建议关闭）
        /// </summary>
        public bool VerboseLogging { get; set; } = false;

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

        /// <summary>
        /// 线程安全的日志方法（从后台线程调用时调度到主线程）
        /// </summary>
        private static void LogDebug(string message)
        {
            MainThreadDispatcher.Dispatch(() => Debug.Log(message));
        }

        /// <summary>
        /// 线程安全的错误日志方法
        /// </summary>
        private static void LogError(string message)
        {
            MainThreadDispatcher.Dispatch(() => Debug.LogError(message));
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

            // 等待后台任务结束，防止域重载时异步管道回调访问已卸载的托管对象
            try
            {
                _connectionTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch { }

            _connectionTask = null;

            Debug.Log($"{LogPrefix} NamedPipeServer stopped");
        }

        public void SendMessage(string message)
        {
            // 捕获到局部变量，避免后台线程 Dispose/置 null 时的竞态 NRE
            var pipe = _pipeStream;
            if (pipe == null || !pipe.IsConnected)
            {
                Debug.LogWarning($"{LogPrefix} Cannot send message: not connected");
                return;
            }

            try
            {
                var buffer = Encoding.UTF8.GetBytes(message);
                var lengthBytes = BitConverter.GetBytes(buffer.Length);

                pipe.Write(lengthBytes, 0, 4);
                pipe.Write(buffer, 0, buffer.Length);
                pipe.Flush();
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
                    // 确保旧的管道实例被释放
                    if (_pipeStream != null)
                    {
                        try
                        {
                            _pipeStream.Dispose();
                        }
                        catch { }
                        _pipeStream = null;
                    }

                    // 创建新的管道实例
                    _pipeStream = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous
                    );
                    // 禁止子进程继承管道句柄，防止 Unity 子进程（shader 编译等）持有句柄
                    // 导致父进程 Dispose 后 OS 层面的管道仍无法释放
                    SetHandleNonInheritable(_pipeStream);
					if (VerboseLogging)
					{
						LogDebug($"{LogPrefix} Waiting for connection on {PipeName}");
					}

                    // 等待客户端连接
                    await _pipeStream.WaitForConnectionAsync(cancellationToken);

                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Client connected");
                    }
                    MainThreadDispatcher.Dispatch(() => OnConnected?.Invoke());

                    // 开始读取消息
                    await ReadMessagesAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException ioEx)
                {
                    LogError($"{LogPrefix} Pipe I/O error: {ioEx.Message}");

                    try { _pipeStream?.Dispose(); } catch { }
                    _pipeStream = null;

                    // 管道创建失败时等待更久，避免日志刷屏
                    await Task.Delay(3000, cancellationToken);
                }
                catch (Exception ex)
                {
                    LogError($"{LogPrefix} Connection error: {ex.Message}");

                    try { _pipeStream?.Dispose(); } catch { }
                    _pipeStream = null;

                    await Task.Delay(1000, cancellationToken);
                }
            }
        }

        private async Task ReadMessagesAsync(CancellationToken cancellationToken)
        {
            var lengthBuffer = new byte[4];
            var messageBuffer = new byte[BufferSize];

            if (VerboseLogging)
            {
                LogDebug($"{LogPrefix} Starting to read messages...");
            }

            while (!cancellationToken.IsCancellationRequested && _pipeStream?.IsConnected == true)
            {
                try
                {
                    // 读取消息长度
                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Waiting for message length (4 bytes)...");
                    }
                    var bytesRead = await _pipeStream.ReadAsync(lengthBuffer, 0, 4, cancellationToken);
                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Read {bytesRead} bytes for length");
                    }

                    if (bytesRead == 0)
                    {
                        if (VerboseLogging)
                        {
                            LogDebug($"{LogPrefix} Read returned 0, client disconnected");
                        }
                        HandleDisconnection();
                        break;
                    }

                    if (bytesRead < 4)
                    {
                        LogError($"{LogPrefix} Incomplete length read: {bytesRead} bytes");
                        HandleDisconnection();
                        break;
                    }

                    var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Message length: {messageLength}");
                    }

                    if (messageLength > BufferSize)
                    {
                        LogError($"{LogPrefix} Message too large: {messageLength}");
                        continue;
                    }

                    // 读取消息内容
                    bytesRead = await _pipeStream.ReadAsync(messageBuffer, 0, messageLength, cancellationToken);
                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Read {bytesRead} bytes for content");
                    }

                    if (bytesRead < messageLength)
                    {
                        HandleDisconnection();
                        break;
                    }

                    var message = Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
                    if (VerboseLogging)
                    {
                        LogDebug($"{LogPrefix} Received message: {message}");
                    }
                    var capturedMessage = message;
                    MainThreadDispatcher.Dispatch(() => OnMessageReceived?.Invoke(capturedMessage));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogError($"{LogPrefix} Read error: {ex.Message}");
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
            MainThreadDispatcher.Dispatch(() => OnDisconnected?.Invoke());
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || WINDOWS
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        private const uint HANDLE_FLAG_INHERIT = 0x00000001;

        /// <summary>
        /// 将管道句柄设为不可继承，防止 Unity 子进程持有句柄导致管道无法释放
        /// </summary>
        private static void SetHandleNonInheritable(NamedPipeServerStream pipe)
        {
            try
            {
                var handle = pipe.SafePipeHandle.DangerousGetHandle();
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                {
                    Debug.LogWarning($"{LogPrefix} SetHandleNonInheritable: invalid handle {handle}");
                    return;
                }

                if (!SetHandleInformation(handle, HANDLE_FLAG_INHERIT, 0))
                {
                    var err = Marshal.GetLastWin32Error();
                    Debug.LogWarning($"{LogPrefix} SetHandleNonInheritable failed, handle={handle}, win32 error={err}");
                }
                else
                {
                    Debug.Log($"{LogPrefix} SetHandleNonInheritable succeeded, handle={handle}");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} SetHandleNonInheritable exception: {ex.Message}");
            }
        }
#else
        private static void SetHandleNonInheritable(NamedPipeServerStream pipe) { }
#endif

    }
}