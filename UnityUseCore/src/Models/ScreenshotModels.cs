namespace UnityUse.Core.Models;

/// <summary>
/// capture_screenshot 命令参数
/// </summary>
public class ScreenshotParameters
{
    /// <summary>
    /// 目标物体路径（可选，仅 Scene View 有效）
    /// </summary>
    public string? TargetPath { get; set; }

    /// <summary>
    /// 目标物体 InstanceId（可选，优先于 TargetPath，仅 Scene View 有效）
    /// </summary>
    public int? TargetInstanceId { get; set; }

    /// <summary>
    /// 输出路径（可选，默认为项目 Temp 目录）
    /// </summary>
    public string? OutputPath { get; set; }

    /// <summary>
    /// 截图视图类型：scene 或 game（默认 scene）
    /// </summary>
    public string? View { get; set; }

    /// <summary>grounding 网格标注间距（像素，仅 game 视图；默认 100）</summary>
    public int? Grid { get; set; }

    /// <summary>十字线校验环 X（屏幕像素，左下原点，仅 game 视图）</summary>
    public float? AtX { get; set; }

    /// <summary>十字线校验环 Y</summary>
    public float? AtY { get; set; }
}

/// <summary>
/// capture_screenshot 命令响应
/// </summary>
public class ScreenshotResponse
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// 保存的文件路径
    /// </summary>
    public string? FilePath { get; set; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public string? Error { get; set; }

    /// <summary>
    /// 提示信息（异步截图时提醒文件需稍候才会写盘）
    /// </summary>
    public string? Message { get; set; }
}
