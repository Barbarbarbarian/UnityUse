#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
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
            _canvasGo = new GameObject("TestCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            _eventSystemGo = new GameObject("TestEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            _buttonGo = new GameObject("TestButton", typeof(RectTransform), typeof(Image), typeof(Button));
            _buttonGo.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_buttonGo.transform;
            rt.sizeDelta = new Vector2(200, 100);
            rt.anchoredPosition = Vector2.zero;
            _button = _buttonGo.GetComponent<Button>();

            // HideAndDontSave：测试物体不写入场景、不把用户当前场景标脏
            // （否则编辑模式测试会触发用户的场景保存对话框）
            _canvasGo.hideFlags = HideFlags.HideAndDontSave;
            _eventSystemGo.hideFlags = HideFlags.HideAndDontSave;
            _buttonGo.hideFlags = HideFlags.HideAndDontSave;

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
        public void Click_Real_P2_SubmitsViaScheduler_BatchmodeRejectedHere()
        {
            // P2 起 --real = 注入后端单行时间线（经调度器异步）；headless 是 batchmode（无 player loop），
            // 提交被拒——非 batchmode 环境的完整路径由 KMLG 狗食覆盖
            var result = InputCommands.ClickUi(Params("\"path\":\"TestCanvas/TestButton\",\"real\":true"));
            Assert.IsFalse(result.success);
            Assert.AreEqual("injected (async)", result.backend);
            StringAssert.Contains("batchmode", result.error);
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
