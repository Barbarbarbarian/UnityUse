namespace UnityUse.Mcp.Server.Models;

/// <summary>
/// 管道信息（MCP 工具返回格式）
/// </summary>
public class PipeInfo
{
    public required string Name { get; init; }
    public required string ProjectName { get; init; }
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
/// 断开响应（MCP 工具返回格式）
/// </summary>
public class DisconnectResponse
{
    public bool Success { get; set; } = true;
}
