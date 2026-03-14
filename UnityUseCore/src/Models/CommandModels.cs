namespace UnityUse.Core.Models;

/// <summary>
/// 命令请求
/// </summary>
public class CommandRequest
{
    public string Id { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string? ParametersJson { get; set; }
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
