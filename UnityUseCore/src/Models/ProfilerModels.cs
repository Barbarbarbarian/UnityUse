namespace UnityUse.Core.Models;

/// <summary>
/// profile_analyze 参数
/// </summary>
public class ProfileAnalyzeParameters
{
    public int? Frames { get; set; }
    public int? Top { get; set; }
    public string? DumpPath { get; set; }
}

/// <summary>
/// profile_analyze 响应（客户端侧最小镜像，完整字段见 Docs/Tools.md）
/// </summary>
public class ProfileAnalyzeResponse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public bool Truncated { get; set; }
    public string? DumpPath { get; set; }
    public string? DumpError { get; set; }
}
