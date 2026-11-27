namespace UnityUse.Core.Models;

/// <summary>
/// 命令请求
/// </summary>
public class CommandRequest
{
    /// <summary>本端说的是哪一版线协议——请求与响应的默认值同出此处；CLI 的 version 命令也报它（NU-129）。</summary>
    public const int CurrentProtocolVersion = 1;

    public string Id { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string? ParametersJson { get; set; }

    /// <summary>
    /// 线协议版本槽位（NU-69，1.0 冻结闸门）。发送侧默认盖 1；反序列化缺席字段时
    /// 同样得 1——缺席方是槽位引入前的旧客户端，而它说的本来就是 v1 语义，读作 1
    /// 是正确而非妥协。将来 v2 出现时用 &gt;= 2 判定能力，legacy 与 v1 自然同侧。
    /// 对端忽略未知字段（STJ 默认 Skip / Newtonsoft 默认 Ignore），双向兼容。
    /// </summary>
    public int ProtocolVersion { get; set; } = CurrentProtocolVersion;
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

    /// <summary>线协议版本槽位（NU-69）——server→client 方向的能力声明。缺席（旧 server）读作 1，理由同 <see cref="CommandRequest.ProtocolVersion"/>。</summary>
    public int ProtocolVersion { get; set; } = CommandRequest.CurrentProtocolVersion;
}

/// <summary>
/// 错误信息
/// </summary>
public class ErrorInfo
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
