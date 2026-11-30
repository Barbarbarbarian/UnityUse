#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.Usl;
using UnityUse.Runtime.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// InputCommands.ClickUi（分发后端）测试。
    /// 编辑模式下 Canvas 不驱动布局/渲染，射线验证明确降级（raycast_validation = "skipped: ..."），
    /// 这里验证编辑模式语义：事件分发、降级标注、--require-hit 失败关闭、--pos 明确报错。
    /// 射线验证的完整路径（遮挡检测/坐标点击）由 Play 模式下的狗食流程覆盖。
    /// </summary>
    [TestFixture]
    public class InputCommandsClickTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _eventSystemGo = null!;
        private GameObject _buttonGo = null!;
        private Button _button = null!;

        [SetUp]
        public void SetUp()
        {
            // 不用 HideAndDontSave：隐藏根不进场景枚举，SceneAddress 寻址不到（click_ui 改走 SceneAddress）
            _canvasGo = new GameObject("TestCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            _eventSystemGo = new GameObject("TestEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            _buttonGo = new GameObject("TestButton", typeof(RectTransform), typeof(Image), typeof(Button));
            _buttonGo.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_buttonGo.transform;
            rt.sizeDelta = new Vector2(200, 100);
            rt.anchoredPosition = Vector2.zero;
            _button = _buttonGo.GetComponent<Button>();


            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_buttonGo);
            Object.DestroyImmediate(_canvasGo);
            Object.DestroyImmediate(_eventSystemGo);
        }

        private static string Params(string inner) => "{" + inner + "}";

        [Test]
        public void Click_ByPath_InvokesOnClick()
        {
            var clicked = false;
            _button.onClick.AddListener(() => clicked = true);

            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\""));

            Assert.IsTrue(result.success, result.error);
            Assert.IsTrue(clicked, "onClick 应被触发");
            Assert.AreEqual("dispatch", result.backend);
            Assert.IsNotNull(result.screen_pos);
            CollectionAssert.Contains(result.handlers_invoked, "pointerClick");
            Assert.IsFalse(result.blocked, "编辑模式跳过射线验证，不应误报 blocked");
            StringAssert.Contains("skipped", result.raycast_validation);
        }

        [Test]
        public void Click_EditMode_RaycastSkipped_StillDispatches()
        {
            // 编辑模式下即使有遮挡物也不做射线判定，明确标注 skipped 并照常分发
            var coverGo = new GameObject("Cover", typeof(RectTransform), typeof(Image));
            coverGo.transform.SetParent(_canvasGo.transform, false);
            coverGo.hideFlags = HideFlags.HideAndDontSave;
            var coverRt = (RectTransform)coverGo.transform;
            coverRt.anchorMin = Vector2.zero;
            coverRt.anchorMax = Vector2.one;
            coverRt.sizeDelta = Vector2.zero;
            Canvas.ForceUpdateCanvases();

            var clicked = false;
            _button.onClick.AddListener(() => clicked = true);

            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\""));

            Assert.IsTrue(result.success, result.error);
            Assert.IsFalse(result.blocked, "编辑模式不做射线判定，不报 blocked");
            StringAssert.Contains("skipped", result.raycast_validation);
            Assert.IsTrue(clicked, "分发不受射线降级影响");

            Object.DestroyImmediate(coverGo);
        }

        [Test]
        public void Click_RequireHit_EditMode_FailsClosed()
        {
            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\",\"require_hit\":true"));

            Assert.IsFalse(result.success, "射线验证不可用时 --require-hit 应失败关闭");
            StringAssert.Contains("require-hit", result.error);
        }

        [Test]
        public void Click_ByPos_EditMode_ReturnsClearError()
        {
            var result = InputCommands.ClickUi(Params("\"x\":320,\"y\":240"));

            Assert.IsFalse(result.success, "编辑模式 --pos 依赖射线，应明确报错");
            StringAssert.Contains("raycast", result.error);
        }

        private class ClickRecorder : MonoBehaviour, IPointerClickHandler
        {
            public PointerEventData.InputButton? LastButton;
            public void OnPointerClick(PointerEventData eventData) => LastButton = eventData.button;
        }

        [Test]
        public void Click_RightButton_SkipsOnClick_ButReachesCustomHandler()
        {
            var onClickFired = false;
            _button.onClick.AddListener(() => onClickFired = true);
            var recorder = _buttonGo.AddComponent<ClickRecorder>();

            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\",\"button\":\"right\""));

            Assert.IsTrue(result.success, result.error);
            Assert.IsFalse(onClickFired, "uGUI Button.onClick 只响应左键");
            Assert.AreEqual(PointerEventData.InputButton.Right, recorder.LastButton, "自定义 handler 应收到右键");
        }

        [Test]
        public void Click_TargetNotFound_ReturnsError()
        {
            var result = InputCommands.ClickUi(Params("\"path\":\"No/Such/Object\""));
            Assert.IsFalse(result.success);
            StringAssert.Contains("not found", result.error);
        }

        [Test]
        public void Click_NoHandlerAnywhere_WarnsDeliveredNowhere()
        {
            // NU-57：纯 Image 无任何 pointer handler——click 零接手。此前 success=true
            // 且 handlers_invoked 为空静默返回；现在必须带 "click delivered nowhere" 警告
            var bareGo = new GameObject("BareImage", typeof(RectTransform), typeof(Image));
            bareGo.transform.SetParent(_canvasGo.transform, false);
            try
            {
                var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/BareImage\""));

                Assert.IsTrue(result.success, "零接手不是命令失败——是诚实警告（'?' 容忍语义由调用方裁决）");
                Assert.AreEqual(0, result.handlers_invoked.Count);
                StringAssert.Contains("click delivered nowhere", result.warning);
                StringAssert.Contains("IPointerClickHandler", result.warning);
            }
            finally
            {
                Object.DestroyImmediate(bareGo);
            }
        }

        [Test]
        public void Click_Real_P2_SubmitsViaScheduler_BatchmodeRejectedHere()
        {
            // 宿主工程未装 Input System 时（asmdef 引用被 Unity 静默丢弃、UNITYUSE_INPUTSYSTEM
            // 未定义），注入后端在运行期不可用——self-skip 而非 Fail（工具测试跑在别人的项目里
            // 不该制造假警报；本工具自己的宿主工程里该路径仍是全覆盖的，2026-10-09）
#if !UNITYUSE_INPUTSYSTEM
            Assert.Ignore("injected backend requires the Input System package; this project does not reference it (tool package test — skipped by design, not a project failure)");
#else
            // P2 起 --real = 注入后端单行时间线（经调度器异步）。双模式：
            // - headless/批处理（无 player loop）：提交被拒——本测试原始形态；
            // - 交互编辑器（真实 Test Runner）：提交成功——断言启动后立即 abort+Tick 收口，
            //   否则异步脚本泄漏到后续测试（目标随 TearDown 拆除 → 迟到的失败日志误伤无辜测试）
            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\",\"real\":true"));
            if (Application.isBatchMode)
            {
                Assert.IsFalse(result.success);
                Assert.AreEqual("injected (async)", result.backend);
                StringAssert.Contains("batchmode", result.error);
                return;
            }

            Assert.IsTrue(result.success, result.error);
            Assert.AreEqual("injected (async)", result.backend);
            Assert.IsTrue(UslScheduler.Instance.IsRunning, "提交后应在跑");
            UslScheduler.Instance.RequestAbort();
            UslScheduler.Instance.Tick();
            Assert.IsFalse(UslScheduler.Instance.IsRunning, "abort+Tick 应同步收口，不泄漏到后续测试");
#endif
        }

        [Test]
        public void Click_WorldSpace_ReturnsNotSupported()
        {
            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\",\"space\":\"world\""));
            Assert.IsFalse(result.success);
            StringAssert.Contains("not yet supported", result.error);
        }
    }
}
#endif
