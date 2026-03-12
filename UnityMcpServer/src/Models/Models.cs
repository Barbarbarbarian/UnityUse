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

/// <summary>
/// ls 命令参数
/// </summary>
public class LsParameters
{
    public string? Path { get; set; }
    public int Depth { get; set; } = 1;
    public bool IncludeInactive { get; set; } = true;
}

/// <summary>
/// cat 命令参数
/// </summary>
public class CatParameters
{
    public required string Path { get; set; }
}

/// <summary>
/// find 命令参数
/// </summary>
public class FindParameters
{
    public required string Query { get; set; }
    public bool IncludeInactive { get; set; } = true;
    public int MaxResults { get; set; } = 100;
}

/// <summary>
/// GameObject 信息
/// </summary>
public class GameObjectInfo
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool Active { get; set; }
    public int ChildCount { get; set; }
    public string Tag { get; set; } = "Untagged";
    public int Layer { get; set; }
    public List<string> Components { get; set; } = new();
    public List<ComponentDetail>? ComponentDetails { get; set; }
}

/// <summary>
/// 组件详细信息
/// </summary>
public class ComponentDetail
{
    public string Type { get; set; } = string.Empty;
    public string Properties { get; set; } = string.Empty;
}

/// <summary>
/// ls 命令响应
/// </summary>
public class LsResponse
{
    public string Path { get; set; } = string.Empty;
    public List<GameObjectInfo> Children { get; set; } = new();
}

/// <summary>
/// cat 命令响应（单个 GameObject 信息）
/// </summary>
public class CatResponse
{
    public GameObjectInfo? Object { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// find 命令响应
/// </summary>
public class FindResponse
{
    public string Query { get; set; } = string.Empty;
    public List<GameObjectInfo> Results { get; set; } = new();
    public int Count { get; set; }
}

/// <summary>
/// 获取日志参数
/// </summary>
public class GetLogsParameters
{
    public int? Count { get; set; }
    public string? Level { get; set; }
    public string? Since { get; set; }
}

/// <summary>
/// 获取日志响应
/// </summary>
public class GetLogsResponse
{
    public bool Success { get; set; }
    public List<LogEntry>? Logs { get; set; }
    public int Count { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 日志条目
/// </summary>
public class LogEntry
{
    public string? Timestamp { get; set; }
    public string? Level { get; set; }
    public string? Message { get; set; }
    public string? StackTrace { get; set; }
}

/// <summary>
/// 执行脚本参数
/// </summary>
public class ExecuteScriptParameters
{
    public string? Script { get; set; }
    public string? ScriptPath { get; set; }
    public string? ContextObjectPath { get; set; }
}

/// <summary>
/// 执行脚本响应
/// </summary>
public class ExecuteScriptResponse
{
    public bool Success { get; set; }
    public ExecuteScriptResultData? Result { get; set; }
    public List<ScriptObjectInfo>? Objects { get; set; }
    public List<string>? Output { get; set; }
    public List<ScriptError>? Errors { get; set; }  // 所有错误（统一使用 Errors）
    public string? ScriptPath { get; set; }
}

/// <summary>
/// 脚本错误信息
/// </summary>
public class ScriptError
{
    public int Line { get; set; }
    public int Column { get; set; }
    public string? Message { get; set; }
    public string? StackTrace { get; set; }
}

/// <summary>
/// 执行脚本结果数据
/// </summary>
public class ExecuteScriptResultData
{
    public string? Message { get; set; }
    public List<ScriptObjectInfo>? Objects { get; set; }
    public List<string>? Output { get; set; }
    public object? ReturnValue { get; set; }
}

/// <summary>
/// 脚本对象信息
/// </summary>
public class ScriptObjectInfo
{
    public string? Name { get; set; }
    public string? Path { get; set; }
    public int InstanceId { get; set; }
}

/// <summary>
/// 设置 Asset 引用参数
/// </summary>
public class SetAssetReferenceParameters
{
    public string? Path { get; set; }
    public string? ComponentType { get; set; }
    public string? PropertyName { get; set; }
    public string? AssetPath { get; set; }
    public string? AssetType { get; set; }
}

/// <summary>
/// 设置 Asset 引用响应
/// </summary>
public class SetAssetReferenceResponse
{
    public bool Success { get; set; }
    public string? Path { get; set; }
    public string? ComponentType { get; set; }
    public string? PropertyName { get; set; }
    public string? AssetPath { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 插件参数定义
/// </summary>
public class AddonParameter
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public string? DefaultValue { get; set; }
    public string? Description { get; set; }
}

/// <summary>
/// 插件列表项（轻量级，不包含脚本代码）
/// </summary>
public class AddonListItem
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public List<AddonParameter>? Parameters { get; set; }
}

/// <summary>
/// 插件列表响应
/// </summary>
public class AddonListResponse
{
    public List<AddonListItem>? Addons { get; set; }
    public int Count { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 调用插件参数
/// </summary>
public class CallAddonParameters
{
    public string? AddonId { get; set; }
    public string? ArgsJson { get; set; }
}

/// <summary>
/// 调用插件响应
/// </summary>
public class CallAddonResponse
{
    public bool Success { get; set; }
    public string? AddonId { get; set; }
    public string? AddonName { get; set; }
    public object? Result { get; set; }
    public List<string>? Output { get; set; }
    public string? Error { get; set; }
}
