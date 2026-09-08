namespace UnityUse.Cli.CliFramework;

/// <summary>
/// 全局 CLI 选项（Main 入口解析一次，各命令读取）。
/// </summary>
public static class CliOptions
{
    /// <summary>
    /// --json（或环境变量 UNITYUSE_JSON=1）：透传 Unity 原始 JSON 响应到 stdout，
    /// 与 MCP 工具的返回值逐字节一致。错误以 {"error": "..."} 形式走 stderr，
    /// 失败统一反映为退出码 1——stdout 恒为单个合法 JSON 文档（或为空）。
    /// </summary>
    public static bool JsonMode { get; set; }
}
