#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityUse.Usl;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// drag 动词调度测试（编辑模式，dispatch 后端，NU-132 A 层披露 + B 层冒泡）：
    /// 1) handler 在目标上：begin/move/end 全部送达，events_dispatched 诚实计数（逐项核对，
    ///    锁死"无条件 +1"回归）；
    /// 2) 全链无 drag handler：DragEnd 显式失败（drag delivered nowhere）——不再 completed 假绿；
    /// 3) handler 在父级（uGUI Slider/ScrollRect 标准形态）：begin 时经 GetEventHandler 解析
    ///    承接者，move/end 全部送达父级（B 层，1.1.0）——completed 且父级 Moves 计数到位；
    /// 4) 只有 IBeginDragHandler 没有 IDragHandler 的父级：仍显式失败并点名组件残缺。
    /// 路径口径：裸 IDENT 只按根对象解析（UslScrollTests 的 ScrollTarget 即根对象）；子物体
    /// 走 DragParent/DragChild 全路径。编辑模式验证器跳过射线（同款边界）。
    /// </summary>
    [TestFixture]
    public class UslDragTests
    {
        private GameObject _root = null!;
        private GameObject _parent = null!;
        private GameObject _child = null!;

        private class DragRecorder : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public int Begins, Moves, Ends;
            public void OnBeginDrag(PointerEventData eventData) => Begins++;
            public void OnDrag(PointerEventData eventData) => Moves++;
            public void OnEndDrag(PointerEventData eventData) => Ends++;
        }

        /// <summary>handler 全在父级（Slider 形态）：子物体只有 RectTransform，父物体承接 begin+drag。</summary>
        private class ParentOnlyDrag : MonoBehaviour, IBeginDragHandler, IDragHandler
        {
            public int Begins, Moves;
            public void OnBeginDrag(PointerEventData eventData) => Begins++;
            public void OnDrag(PointerEventData eventData) => Moves++;
        }

        /// <summary>只有 begin 没有 drag 的残缺 handler：B 层落地后唯一残留的零承接形态。</summary>
        private class BeginOnlyDrag : MonoBehaviour, IBeginDragHandler
        {
            public int Begins;
            public void OnBeginDrag(PointerEventData eventData) => Begins++;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            if (_child != null) Object.DestroyImmediate(_child);
            if (_parent != null) Object.DestroyImmediate(_parent);
        }

        private UslRunSnapshot RunToTerminal(string source, out UslBackendDispatch backend)
        {
            var (timeline, errors) = UslDriver.Parse(source);
            Assert.IsEmpty(errors, string.Join("; ", errors.ConvertAll(e => e.Message)));
            backend = new UslBackendDispatch();
            UslScheduler.Instance.TrySubmit(timeline!, backend,
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(string.IsNullOrEmpty(reject), reject);
            var ticks = 0;
            while (UslScheduler.Instance.IsRunning && ticks++ < 200)
                UslScheduler.Instance.Tick();
            return UslScheduler.Instance.Snapshot;
        }

        [Test]
        public void Drag_HandlerOnTarget_AllEventsDelivered_CountIsHonest()
        {
            _root = new GameObject("DragChild", typeof(RectTransform));
            var rec = _root.AddComponent<DragRecorder>();
            var snap = RunToTerminal("drag DragChild -> DragChild over 3f", out var backend);

            Assert.AreEqual("completed", snap.status, snap.error?.message);
            Assert.AreEqual(1, rec.Begins);
            Assert.AreEqual(3, rec.Moves, "over 3f → 3 步 → 3 次 OnDrag");
            Assert.AreEqual(1, rec.Ends);
            // 诚实计数分解：MoveTo=1（含悬停动作）+ beginDrag=1（pointerDown/pointerUp 无 handler=0）
            // + move×3=3 + endDrag=1 + 终态合成 exit=1（ReleaseAllHeld）= 7。
            // 旧代码 move 每步无条件 +1，同一脚本会报 10——计数必须只反映真实动作/派发响应
            Assert.AreEqual(7, backend.EventsDispatched);
        }

        [Test]
        public void Drag_NoHandlerAnywhere_FailsInsteadOfCompleted()
        {
            _root = new GameObject("DragChild", typeof(RectTransform));
            var snap = RunToTerminal("drag DragChild -> DragChild over 2f", out _);

            Assert.AreEqual("failed", snap.status, "全链无 handler 的 drag 不得报 completed（NU-132 假绿）");
            StringAssert.Contains("drag delivered nowhere", snap.error!.message);
            StringAssert.Contains("no IBeginDragHandler on 'DragChild' or its parents", snap.error.message);
            StringAssert.Contains("click_ui", snap.error.message, "救济指引点名替代通道");
        }

        [Test]
        public void Drag_HandlerOnParent_MovesDeliveredToParentHandler()
        {
            _parent = new GameObject("DragParent", typeof(ParentOnlyDrag));
            _child = new GameObject("DragChild", typeof(RectTransform));
            _child.transform.SetParent(_parent.transform);
            var rec = _parent.GetComponent<ParentOnlyDrag>();
            var snap = RunToTerminal("drag DragParent/DragChild -> DragParent/DragChild over 3f", out var backend);

            // B 层（1.1.0）：begin 时解析承接者（uGUI pointerDrag 语义），move/end 全部送达父级
            Assert.AreEqual("completed", snap.status, snap.error?.message);
            Assert.AreEqual(1, rec.Begins, "begin 冒泡到父级 handler");
            Assert.AreEqual(3, rec.Moves, "move 派给 GetEventHandler 解析的父级承接者（Slider/ScrollRect 标准形态）");
            // 计数不得因冒泡翻倍：hover-MoveTo=1 + beginDrag=1 + move×3 + 终态合成 exit=1 = 6
            //（pointerDown/Up 无 handler=0；endDrag 由 ReleaseAllHeld 兜底派发但 ParentOnlyDrag
            // 无 IEndDragHandler → 0——见 RunToTerminal 的 Tick 后 ReleaseAllHeld 路径）
            Assert.AreEqual(6, backend.EventsDispatched, "冒泡修复不得让计数虚高一倍（逐项核对）");
        }

        [Test]
        public void Drag_BeginOnlyHandlerOnParent_StillFailsNamingTheGap()
        {
            _parent = new GameObject("DragParent", typeof(BeginOnlyDrag));
            _child = new GameObject("DragChild", typeof(RectTransform));
            _child.transform.SetParent(_parent.transform);
            var rec = _parent.GetComponent<BeginOnlyDrag>();
            var snap = RunToTerminal("drag DragParent/DragChild -> DragParent/DragChild over 2f", out _);

            // B 层后唯一残留的零承接形态：承接了 begin 但组件缺 IDragHandler
            Assert.AreEqual("failed", snap.status);
            StringAssert.Contains("drag delivered nowhere", snap.error!.message);
            StringAssert.Contains("no IDragHandler responded", snap.error.message);
            Assert.AreEqual(1, rec.Begins);
        }
    }
}
#endif
