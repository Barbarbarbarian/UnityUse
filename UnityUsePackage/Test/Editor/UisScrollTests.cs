#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityUse.InputScript;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// scroll 动词调度测试（编辑模式，dispatch 后端）：IScrollHandler 记录器断言收到
    /// OnScroll 及 scrollDelta 值——不断言 ScrollRect 位移（编辑态布局不驱动，
    /// 与 ClickUi 测试同款边界；真实 ScrollRect 滚动由 bridge ScrollView 狗食覆盖）。
    /// </summary>
    [TestFixture]
    public class UisScrollTests
    {
        private GameObject _target = null!;

        private class ScrollRecorder : MonoBehaviour, IScrollHandler
        {
            public int Calls;
            public Vector2 LastDelta;
            public void OnScroll(PointerEventData eventData)
            {
                Calls++;
                LastDelta = eventData.scrollDelta;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _target = new GameObject("ScrollTarget", typeof(RectTransform), typeof(ScrollRecorder));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_target);
        }

        private UisRunSnapshot RunToTerminal(string source)
        {
            var (timeline, errors) = UisDriver.Parse(source);
            Assert.IsEmpty(errors, string.Join("; ", errors.ConvertAll(e => e.Message)));
            InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(string.IsNullOrEmpty(reject), reject);
            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < 200)
                InputScriptScheduler.Instance.Tick();
            return InputScriptScheduler.Instance.Snapshot;
        }

        [Test]
        public void Scroll_TargetForm_InvokesScrollHandler()
        {
            var snap = RunToTerminal("scroll ScrollTarget +3");
            Assert.AreEqual("completed", snap.status, snap.error?.message);

            var rec = _target.GetComponent<ScrollRecorder>();
            Assert.AreEqual(1, rec.Calls);
            Assert.AreEqual(3f, rec.LastDelta.y, 0.01f, "正刻度 = 向上（scrollDelta.y 为正）");
        }

        [Test]
        public void Scroll_NegativeNotches()
        {
            RunToTerminal("scroll ScrollTarget -2");
            var rec = _target.GetComponent<ScrollRecorder>();
            Assert.AreEqual(-2f, rec.LastDelta.y, 0.01f);
        }

        [Test]
        public void Scroll_NoTarget_EditMode_FailsWithGuidance()
        {
            var snap = RunToTerminal("scroll -1");
            Assert.AreEqual("failed", snap.status);
            StringAssert.Contains("target the ScrollView", snap.error!.message, "无目标在编辑态应给指引");
        }
    }
}
#endif
