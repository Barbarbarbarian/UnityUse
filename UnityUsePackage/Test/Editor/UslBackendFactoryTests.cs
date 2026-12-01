#nullable enable
#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityUse.Usl;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 后端工厂 auto 启发式测试（2026-09-16 狗食反馈驱动：legacy StandaloneInputModule
    /// 工程上 auto=injected 导致拖拽"发生了但 UI 看不见"）。
    /// 无 Input System 的部分在 headless 可跑；涉及注入的条件编译部分由带包工程跑。
    /// </summary>
    [TestFixture]
    public class UslBackendFactoryTests
    {
#nullable enable
        private GameObject? _esGo;
#nullable restore

        [TearDown]
        public void TearDown()
        {
            if (_esGo != null) Object.DestroyImmediate(_esGo);
            _esGo = null;
        }

#nullable enable
        private EventSystem MakeEventSystem(System.Type? moduleType)
        {
            _esGo = new GameObject("FactoryTestES", typeof(EventSystem));
            var es = _esGo.GetComponent<EventSystem>();
            if (moduleType != null) es.gameObject.AddComponent(moduleType);
            return es;
        }
#nullable restore

        // ── headless 可跑：无 Input System 时 auto 恒 dispatch ──

        [Test]
        public void Auto_NoEventSystem_NoKeyboard_Dispatch()
        {
            var b = UslBackendFactory.Create("auto", needsKeyboard: false, out var name, out var err);
            Assert.IsNull(err, err);
            Assert.AreEqual("dispatch", name);
            Assert.IsInstanceOf<UslBackendDispatch>(b);
        }

        [Test]
        public void Auto_LegacyInputModule_NoKeyboard_Dispatch()
        {
            MakeEventSystem(typeof(StandaloneInputModule));
            var b = UslBackendFactory.Create("auto", needsKeyboard: false, out var name, out var err);
            Assert.IsNull(err, err);
            Assert.AreEqual("dispatch", name);
        }

        [Test]
        public void UnknownBackend_Rejected()
        {
            var b = UslBackendFactory.Create("telepathy", needsKeyboard: false, out _, out var err);
            Assert.IsNull(b);
            StringAssert.Contains("unknown backend", err);
        }

#if UNITY_USE_INPUTSYSTEM
        // ── 需要 Input System 包（headless 宿主无包，自动编译出局）──

        [Test]
        public void Auto_InputSystemUIInputModule_NoKeyboard_Injected()
        {
            MakeEventSystem(typeof(InputSystemUIInputModule));
            var b = UslBackendFactory.Create("auto", needsKeyboard: false, out var name, out var err);
            Assert.IsNull(err, err);
            Assert.AreEqual("injected", name, "场景用 IS UI 模块 → auto 应选 injected（UI 事件与游戏轮询都可见）");
            b?.ReleaseAllHeld();
        }

        [Test]
        public void Auto_NeedsKeyboard_Injected()
        {
            MakeEventSystem(typeof(StandaloneInputModule));
            var b = UslBackendFactory.Create("auto", needsKeyboard: true, out var name, out _);
            Assert.AreEqual("injected", name, "键盘动词只有 injected 能喂，模块无关");
            b?.ReleaseAllHeld();
        }

        [Test]
        public void Explicit_Injected_Available_Injected()
        {
            var b = UslBackendFactory.Create("injected", needsKeyboard: false, out var name, out var err);
            Assert.IsNull(err, err);
            Assert.AreEqual("injected", name);
            b?.ReleaseAllHeld();
        }
#endif
    }
}
#endif
