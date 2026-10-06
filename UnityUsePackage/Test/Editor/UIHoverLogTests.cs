#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.InputScript;
using UnityUse.Runtime.TestFixtures;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UIHoverLog 悬停日志测试 + dispatch 后端 enter/exit 配对测试。
    /// 进入/退出经 ExecuteEvents 直喂（dispatch 同款路径）；保持心跳用 TickFrame()
    /// 直调驱动（编辑模式 Update 不跑；SendMessage 版会在编辑态触发引擎
    /// ShouldRunBehaviour 断言错误）。日志经 logMessageReceived 捕获断言（不依赖 LogAssert）。
    /// </summary>
    [TestFixture]
    public class UIHoverLogTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _esGo = null!;
        private GameObject _slotA = null!, _slotB = null!;
        private readonly List<string> _logs = new();

        [SetUp]
        public void SetUp()
        {
            _canvasGo = new GameObject("HoverCanvas", typeof(Canvas), typeof(GraphicRaycaster));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _esGo = new GameObject("HoverES", typeof(EventSystem), typeof(StandaloneInputModule));

            _slotA = NewSlot("HoverSlotA", -100);
            _slotB = NewSlot("HoverSlotB", 100);
            Canvas.ForceUpdateCanvases();

            _logs.Clear();
            Application.logMessageReceived += Capture;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
            Object.DestroyImmediate(_slotA);
            Object.DestroyImmediate(_slotB);
            Object.DestroyImmediate(_canvasGo);
            Object.DestroyImmediate(_esGo);
        }

        private void Capture(string condition, string stackTrace, LogType type) => _logs.Add(condition);

        private bool HasLog(string expected) => _logs.Contains(expected);

        private GameObject NewSlot(string name, float x)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(UIHoverLog));
            go.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(80, 80);
            rt.anchoredPosition = new Vector2(x, 0);
            go.hideFlags = HideFlags.HideAndDontSave;
            return go;
        }

        [Test]
        public void Enter_Exit_Paired()
        {
            var hover = _slotA.GetComponent<UIHoverLog>();
            var ped = new PointerEventData(EventSystem.current);

            ExecuteEvents.ExecuteHierarchy(_slotA, ped, ExecuteEvents.pointerEnterHandler);
            Assert.IsTrue(hover.Hovered);
            Assert.IsTrue(HasLog("[UISlotHover] HoverSlotA: enter"), "进入应输出 enter 日志");

            hover.TickFrame();          // 编辑模式手动驱动帧
            ExecuteEvents.ExecuteHierarchy(_slotA, ped, ExecuteEvents.pointerExitHandler);
            Assert.IsFalse(hover.Hovered);
            Assert.IsTrue(HasLog("[UISlotHover] HoverSlotA: exit after 1f"), "退出应带累计帧数");
        }

        [Test]
        public void Heartbeat_Every30Frames()
        {
            var hover = _slotA.GetComponent<UIHoverLog>();
            var ped = new PointerEventData(EventSystem.current);

            ExecuteEvents.ExecuteHierarchy(_slotA, ped, ExecuteEvents.pointerEnterHandler);

            for (var i = 1; i <= 30; i++)
                hover.TickFrame();

            Assert.AreEqual(30, hover.HoverFrames);
            Assert.AreEqual(1, _logs.FindAll(l => l == "[UISlotHover] HoverSlotA: hovering 30f").Count,
                "第 30 帧恰好一条心跳");
        }

        [Test]
        public void Exit_IgnoredWhenNotHovered()
        {
            var hover = _slotA.GetComponent<UIHoverLog>();
            var ped = new PointerEventData(EventSystem.current);

            ExecuteEvents.ExecuteHierarchy(_slotA, ped, ExecuteEvents.pointerExitHandler);
            Assert.IsFalse(hover.Hovered, "未进入时的 exit 应被忽略（不成对的日志比没日志更糟）");
            Assert.AreEqual(0, _logs.Count, "不应有任何日志输出");
        }

        [Test]
        public void Dispatch_HoverTracker_PairsEnterExit()
        {
            // 编辑模式 GraphicRaycaster 无法命中（Graphic OnEnable 不触发），配对逻辑
            // 通过 UisHoverTracker 直接驱动——与 MoveTo 内部使用的同一组件
            var hoverA = _slotA.GetComponent<UIHoverLog>();
            var hoverB = _slotB.GetComponent<UIHoverLog>();
            var ped = new PointerEventData(EventSystem.current);
            var tracker = new UisBackendDispatch.UisHoverTracker();

            tracker.Update(_slotA, ped);
            Assert.IsTrue(hoverA.Hovered, "指针到 A → A enter");
            Assert.IsFalse(hoverB.Hovered);

            tracker.Update(_slotB, ped);
            Assert.IsFalse(hoverA.Hovered, "指针到 B → A exit（配对）");
            Assert.IsTrue(hoverB.Hovered);

            tracker.Update(null, ped);
            Assert.IsFalse(hoverB.Hovered, "合成指针消失 → exit 收尾");
            Assert.IsTrue(HasLog("[UISlotHover] HoverSlotA: exit after 0f"), "A 的 exit 由配对补发");
        }
    }
}
#endif
