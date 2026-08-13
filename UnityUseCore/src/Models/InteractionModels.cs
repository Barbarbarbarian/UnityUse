namespace UnityUse.Core.Models;

/// <summary>
/// play_mode 命令参数
/// </summary>
public class PlayModeParameters
{
    /// <summary>动作："enter" / "exit" / "toggle"（默认 toggle）</summary>
    public string Action { get; set; } = "toggle";
}

/// <summary>
/// click_ui 命令参数
/// </summary>
public class ClickUiParameters
{
    /// <summary>目标路径（与 InstanceId / X,Y 三选一）</summary>
    public string? Path { get; set; }

    /// <summary>目标 Unity InstanceId</summary>
    public int? InstanceId { get; set; }

    /// <summary>屏幕坐标 X（与 Y 一起使用，CLI 的 --pos=x,y）</summary>
    public float? X { get; set; }

    /// <summary>屏幕坐标 Y</summary>
    public float? Y { get; set; }

    /// <summary>鼠标按键："left"（默认）/ "right" / "middle"</summary>
    public string? Button { get; set; }

    /// <summary>跳过射线验证，纯事件分发</summary>
    public bool NoRaycast { get; set; }

    /// <summary>射线未命中目标时判定失败（默认告警并继续分发）</summary>
    public bool RequireHit { get; set; }

    /// <summary>预留：注入后端（当前返回 not-yet-implemented 错误）</summary>
    public bool Real { get; set; }

    /// <summary>预留：目标空间，"ui"（默认）/ "auto"；"world" 当前返回未支持错误</summary>
    public string? Space { get; set; }
}
