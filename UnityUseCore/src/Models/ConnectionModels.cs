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
