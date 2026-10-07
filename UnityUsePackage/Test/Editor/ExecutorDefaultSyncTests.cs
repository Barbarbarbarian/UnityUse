#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 默认值双定义护栏：Editor 侧 EditorPrefs 默认（ExecutorSettings，Control Panel
    /// "重置默认"的来源）与 Runtime 侧 ExecutionContext 字面量必须同步——
    /// 漂移会让面板显示的默认值与实际执行上限不一致。
    /// </summary>
    public class ExecutorDefaultSyncTests
    {
        [Test]
        public void EditorDefault_ObjectCreateCount_MatchesRuntimeDefault()
        {
            Assert.AreEqual(
                new ExecutionContext().MaxObjectCreateCount,
                UnityUse.ScriptExecutor.ExecutorSettings.DefaultMaxObjectCreateCount);
        }
    }
}
#endif
