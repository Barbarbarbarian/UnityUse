namespace UnityUse.Mcp.Server.Tools;

/// <summary>
/// 工具参数枚举。SDK 的 JsonStringEnumConverter 使枚举参数按字符串绑定（大小写不敏感），
/// JSON schema 会暴露枚举值——agent 传错值在客户端 schema 校验即报错，不再白跑一趟 Unity。
/// 枚举成员仅在 MCP 工具签名上使用；发往 Unity 的载荷在调用点 ToLowerInvariant() 成小写字符串，
/// 与 Unity 侧命令处理器的既有解析完全兼容。
/// </summary>

/// <summary>get_logs 的日志级别过滤。</summary>
public enum LogLevelFilter
{
    All,
    Error,
    Warning,
    Log,
}

/// <summary>play_mode 的目标模式。</summary>
public enum PlayModeAction
{
    Enter,
    Exit,
    Toggle,
}

/// <summary>capture_screenshot 的视图。</summary>
public enum ScreenshotView
{
    Scene,
    Game,
}

/// <summary>script_ref 的章节。</summary>
public enum ScriptRefSection
{
    Basic,
    Types,
    Control,
    Builtin,
    Safety,
    Addon,
}

/// <summary>uis_ref 的章节。</summary>
public enum UisRefSection
{
    Verbs,
    Targeting,
    Timing,
    Waits,
    Errors,
    Backends,
    Examples,
}

/// <summary>scan_tests / run_tests 的测试模式。</summary>
public enum TestExecutionMode
{
    Edit,
    Play,
    Both,
}

/// <summary>record_input 的动作。</summary>
public enum RecordInputAction
{
    Start,
    Pause,
    Resume,
    Stop,
    Discard,
    Status,
}

/// <summary>click_ui 的鼠标按键。</summary>
public enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>run_input_script 的输入后端。</summary>
public enum InputScriptBackend
{
    Auto,
    Dispatch,
    Injected,
}
