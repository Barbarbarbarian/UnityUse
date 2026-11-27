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

        [Test]
        public void EditorDefault_ReturnedSequenceLength_MatchesRuntimeDefault()
        {
            Assert.AreEqual(
                ExecutionContext.DefaultMaxReturnedSequenceLength,
                UnityUse.ScriptExecutor.ExecutorSettings.DefaultMaxReturnedSequenceLength);
            Assert.AreEqual(ExecutionContext.DefaultMaxReturnedSequenceLength,
                new ExecutionContext().MaxReturnedSequenceLength,
                "Runtime 侧没有控制面板，用的就是这个默认值");
        }

        [Test]
        public void ApplyToContext_CarriesReturnedSequenceLength()
        {
            // EditorPrefs 是机器级持久化（与本机真实编辑器共用）：先存后还原
            var saved = UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength;
            try
            {
                UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = 250;

                var context = new ExecutionContext();
                UnityUse.ScriptExecutor.ExecutorSettings.ApplyToContext(context);

                Assert.AreEqual(250, context.MaxReturnedSequenceLength);
            }
            finally
            {
                UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = saved;
            }
        }

        [Test]
        public void ReturnedSequenceLength_HasNoUnlimited_NeverStoresBelowOne()
        {
            // 隐式实体化没有墙钟超时兜底，必须有界：0 不表示无限，最小是 1
            var saved = UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength;
            try
            {
                UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = 0;
                Assert.AreEqual(1, UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength);

                UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = -5;
                Assert.AreEqual(1, UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength);
            }
            finally
            {
                UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = saved;
            }
        }
    }
}
#endif
