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
/// 管道信息（本地 NamedPipe 和远程 TCP 共用）
/// </summary>
public class PipeInfo
{
    public required string Name { get; init; }
    public required string ProjectName { get; init; }
    /// <summary>远程 TCP 主机地址（null = 本地 NamedPipe）</summary>
    public string? Host { get; init; }
    /// <summary>远程 TCP 端口（null = 本地 NamedPipe）</summary>
    public int? Port { get; init; }
    /// <summary>线协议版本（NU-69）：来自 UDP 信标的 version 字段；本地管道与旧 Player（信标无此键）读作 1（v1 语义）。</summary>
    public int Version { get; init; } = 1;

    // ── ping 富化字段（2026-10-27 路径寻址）：raw 枚举时为 null，
    //    ScanPipesEnrichedAsync 逐实例 ping 后回填；探测失败 Responding=false ──

    /// <summary>Unity 项目根目录（Assets 父目录；Runtime Player 为构建产物路径）。
    /// 路径寻址的锚点：pair 按路径解析、配置自愈、cwd 消歧都用它。</summary>
    public string? ProjectPath { get; set; }
    /// <summary>Unity 版本（ping 响应）。</summary>
    public string? UnityVersion { get; set; }
    /// <summary>true=Editor，false=Runtime Player（ping 响应）。</summary>
    public bool? IsEditor { get; set; }
    /// <summary>ping 是否有应答（AUTH_REQUIRED 也算活；null=未探测）。
    /// false = 有套接字文件但不应答——主循环被堵或半死进程，本身是要暴露的状态。</summary>
    public bool? Responding { get; set; }

    /// <summary>是否是远程 TCP 连接</summary>
    public bool IsRemote => !string.IsNullOrEmpty(Host) && Port.HasValue;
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
    /// <summary>Application.runInBackground——Play Mode 下 false 时失焦会暂停播放循环，后台采样/自动化前必须确认或开启</summary>
    public bool RunInBackground { get; set; }
    /// <summary>编辑器 Interaction Mode（见 Unity 端 PingResult 同名字段；Runtime Player 连接为 null）。
    /// no_throttling 只取消前台 update 空闲等待；失焦 EditMode 在所有模式下仍会降频</summary>
    public string? EditorInteractionMode { get; set; }
    /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor)。
    /// true = 实时联动源码仓库,但 Unity 变更扫描偶发漏文件,源码改动后需强制重导入验证;
    /// false = 普通导入,源码仓库的后续改动与本编辑器无关。见 Unity 端 PingResult 同名字段。</summary>
    public bool? PackageIsLink { get; set; }
    /// <summary>UnityUse 包在本项目的导入路径(如 "Packages/UnityUsePackage";junction 名因宿主而异)。</summary>
    public string? PackagePath { get; set; }
    public string? Error { get; set; }
    /// <summary>Unity 项目根目录（Assets 父目录）。仅 Editor 有意义；Runtime Player 为构建路径。</summary>
    public string? ProjectPath { get; set; }
    /// <summary>是否为 Editor 连接（true=Editor，false=Runtime Player）。用于判断是否值得扫描 addon。</summary>
    public bool IsEditor { get; set; } = true;
    /// <summary>项目内可复用的 addon 摘要（来自 ping include_addons）。仅 pair 时请求。</summary>
    public List<AddonInfo>? Addons { get; set; }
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
    /// <summary>Application.runInBackground——Play Mode 下 false 时失焦会暂停播放循环（见 Unity 端 PingResult 同名字段）</summary>
    public bool RunInBackground { get; set; }
    /// <summary>编辑器 Interaction Mode（见 Unity 端 PingResult 同名字段；Runtime Player 连接为 null）。
    /// no_throttling 只取消前台 update 空闲等待；失焦 EditMode 在所有模式下仍会降频</summary>
    public string? EditorInteractionMode { get; set; }
    /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor)。见 Unity 端 PingResult 同名字段。</summary>
    public bool? PackageIsLink { get; set; }
    /// <summary>UnityUse 包导入路径(如 "Packages/UnityUsePackage")。</summary>
    public string? PackagePath { get; set; }
    /// <summary>Unity 项目根目录。仅 Editor 有意义；Runtime Player 为构建路径。</summary>
    public string? ProjectPath { get; set; }
    /// <summary>是否为 Editor 连接（true=Editor，false=Runtime Player）。用于判断是否值得扫描 addon。</summary>
    public bool IsEditor { get; set; } = true;
    /// <summary>项目内可复用的 addon 摘要。仅 ping 带 include_addons=true 时填充。</summary>
    public List<AddonInfo>? Addons { get; set; }
}

/// <summary>
/// 断开响应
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
    /// <summary>Application.runInBackground——Play Mode 下 false 时失焦会暂停播放循环（见 Unity 端 PingResult 同名字段）</summary>
    public bool RunInBackground { get; set; }
    /// <summary>编辑器 Interaction Mode（见 Unity 端 PingResult 同名字段；Runtime Player 连接为 null）。
    /// no_throttling 只取消前台 update 空闲等待；失焦 EditMode 在所有模式下仍会降频</summary>
    public string? EditorInteractionMode { get; set; }
    /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor)。见 Unity 端 PingResult 同名字段。</summary>
    public bool? PackageIsLink { get; set; }
    /// <summary>UnityUse 包导入路径(如 "Packages/UnityUsePackage")。</summary>
    public string? PackagePath { get; set; }
    public string? ProjectPath { get; set; }
    public bool IsEditor { get; set; } = true;
    /// <summary>项目内可复用的 addon 摘要。仅 ping 带 include_addons=true 时填充。</summary>
    public List<AddonInfo>? Addons { get; set; }
}
