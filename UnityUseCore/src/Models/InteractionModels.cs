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

/// <summary>
/// fill_inputfield 命令参数
/// </summary>
public class FillInputFieldParameters
{
    /// <summary>目标路径（与 InstanceId 二选一）</summary>
    public string? Path { get; set; }

    /// <summary>目标 Unity InstanceId</summary>
    public int? InstanceId { get; set; }

    /// <summary>写入的文本（必需）</summary>
    public string? Value { get; set; }

    /// <summary>true 时补发 onEndEdit/onSubmit（默认 false）——大量游戏在 end-edit 提交值</summary>
    public bool Submit { get; set; }
}

/// <summary>
/// run_input_script 命令参数（UIS 输入脚本，详见 Docs/UISInputScript.md）
/// </summary>
public class RunInputScriptParameters
{
    /// <summary>脚本文件路径（与 Code 二选一；支持绝对/项目根相对/自动补 .uis）</summary>
    public string? ScriptPath { get; set; }

    /// <summary>内联脚本内容（远程 Player 的文件系统与主机不共享，工具层以此内联）</summary>
    public string? Code { get; set; }

    /// <summary>调用级超时秒（默认 60，上限 3600；另受全局上限钳制）</summary>
    public double? TimeoutSec { get; set; }

    /// <summary>成功后删除脚本文件（临时脚本工作流）</summary>
    public bool DeleteOnSuccess { get; set; }

    /// <summary>终态后暂停 Editor（仅播放态生效，默认 true）——"世界只在脚本驱动期间前进"</summary>
    public bool? PauseOnFinish { get; set; }

    /// <summary>后端选择：auto（默认，injected 优先）/ dispatch / injected</summary>
    public string? Backend { get; set; }
}
