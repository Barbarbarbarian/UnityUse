using System.IO.Pipes;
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

    IEnumerable<PipeInfo> ScanPipes(string? query = null);
    Task<ConnectResult> ConnectAsync(string pipeName);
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
    public bool IsConnected => State == ConnectionState.Connected && (_pipe?.IsConnected ?? false);

    private NamedPipeClientStream? _pipe;
    private readonly object _lock = new();

    /// <summary>
    /// 扫描可用的命名管道
    /// </summary>
    public IEnumerable<PipeInfo> ScanPipes(string? query = null)
    {
        return NamedPipeEnumerator.ListPipes(query);
    }

    /// <summary>
    /// 连接到 Unity 编辑器
    /// </summary>
    public async Task<ConnectResult> ConnectAsync(string pipeName)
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
            if (pipeName.StartsWith(@"\\.\pipe\"))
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
            var pingResult = await SendPingAsync();
            Logger.Debug($"[ConnectionManager] Ping result: {pingResult}");
            if (pingResult == null || !pingResult.Success)
            {
                _pipe.Dispose();
                _pipe = null;
                State = ConnectionState.Disconnected;

                return new ConnectResult
                {
                    Success = false,
                    Error = "Failed to communicate with Unity"
                };
            }

            CurrentProject = ExtractProjectName(pipeName);
            State = ConnectionState.Connected;

            return new ConnectResult
            {
                Success = true,
                ProjectName = CurrentProject,
                UnityVersion = pingResult.UnityVersion,
                RenderPipeline = pingResult.RenderPipeline,
                CurrentScene = pingResult.CurrentScene,
                IsPlaying = pingResult.IsPlaying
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
                Error = ex.Message
            };
        }
    }

    /// <summary>
    /// 断开连接
    /// </summary>
    public Task DisconnectAsync()
    {
        lock (_lock)
        {
            if (_pipe != null)
            {
                try
                {
                    _pipe.Dispose();
                }
                catch { }
                _pipe = null;
            }

            CurrentProject = null;
            State = ConnectionState.Disconnected;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 发送命令到 Unity 并等待响应
    /// </summary>
    public async Task<string?> SendCommandAsync(string command, object? parameters = null, int timeoutMs = DefaultTimeoutMs)
    {
        if (_pipe == null || !_pipe.IsConnected)
        {
            throw new InvalidOperationException("Connection to Unity was lost. If using multiple clients (MCP + CLI), please avoid concurrent access.");
        }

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
        var response = await PipeProtocol.SendAndWaitAsync(_pipe, json, cts.Token);
        Logger.Debug($"[ConnectionManager] Command response: {response}");

        return response;
    }

    private async Task<PingResponse?> SendPingAsync()
    {
        if (_pipe == null || !_pipe.IsConnected) return null;

        try
        {
            var request = new CommandRequest
            {
                Id = Guid.NewGuid().ToString(),
                Command = "ping"
            };

            var json = JsonSerializer.Serialize(request, JsonOptions);
            Logger.Debug($"[ConnectionManager] Sending ping: {json}");
            var response = await PipeProtocol.SendAndWaitAsync(_pipe, json, new CancellationTokenSource(3000).Token);
            Logger.Debug($"[ConnectionManager] Ping response: {response}");

            if (response == null) return null;

            // 解析包装响应格式: {"id":"...", "success":true, "result":{...}}
            var wrapper = JsonSerializer.Deserialize<UnityCommandResponse<PingResult>>(response, JsonOptions);
            if (wrapper == null || !wrapper.Success || wrapper.Result == null)
            {
                return null;
            }

            return new PingResponse
            {
                Success = true,
                Status = wrapper.Result.Status,
                Timestamp = wrapper.Result.Timestamp,
                UnityVersion = wrapper.Result.UnityVersion,
                RenderPipeline = wrapper.Result.RenderPipeline,
                CurrentScene = wrapper.Result.CurrentScene,
                IsPlaying = wrapper.Result.IsPlaying
            };
        }
        catch(Exception e)
        {
            Logger.Error(e.ToString());
            return null;
        }
    }

    private static string ExtractProjectName(string pipeName)
    {
        const string Prefix = "unity_use_";
        var name = pipeName;

        if (pipeName.StartsWith(@"\\.\pipe\"))
        {
            name = pipeName.Substring(@"\\.\pipe\".Length);
        }
        else if (pipeName.StartsWith("/tmp/"))
        {
            name = pipeName.Substring("/tmp/".Length);
        }

        if (name.StartsWith(Prefix))
        {
            return name.Substring(Prefix.Length);
        }

        return name;
    }

    public void Dispose()
    {
        DisconnectAsync().Wait();
    }
}
