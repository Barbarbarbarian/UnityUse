#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityUse.Runtime.TestFixtures;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UisPlaygroundApp 演练场对话流程测试：Open 打开（清空输入框）→ Confirm 显示文本并
    /// 关闭 → Cancel 仅关闭。层级用 legacy InputField（App 只经反射读写 text 属性，
    /// 与 TMP 同构）；对话框模仿 builder 预置 inactive（transform.Find 可见 inactive）。
    /// 编辑模式 Awake 不触发——显式 EnsureWired()。
    /// </summary>
    [TestFixture]
    public class UisPlaygroundAppTests
    {
        private GameObject _root = null!;
        private GameObject _dialog = null!;
        private Button _open = null!, _confirm = null!, _cancel = null!;
        private InputField _field = null!;
        private Text _display = null!, _counter = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("AppRoot");
            var main = new GameObject("MainPanel");
            main.transform.SetParent(_root.transform, false);

            _open = NewButton(main.transform, "OpenDialogBtn");
            _counter = NewText(main.transform, "CounterLabel");
            _counter.text = "Clicks: 0";
            _display = NewText(main.transform, "DisplayText");
            _display.text = "Message: (none)";

            _dialog = new GameObject("DialogPanel");
            _dialog.transform.SetParent(main.transform, false);

            var fieldGo = new GameObject("TmpField", typeof(RectTransform), typeof(Image), typeof(InputField));
            fieldGo.transform.SetParent(_dialog.transform, false);
            var labelGo = new GameObject("Text", typeof(Text));
            labelGo.transform.SetParent(fieldGo.transform, false);
            var label = labelGo.GetComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _field = fieldGo.GetComponent<InputField>();
            _field.textComponent = label;

            _confirm = NewButton(_dialog.transform, "ConfirmBtn");
            _cancel = NewButton(_dialog.transform, "CancelBtn");

            _dialog.SetActive(false);   // builder 惯例：预置隐藏后再挂组件
            _root.AddComponent<UisPlaygroundApp>();
            _root.GetComponent<UisPlaygroundApp>().EnsureWired();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        private static Button NewButton(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(Button));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Button>();
        }

        private static Text NewText(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(Text));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Text>();
        }

        [Test]
        public void Dialog_StartsHidden()
        {
            Assert.IsFalse(_dialog.activeSelf, "对话框应初始隐藏");
        }

        [Test]
        public void Flow_OpenClears_ConfirmShows_AndCloses()
        {
            _field.text = "stale text";

            _open.onClick.Invoke();
            Assert.IsTrue(_dialog.activeSelf, "Open 后对话框可见");
            Assert.AreEqual("", _field.text, "打开时输入框应清空");

            _field.text = "hello world";
            _confirm.onClick.Invoke();
            Assert.IsFalse(_dialog.activeSelf, "Confirm 后关闭");
            Assert.AreEqual("Message: hello world", _display.text, "输入内容显示到背景面板");
        }

        [Test]
        public void Flow_Cancel_ClosesWithoutDisplay()
        {
            _open.onClick.Invoke();
            _field.text = "draft";
            _cancel.onClick.Invoke();

            Assert.IsFalse(_dialog.activeSelf, "Cancel 后关闭");
            Assert.AreEqual("Message: (none)", _display.text, "Cancel 不改背景面板文本");
        }

        [Test]
        public void Counter_CountsButtonPresses()
        {
            _open.onClick.Invoke();
            _cancel.onClick.Invoke();
            _open.onClick.Invoke();
            _confirm.onClick.Invoke();

            Assert.AreEqual("Clicks: 4", _counter.text);
        }
    }
}
#endif
