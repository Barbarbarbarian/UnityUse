namespace UnityUse.Mcp.Server.Models;

/// <summary>
/// 管道信息（MCP 工具返回格式）
/// </summary>
public class PipeInfo
{
    /// <summary>命名管道是内部实现细节（工程路径派生的哈希名，agent 无需理解）——
    /// scan 默认不返回此字段，include_pipe_name=true（诊断用途）才填充。</summary>
    public string? Name { get; init; }
    public required string ProjectName { get; init; }
    public string? Host { get; init; }
    public int? Port { get; init; }
    /// <summary>远程 Player(TCP/beacon 发现);本地编辑器为 false/缺省</summary>
    public bool? IsRemote { get; init; }

    // ── ping 富化字段（2026-10-27 路径寻址，来自 ScanPipesEnrichedAsync）──
    /// <summary>Unity 工程根目录（Runtime Player 为构建产物路径）。pair 按路径寻址的锚点。</summary>
    public string? ProjectPath { get; init; }
    /// <summary>Unity 版本（ping 响应）。</summary>
    public string? UnityVersion { get; init; }
    /// <summary>true=Editor，false=Runtime Player。</summary>
    public bool? IsEditor { get; init; }
    /// <summary>ping 是否有应答（AUTH_REQUIRED 也算活；null=未探测）；false=有套接字但不应答。</summary>
    public bool? Responding { get; init; }
}

/// <summary>
/// 连接响应（MCP 工具返回格式）
/// </summary>
public class ConnectResponse
{
    public bool Success { get; set; }
    public string? ProjectName { get; set; }
    public string? UnityVersion { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 扫描响应（MCP 工具返回格式）
/// </summary>
public class ScanResponse
{
    public List<PipeInfo> Pipes { get; set; } = new();
}

/// <summary>
/// 配对响应（MCP 工具返回格式）
/// </summary>
public class PairResponse
{
    public bool Success { get; set; }
    public string? ProjectName { get; set; }
    public string? UnityVersion { get; set; }
    public string? RenderPipeline { get; set; }
    public string? CurrentScene { get; set; }
    public bool IsPlaying { get; set; }
    /// <summary>Application.runInBackground——false 时失焦即暂停播放循环，后台采样/自动化前必须确认（可用 execute_script 开启）</summary>
    public bool RunInBackground { get; set; }
    /// <summary>编辑器 Interaction Mode（仅 Editor 连接；Runtime Player 为 null）。
    /// 非 no_throttling 时编辑器失焦被节流，后台命令显著变慢——提示用户在
    /// Tools/NovaUnityUse/Control Panel 开启"允许后台运行"，或 execute_script 设 EditorPrefs 后重启</summary>
    public string? EditorInteractionMode { get; set; }
    /// <summary>UnityUse 包是否以 Junction/符号链接形式导入(仅 Editor)。
    /// true = 实时联动源码仓库:源码改动会被本编辑器看到,但 Unity 变更扫描偶发漏文件,
    /// 源码改动后需 AssetDatabase.ImportAsset(..., ForceSynchronousImport) 强制重导入验证;
    /// false = 普通导入,源码仓库的后续改动与本编辑器无关。</summary>
    public bool? PackageIsLink { get; set; }
    /// <summary>UnityUse 包在本项目的导入路径(如 "Packages/UnityUsePackage";junction 名因宿主项目而异)。</summary>
    public string? PackagePath { get; set; }
    public string? PipeName { get; set; }
    public string? Error { get; set; }
    /// <summary>Unity 项目根目录（仅 Editor 有意义）。</summary>
    public string? ProjectPath { get; set; }
    /// <summary>项目中可复用的 addon 摘要（排除测试脚本）。仅 Editor 连接且扫描成功时填充。</summary>
    public List<AddonBrief>? Addons { get; set; }
    /// <summary>.unityuse 目录新建提示（2026-10-24）：本次 pair 创建了配置目录时非空——
    /// 目录跟随进程 CWD，shell 漂移会让配置静默落在错误位置；携带完整路径供 agent
    /// 核对，并提示把 .unityuse/ 排除出版本管理。null = 目录已存在。</summary>
    public string? ConnectionDirNote { get; set; }
}

/// <summary>
/// addon 精简摘要（用于 pair 返回，提示 agent 可复用的脚本）
/// </summary>
public class AddonBrief
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Category { get; set; }
}
