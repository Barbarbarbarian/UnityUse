#nullable enable
using UnityEditor;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// Editor 侧桥接：TaskRegistry 位于 Runtime 程序集（Player 共用），
    /// 不能反向引用 PAQ；终态清理由本桥注入。任务标记的发射同样在此注入
    /// （退出 Play 的过渡窗口里 Unity 不派发日志回调，标记须经送达校验的直达路径）。
    /// </summary>
    [InitializeOnLoad]
    internal static class TaskRegistryEditorBridge
    {
        static TaskRegistryEditorBridge()
        {
            TaskRegistry.SetPendingIntentCompleter(PendingActionQueue.Complete);
            TaskRegistry.SetLogEmitter(UnityUse.Editor.Commands.LogCommands.LogCaptured);
        }
    }
}
