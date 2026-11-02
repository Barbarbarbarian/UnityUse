#nullable enable
using UnityEditor;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// Editor 侧桥接：TaskRegistry 位于 Runtime 程序集（Player 共用），
    /// 不能反向引用 PAQ；终态清理由本桥注入。
    /// </summary>
    [InitializeOnLoad]
    internal static class TaskRegistryEditorBridge
    {
        static TaskRegistryEditorBridge()
        {
            TaskRegistry.SetPendingIntentCompleter(PendingActionQueue.Complete);
        }
    }
}
