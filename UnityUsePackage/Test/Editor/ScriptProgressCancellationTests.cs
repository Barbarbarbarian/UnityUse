#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 长脚本可取消进度条的节流决策单测（脚本无墙钟超时，2026-11-10 移除；进度条是人工出路）。
    /// UI 交互（显示/点击取消）由活编辑器验收覆盖；这里锁纯函数。
    /// </summary>
    [TestFixture]
    public class ScriptProgressCancellationTests
    {
        [Test]
        public void Silent_DuringFirstSecond()
        {
            Assert.IsFalse(ScriptProgressCancellation.ShouldRefresh(0, -1));
            Assert.IsFalse(ScriptProgressCancellation.ShouldRefresh(999.9, -1));
        }

        [Test]
        public void FirstShown_AtOneSecond_ThenThrottled()
        {
            Assert.IsTrue(ScriptProgressCancellation.ShouldRefresh(1000, -1), "first show at the 1s threshold");
            Assert.IsFalse(ScriptProgressCancellation.ShouldRefresh(1200, 1000), "within the refresh interval");
            Assert.IsTrue(ScriptProgressCancellation.ShouldRefresh(1400, 1000), "400ms elapsed since last show");
            Assert.IsTrue(ScriptProgressCancellation.ShouldRefresh(3000, 1000), "long statement boundary — always refresh");
        }
    }
}
#endif
