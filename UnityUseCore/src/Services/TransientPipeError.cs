namespace UnityUse.Core.Services;

/// <summary>
/// "管道被域重载断开"类瞬时故障的判定——CLI 与 MCP Server 的自动重试守卫共用。
/// 此前两个前端各写一份（StatelessToolBase / UnityCommandBase），改了一处漏另一处就会出现
/// "CLI 重试、MCP 不重试"的分叉；放在 Core（共享层）成为唯一实现。
/// 不含 OperationCanceledException / ResponseTimeoutException / ResponseReceiveException：
/// 命令发出后的等待超时或接收 I/O 故障都意味着命令可能已在 Unity 执行，重试会重复副作用
/// （ResponseReceiveException 把 IOException 包在 InnerException 里，自身不是 IOException，
/// 所以不会落进下面的 IOException 分支）。连接阶段的失败由 GetConnectedAsync 内部的重试循环处理。
/// </summary>
public static class TransientPipeError
{
    /// <summary>该异常是否属于值得自动重试一次的瞬态连接故障。</summary>
    public static bool IsTransient(Exception ex) =>
        ex is IOException
        || ex is TimeoutException
        || (ex is InvalidOperationException ioe && ioe.Message.Contains("Connection to Unity was lost"));
}
