namespace UnityUse.Mcp.Server.Models;

/// <summary>
/// 管道信息（MCP 工具返回格式）
/// </summary>
public class PipeInfo
{
    public required string Name { get; init; }
    public required string ProjectName { get; init; }
    public string? Host { get; init; }
    public int? Port { get; init; }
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
    public string? PipeName { get; set; }
    public string? Error { get; set; }
}
