#if UNITY_EDITOR && UNITYUSE_INPUTSYSTEM
using NUnit.Framework;
using UnityEngine;
using UnityUse.InputScript;
using UnityUse.InputScript.Injection;
using UnityEngine.InputSystem;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// injected 后端测试（条件编译：工程含 com.unity.inputsystem 才编译——headless 宿主
    /// 无此包时整体编译出局，注入验证由 MyGame 等带 Input System 的工程跑）。
    ///
    /// 验证面：虚拟设备状态写入对轮询代码可见（Mouse.current/Keyboard.current 直读）、
    /// 组合键全量状态、ReleaseAllHeld 清理不变量 + 设备销毁。
    /// </summary>
    [TestFixture]
    public class UisInjectionTests
    {
        private UisBackendInjected _backend = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new UisBackendInjected();
        }

        [TearDown]
        public void TearDown()
        {
            _backend.ReleaseAllHeld();
        }

        private static UisTarget Coord(float x, float y) => new() { HasCoord = true, X = x, Y = y };

        [Test]
        public void Mouse_PositionVisibleToPolling()
        {
            var r = _backend.MoveTo(Coord(960, 540));
            Assert.IsNull(r.Error, r.Error);

            var mouse = Mouse.current;
            Assert.IsNotNull(mouse, "虚拟鼠标应成为 current（状态写入后）");
            Assert.AreEqual(960f, mouse!.position.value.x, 0.5f);
            Assert.AreEqual(540f, mouse.position.value.y, 0.5f);
        }

        [Test]
        public void Mouse_ButtonDownUp_VisibleToPolling()
        {
            var down = _backend.PointerDown(Coord(100, 100), 0);
            Assert.IsNull(down.Error, down.Error);
            Assert.IsTrue(Mouse.current!.leftButton.isPressed, "轮询代码应看见按下");

            var up = _backend.PointerUp(Coord(100, 100), 0);
            Assert.IsNull(up.Error, up.Error);
            Assert.IsFalse(Mouse.current.leftButton.isPressed, "轮询代码应看见释放");
        }

        [Test]
        public void Keyboard_Tap_VisibleToPolling()
        {
            var down = _backend.KeyDown("Space");
            Assert.IsNull(down.Error, down.Error);
            Assert.IsTrue(Keyboard.current!.spaceKey.isPressed, "轮询代码应看见 Space 按下");

            var up = _backend.KeyUp("Space");
            Assert.IsNull(up.Error, up.Error);
            Assert.IsFalse(Keyboard.current.spaceKey.isPressed);
        }

        [Test]
        public void Keyboard_Chord_FullStateComposition()
        {
            // 组合键：Control 按住期间 tap C —— 全量状态写入保证 {LeftCtrl, C} 并存
            _backend.KeyDown("LeftControl");
            _backend.KeyDown("C");
            var kb = Keyboard.current!;
            Assert.IsTrue(kb.leftCtrlKey.isPressed, "Control 保持按住");
            Assert.IsTrue(kb.cKey.isPressed, "C 按下");
            _backend.KeyUp("C");
            Assert.IsTrue(kb.leftCtrlKey.isPressed, "C 释放后 Control 仍按住（全量状态不误清）");
            Assert.IsFalse(kb.cKey.isPressed);
            _backend.KeyUp("LeftControl");
            Assert.IsFalse(kb.leftCtrlKey.isPressed);
        }

        [Test]
        public void KeyMapper_CodeStyleNames()
        {
            Assert.AreEqual(UnityEngine.InputSystem.Key.LeftCtrl, KeyMapper.Map("LeftControl"));
            Assert.AreEqual(UnityEngine.InputSystem.Key.Enter, KeyMapper.Map("Return"));
            // 数字行枚举为 Digit1..Digit9 连续、Digit0 殿后（1.7.0 Keyboard.cs）——不能按 Digit0 起始连续偏移
            Assert.AreEqual(UnityEngine.InputSystem.Key.Digit1, KeyMapper.Map("Alpha1"));
            Assert.AreEqual(UnityEngine.InputSystem.Key.Digit9, KeyMapper.Map("Alpha9"));
            Assert.AreEqual(UnityEngine.InputSystem.Key.Digit0, KeyMapper.Map("Alpha0"));
            Assert.AreEqual(UnityEngine.InputSystem.Key.NumpadEnter, KeyMapper.Map("KeypadEnter"));
            Assert.AreEqual(UnityEngine.InputSystem.Key.W, KeyMapper.Map("w"));
            // type 路径：数字字符映射（'5' → Digit5，无 Shift）
            Assert.AreEqual(UnityEngine.InputSystem.Key.Digit5, KeyMapper.MapChar('5', out var needShift));
            Assert.IsFalse(needShift);
            Assert.IsNull(KeyMapper.Map("NotAKey"));
        }

        [Test]
        public void ReleaseAllHeld_ReleasesAndRemovesDevices()
        {
            _backend.MoveTo(Coord(10, 10));
            _backend.PointerDown(Coord(10, 10), 0);
            _backend.KeyDown("W");

            var mouseId = Mouse.current!.deviceId;
            var keyboardId = Keyboard.current!.deviceId;

            _backend.ReleaseAllHeld();

            // 设备已注销：按 deviceId 找不到
            Assert.IsNull(InputSystem.GetDeviceById(mouseId), "虚拟鼠标应被移除");
            Assert.IsNull(InputSystem.GetDeviceById(keyboardId), "虚拟键盘应被移除");
        }

        [Test]
        public void Scheduler_TapVerb_RunsOnInjected()
        {
            // 调度器层：tap 动词跨 2 帧（down/up 分帧）经注入后端执行
            var (timeline, errors) = UisDriver.Parse("tap Space");
            Assert.IsEmpty(errors);

            var ok = InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendInjected(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(ok, reject);

            InputScriptScheduler.Instance.Tick();
            Assert.IsTrue(Keyboard.current!.spaceKey.isPressed, "第 1 帧：down");
            InputScriptScheduler.Instance.Tick();
            InputScriptScheduler.Instance.Tick();
            Assert.IsFalse(Keyboard.current.spaceKey.isPressed, "后续帧：up");
            // 跑到终态（tearDown 的 ReleaseAllHeld 兜底）
            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < 100)
                InputScriptScheduler.Instance.Tick();
        }
    }
}
#endif
