namespace UnityUse.Core.Models;

/// <summary>
/// 连接状态
/// </summary>
public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected
}

/// <summary>
/// 管道信息
/// </summary>
public class PipeInfo
{
    public required string Name { get; init; }
    public required string ProjectName { get; init; }
}

/// <summary>
/// 扫描响应
/// </summary>
public class ScanResponse
{
    public List<PipeInfo> Pipes { get; set; } = new();
}

/// <summary>
/// 连接结果
/// </summary>
public class ConnectResult
{
    public bool Success { get; set; }
    public string? ProjectName { get; set; }
    public string? UnityVersion { get; set; }
    public string? RenderPipeline { get; set; }
    public string? CurrentScene { get; set; }
    public bool IsPlaying { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 断开响应
/// </summary>
public class DisconnectResponse
{
    public bool Success { get; set; } = true;
}

/// <summary>
/// 错误响应
/// </summary>
public class ErrorResponse
{
    public string Error { get; set; } = string.Empty;
}

/// <summary>
/// Ping 响应
/// </summary>
public class PingResponse
{
    public bool Success { get; set; } = true;
    public string? Status { get; set; }
    public string? Timestamp { get; set; }
    public string? UnityVersion { get; set; }
    public string? RenderPipeline { get; set; }
    public string? CurrentScene { get; set; }
    public bool IsPlaying { get; set; }
}

/// <summary>
/// Unity 命令响应包装类（用于解析包装格式）
/// </summary>
public class UnityCommandResponse<T>
{
    public string? Id { get; set; }
    public bool Success { get; set; }
    public T? Result { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Ping 结果（与 Unity 端 PingResult 字段对应）
/// </summary>
public class PingResult
{
    public string? Status { get; set; }
    public string? Timestamp { get; set; }
    public string? UnityVersion { get; set; }
    public string? RenderPipeline { get; set; }
    public string? CurrentScene { get; set; }
    public bool IsPlaying { get; set; }
}
