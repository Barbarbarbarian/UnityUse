#if UNITY_EDITOR && UNITYUSE_INPUTSYSTEM
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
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

        [Test]
        public void KeyMapper_MapChar_PunctuationAndShiftSemantics()
        {
            // 基础标点（无 Shift）
            Assert.AreEqual(UnityEngine.InputSystem.Key.Period, KeyMapper.MapChar('.', out var noShift));
            Assert.IsFalse(noShift);
            Assert.AreEqual(UnityEngine.InputSystem.Key.Space, KeyMapper.MapChar(' ', out _));
            // 上档符号 = Shift + 下档键（修复前 ':' '_ '!' 等不置 Shift 或不可映射）
            Assert.AreEqual(UnityEngine.InputSystem.Key.Semicolon, KeyMapper.MapChar(':', out var colonShift));
            Assert.IsTrue(colonShift, "':' = Shift + ';'");
            Assert.AreEqual(UnityEngine.InputSystem.Key.Minus, KeyMapper.MapChar('_', out var usShift));
            Assert.IsTrue(usShift, "'_' = Shift + '-'");
            Assert.AreEqual(UnityEngine.InputSystem.Key.Digit1, KeyMapper.MapChar('!', out var bangShift));
            Assert.IsTrue(bangShift, "'!' = Shift + 1");
            Assert.AreEqual(UnityEngine.InputSystem.Key.Slash, KeyMapper.MapChar('?', out var qShift));
            Assert.IsTrue(qShift, "'?' = Shift + '/'");
            // 不可映射字符显式失败（C# 语义的 char 全集之外）
            Assert.IsNull(KeyMapper.MapChar('é', out _));
        }

        [Test]
        public void Scheduler_Type_TwoStrings_SecondIsText_PunctuationMapped()
        {
            // 双 STRING 消歧（修复前:第一个 STRING 被当文本打进焦点框）+ 标点接线
            //（修复前 ',' 走单字符键名 → unknown key → step_failed）。
            // '?' 容忍点击聚焦失败（NoSuchPath 不存在），验证目标确实被消费为路径。
            var (timeline, errors) = UisDriver.Parse("type? \"NoSuchPath\" \",a\"");
            Assert.IsEmpty(errors, string.Join("; ", errors));

            var backend = new UisBackendInjected();
            var ok = InputScriptScheduler.Instance.TrySubmit(timeline!, backend,
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(ok, reject);

            var pressed = new System.Collections.Generic.HashSet<UnityEngine.InputSystem.Key>();
            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < 200)
            {
                InputScriptScheduler.Instance.Tick();
                var kb = Keyboard.current;
                if (kb == null) continue;
                foreach (var k in kb.allKeys)
                    if (k != null && k.isPressed) pressed.Add(k.keyCode);
            }

            var snap = InputScriptScheduler.Instance.Snapshot;
            Assert.AreEqual("completed", snap.status);
            CollectionAssert.AreEquivalent(new[] { UnityEngine.InputSystem.Key.Comma, UnityEngine.InputSystem.Key.A }, pressed,
                "第二个 STRING 是文本（',' 与 'a'）；修复前文本是 \"NoSuchPath\"（N/o/S/u… 全套按键）");
        }

        [Test]
        public void Scheduler_Type_TextEvent_ReachesTextInputConsumers()
        {
            // 文本通道（2026-10）：与键状态成对的字符事件——TMP/InputField 等 onTextInput 消费者
            // 修复前只写键盘状态，文本级消费者一个字符都收不到
            var (timeline, errors) = UisDriver.Parse("type? \"NoSuchPath\" \"a,\"");
            Assert.IsEmpty(errors, string.Join("; ", errors));

            var backend = new UisBackendInjected();
            var ok = InputScriptScheduler.Instance.TrySubmit(timeline!, backend,
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(ok, reject);

            var received = new System.Collections.Generic.List<char>();
            Keyboard.current!.onTextInput += received.Add;
            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < 200)
            {
                InputScriptScheduler.Instance.Tick();
                InputSystem.Update();   // 测试域无 player loop——手动驱动输入更新处理 TextEvent 队列
            }

            var snap = InputScriptScheduler.Instance.Snapshot;
            Assert.AreEqual("completed", snap.status);
            CollectionAssert.AreEqual(new[] { 'a', ',' }, received,
                "字符事件应按序到达 onTextInput 消费者（键状态之外的文本通道）");
        }

        [Test]
        public void Scheduler_Type_CharactersReachFocusedInputField()
        {
            // 焦点字段的 IMGUI 事件泵投递（legacy InputField 与 TMP 共用 ProcessEvent(Event) 入口）：
            // 修复前合成字符只走 IS 管线，字段一个字都收不到
            var canvasGo = new GameObject("TypeCanvas", typeof(Canvas));
            var esGo = new GameObject("TypeES", typeof(EventSystem));
            var fieldGo = new GameObject("TypeField", typeof(RectTransform), typeof(Image));
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(fieldGo.transform, false);
            var field = fieldGo.AddComponent<InputField>();
            field.textComponent = textGo.GetComponent<Text>();

            try
            {
                // 编辑态脚手架：真实激活链（LateUpdate→ActivateInputFieldInternal→m_AllowInput）
                // 依赖 player loop，测试域直接置位私有许可位 + 选定
                typeof(InputField).GetField("m_AllowInput",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .SetValue(field, true);
                Object.FindObjectOfType<EventSystem>().SetSelectedGameObject(fieldGo);

                var (timeline, errors) = UisDriver.Parse("type \"123\"");
                Assert.IsEmpty(errors, string.Join("; ", errors));
                var backend = new UisBackendInjected();
                Assert.IsTrue(InputScriptScheduler.Instance.TrySubmit(timeline!, backend,
                    UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reject), reject);

                var ticks = 0;
                while (InputScriptScheduler.Instance.IsRunning && ticks++ < 200)
                    InputScriptScheduler.Instance.Tick();

                Assert.AreEqual("completed", InputScriptScheduler.Instance.Snapshot.status);
                Assert.AreEqual("123", field.text, "合成字符应经 ProcessEvent 到达焦点 InputField 的文本");
            }
            finally
            {
                Object.DestroyImmediate(fieldGo);
                Object.DestroyImmediate(canvasGo);
                Object.DestroyImmediate(esGo);
            }
        }

        [Test]
        public void RejectedSubmit_ReleasesInjectedBackendDevices()
        {
            // 单飞拒绝路径的资源清理（修复前:虚拟设备永驻）
            var (timeline, _) = UisDriver.Parse("wait 50f");
            var running = new UisBackendDispatch();
            Assert.IsTrue(InputScriptScheduler.Instance.TrySubmit(timeline!, running,
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out _));

            var backend2 = new UisBackendInjected();
            var mouseId = Mouse.current!.deviceId;   // backend2 的虚拟鼠标（最新添加即 current）
            var rejected = !InputScriptScheduler.Instance.TrySubmit(timeline!, backend2,
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reason);
            Assert.IsTrue(rejected);
            StringAssert.Contains("single-flight", reason);
            Assert.IsNull(InputSystem.GetDeviceById(mouseId), "拒绝路径应销毁虚拟鼠标（修复前:永驻并干扰设备匹配）");

            // 收尾首脚本
            InputScriptScheduler.Instance.RequestAbort();
            InputScriptScheduler.Instance.Tick();
        }
    }
}
#endif
