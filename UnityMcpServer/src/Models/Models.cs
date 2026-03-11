namespace UnityMcp.Server.Models;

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
/// 连接响应（用于工具返回）
/// </summary>
public class ConnectResponse
{
    public bool Success { get; set; }
    public string? ProjectName { get; set; }
    public string? UnityVersion { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 连接结果（内部使用）
/// </summary>
public class ConnectResult
{
    public bool Success { get; set; }
    public string? ProjectName { get; set; }
    public string? UnityVersion { get; set; }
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
/// 命令请求
/// </summary>
public class CommandRequest
{
    public string Id { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public object? Parameters { get; set; }
}

/// <summary>
/// 命令响应
/// </summary>
public class CommandResponse
{
    public string Id { get; set; } = string.Empty;
    public bool Success { get; set; }
    public object? Result { get; set; }
    public ErrorInfo? Error { get; set; }
}

/// <summary>
/// 错误信息
/// </summary>
public class ErrorInfo
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
