namespace UnityUse.Core.Models;

/// <summary>
/// 执行脚本参数
/// </summary>
public class ExecuteScriptParameters
{
    public string? ScriptPath { get; set; }
    public string? ContextObjectPath { get; set; }
    public Dictionary<string, object>? Args { get; set; }
    public bool DeleteOnSuccess { get; set; }
}

/// <summary>
/// 执行内联代码参数（execute_code，2026-10）：code 直接送 UCMD 源码字符串，
/// 不经文件系统——无路径沙箱（CLI 的 --code-b64 在 CLI 侧解码后同样走本字段）。
/// </summary>
public class ExecuteCodeParameters
{
    public string? Code { get; set; }
    public string? ContextObjectPath { get; set; }
    public Dictionary<string, object>? Args { get; set; }
}

/// <summary>
/// 执行脚本响应
/// </summary>
public class ExecuteScriptResponse
{
    public bool Success { get; set; }
    public ExecuteScriptResultData? Result { get; set; }
    public List<ScriptError>? Errors { get; set; }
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
    public string? VariableDump { get; set; }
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
