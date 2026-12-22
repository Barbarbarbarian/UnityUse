#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// 命名管道服务端实现。Editor/Runtime 共用——通过 RuntimeThreadDispatcher 调度回调到主线程。
    /// </summary>
    internal class NamedPipeServer : INamedPipeServer
    {
        private const string LogPrefix = "[UnityUse]";
        private const int MaxMessageSize = 256 * 1024; // 256KB，与 PipeProtocol 保持一致

        public string PipeName { get; }
        public bool IsRunning => _isRunning;
        public bool IsConnected => _pipeStream?.IsConnected ?? false;

        /// <summary>
        /// 是否启用详细日志
        /// </summary>
        public bool VerboseLogging { get; set; } = false;

        public event Action? OnConnected;
        public event Action? OnDisconnected;
        public event Action<string>? OnMessageReceived;

        /// <summary>
        /// NamedPipe 专用分发事件：generation 标识产生该请求的连接。响应必须携带同值回传，
        /// 防止主线程队列中的旧请求在新客户端接入后把响应写进新连接。
        /// 保留旧事件给共享接口/外部兼容；Editor 与 Runtime 的命令适配只订阅本事件。
        /// </summary>
        public event Action<string, long>? OnMessageReceivedWithGeneration;

        private NamedPipeServerStream? _pipeStream;
        private long _generation;
        private readonly object _pipeLock = new();
        private bool _isRunning;
        private CancellationTokenSource? _cancellationToken;
        private Task? _connectionTask;

        public NamedPipeServer(string pipeName)
        {
            PipeName = pipeName;
        }

        private static void LogDebug(string message)
        {
            RuntimeThreadDispatcher.Dispatch(() => Debug.Log(message));
        }

        private static void LogError(string message)
        {
            RuntimeThreadDispatcher.Dispatch(() => Debug.LogError(message));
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

            _connectionTask = Task.Run(() => ListenForConnectionsAsync(_cancellationToken.Token));

            Debug.Log($"{LogPrefix} NamedPipeServer started on {PipeName}");
        }

        public void Stop()
        {
            if (!_isRunning) return;

            _isRunning = false;
            _cancellationToken?.Cancel();

            lock (_pipeLock)
            {
                try { _pipeStream?.Dispose(); } catch { }
                _pipeStream = null;
            }

            try { _connectionTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _connectionTask = null;

            Debug.Log($"{LogPrefix} NamedPipeServer stopped");
        }

        public void SendMessage(string message, string? commandLabel = null)
        {
            long generation;
            lock (_pipeLock) { generation = _generation; }
            SendMessage(message, generation, commandLabel);
        }

        /// <summary>
        /// 把响应写回产生请求的那一代连接。旧连接的迟到响应直接丢弃，绝不写当前连接。
        /// 返回值表示响应是否已写给来源客户端； false 时调用方不应谎报 OnMessageSent。
        /// </summary>
        public bool SendMessage(string message, long generation, string? commandLabel = null)
        {
            NamedPipeServerStream? pipe;
            lock (_pipeLock)
            {
                pipe = _pipeStream;
                if (generation != _generation)
                {
                    // NU-144：迟到响应按命令性质分级——只读命令的丢弃是重连/域重载窗口里
                    // 正常且必然的内部簿记（Log 级，不占用户警告通道）；副作用命令的丢弃
                    // 是可操作信息（Warning 级）：命令已在 Unity 侧执行完、响应送不回去，
                    // 客户端只见超时/断连，盲目重试会把非幂等脚本再跑一遍
                    var (warn, text) = UnityUse.Runtime.Communication.StaleResponseDrop.Compose(
                        commandLabel, generation, _generation, message);
                    if (warn) Debug.LogWarning($"{LogPrefix} {text}");
                    else Debug.Log($"{LogPrefix} {text}");
                    return false;
                }
                if (pipe == null || !pipe.IsConnected)
                {
                    Debug.LogWarning($"{LogPrefix} Cannot send message: not connected");
                    return false;
                }
            }

            try
            {
                var buffer = Encoding.UTF8.GetBytes(message);
                var lengthBytes = BitConverter.GetBytes(buffer.Length);

                // 有界写:此前是无超时同步 Write,客户端挂起不读、发送缓冲填满时会
                // 永久阻塞调用线程(主线程 = 整个编辑器/Player 冻结)。写不进按对端死锁处置
                var writeTask = Task.Run(() =>
                {
                    pipe.Write(lengthBytes, 0, 4);
                    pipe.Write(buffer, 0, buffer.Length);
                    pipe.Flush();
                });
                if (!writeTask.Wait(WriteTimeoutMs))
                {
                    Debug.LogWarning($"{LogPrefix} Write timed out after {WriteTimeoutMs}ms (client not reading) — dropping connection" +
                                     $" [command: {commandLabel ?? "unknown"}, response {message.Length} chars]{UnityUse.Runtime.Communication.ResponseTrace.Tag(message)}");
                    HandleDisconnection(pipe);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"{LogPrefix} Failed to send message (client may have disconnected): {ex.Message}" +
                                 $" [command: {commandLabel ?? "unknown"}, response {message.Length} chars]{UnityUse.Runtime.Communication.ResponseTrace.Tag(message)}");
                HandleDisconnection(pipe);
                return false;
            }
        }

        /// <summary>出站写超时(毫秒):对端不读时放弃连接而不是冻结调用线程。</summary>
        private const int WriteTimeoutMs = 2000;

        private async Task ListenForConnectionsAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested && _isRunning)
                {
                    try
                    {
                        NamedPipeServerStream pipe;
                        long generation;
                        lock (_pipeLock)
                        {
                            // Stop() 可能在本循环等待锁的间隙完成——此时绝不能再绑定新的
                            // 管道实例（maxNumberOfServerInstances=1，泄漏的实例会让新域的
                            // 服务器持续报 "All pipe instances are busy" 直到 GC 兜底）
                            if (!_isRunning) return;

                            try { _pipeStream?.Dispose(); } catch { }
                            pipe = new NamedPipeServerStream(
                                PipeName, PipeDirection.InOut, 1,
                                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                            _pipeStream = pipe;
                            generation = ++_generation;
                            SetHandleNonInheritable(pipe);
                        }

                        if (VerboseLogging)
                            LogDebug($"{LogPrefix} Waiting for connection on {PipeName}");

                        await pipe.WaitForConnectionAsync(cancellationToken);

                        if (VerboseLogging)
                            LogDebug($"{LogPrefix} Client connected");
                        RuntimeThreadDispatcher.Dispatch(() => OnConnected?.Invoke());

                        await ReadMessagesAsync(pipe, generation, cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        // 刚创建、还没等到连接的实例必须在这里释放，否则管道名被占住
                        lock (_pipeLock) { try { _pipeStream?.Dispose(); } catch { } _pipeStream = null; }
                        return;
                    }
                    catch (IOException)
                    {
                        lock (_pipeLock) { try { _pipeStream?.Dispose(); } catch { } _pipeStream = null; }
                        await Task.Delay(3000, cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        LogError($"{LogPrefix} Connection error: {ex.Message}");
                        lock (_pipeLock) { try { _pipeStream?.Dispose(); } catch { } _pipeStream = null; }
                        await Task.Delay(1000, cancellationToken);
                    }
                }
            }
            finally
            {
                // 监听任务退出而 Stop() 未被调用（意外死亡）时纠正状态位，
                // 让 IsRunning 如实反映——否则 Start() 的运行守卫会永远拒绝重启
                if (_isRunning)
                {
                    _isRunning = false;
                    LogError($"{LogPrefix} Listen task exited unexpectedly; server marked stopped (watchdog will restart)");
                }
            }
        }

        private async Task ReadMessagesAsync(
            NamedPipeServerStream pipe, long generation, CancellationToken cancellationToken)
        {
            var lengthBuffer = new byte[4];

            if (VerboseLogging) LogDebug($"{LogPrefix} Starting to read messages...");

            while (!cancellationToken.IsCancellationRequested)
            {
                if (!pipe.IsConnected) break;

                try
                {
                    var totalRead = 0;
                    while (totalRead < 4)
                    {
                        var bytesRead = await pipe.ReadAsync(lengthBuffer, totalRead, 4 - totalRead, cancellationToken);
                        if (bytesRead == 0) { HandleDisconnection(pipe); return; }
                        totalRead += bytesRead;
                    }
                    if (totalRead < 4) break;

                    var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
                    if (VerboseLogging) LogDebug($"{LogPrefix} Message length: {messageLength}");

                    if (messageLength < 0 || messageLength > MaxMessageSize)
                    {
                        // 断连而非按声称长度排空:坏连接一个 4 字节垃圾头就能以 2GB 的
                        // "drain"冻结整个读循环(期间 accept 也停,后续客户端全部连不上)。
                        // 协议是无状态一命令一连接,帧失步即弃连接
                        LogError($"{LogPrefix} Invalid message length {messageLength} — disconnecting client");
                        HandleDisconnection(pipe);
                        return;
                    }

                    var messageBuffer = new byte[messageLength];
                    totalRead = 0;
                    while (totalRead < messageLength)
                    {
                        var bytesRead = await pipe.ReadAsync(messageBuffer, totalRead, messageLength - totalRead, cancellationToken);
                        if (bytesRead == 0) { HandleDisconnection(pipe); return; }
                        totalRead += bytesRead;
                    }

                    var message = Encoding.UTF8.GetString(messageBuffer, 0, messageLength);
                    if (VerboseLogging) LogDebug($"{LogPrefix} Received message: {message}");
                    var capturedMessage = message;
                    RuntimeThreadDispatcher.Dispatch(() =>
                    {
                        OnMessageReceived?.Invoke(capturedMessage);
                        OnMessageReceivedWithGeneration?.Invoke(capturedMessage, generation);
                    });
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    LogError($"{LogPrefix} Read error: {ex.Message}");
                    HandleDisconnection(pipe);
                    break;
                }
            }
        }

        /// <summary>
        /// 带身份校验的断连:写旧流失败/超时时,只清理"仍是当前流"的连接——
        /// 否则旧客户端断开与新客户端接入的竞态会让迟到的写异常误杀新连接
        /// </summary>
        private void HandleDisconnection(NamedPipeServerStream sender)
        {
            lock (_pipeLock)
            {
                if (!ReferenceEquals(_pipeStream, sender)) return;
                try { sender.Dispose(); } catch { }
                _pipeStream = null;
            }
            RuntimeThreadDispatcher.Dispatch(() => OnDisconnected?.Invoke());
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || WINDOWS
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        private const uint HANDLE_FLAG_INHERIT = 0x00000001;

        private static void SetHandleNonInheritable(NamedPipeServerStream pipe)
        {
            try
            {
                var handle = pipe.SafePipeHandle.DangerousGetHandle();
                if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return;
                SetHandleInformation(handle, HANDLE_FLAG_INHERIT, 0);
            }
            catch { }
        }
#else
        private static void SetHandleNonInheritable(NamedPipeServerStream pipe) { }
#endif
    }
}
