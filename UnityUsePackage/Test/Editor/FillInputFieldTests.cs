#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityUse.Runtime.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// InputCommands.FillInputField 测试（legacy UnityEngine.UI.InputField）。
    ///
    /// TMP_InputField 与 legacy 走完全相同的反射机制（类型探测 + text 属性 + UnityEvent 成员），
    /// 但 TMP 在编辑模式/无 TMP Settings 的环境下创建组件不稳定（默认字体资产等），
    /// 不在自动化里构造——TMP 路径由狗食流程覆盖。事件语义依据：两类输入框的 text setter
    /// 均触发 onValueChanged（SetTextWithoutNotify 的存在即显式退出口）；onEndEdit/onSubmit
    /// 不随赋值触发，submit=true 补发。
    /// </summary>
    [TestFixture]
    public class FillInputFieldTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _fieldGo = null!;
        private InputField _field = null!;

        [SetUp]
        public void SetUp()
        {
            _canvasGo = new GameObject("FillCanvas", typeof(Canvas));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            _fieldGo = new GameObject("TestField", typeof(RectTransform), typeof(Image), typeof(InputField));
            _fieldGo.transform.SetParent(_canvasGo.transform, false);

            // InputField 需要文本子物体（m_TextComponent）；用内置字体避免环境差异
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(_fieldGo.transform, false);
            var label = textGo.GetComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.raycastTarget = false;

            _field = _fieldGo.GetComponent<InputField>();
            _field.textComponent = label;

            _canvasGo.hideFlags = HideFlags.HideAndDontSave;
            _fieldGo.hideFlags = HideFlags.HideAndDontSave;
            textGo.hideFlags = HideFlags.HideAndDontSave;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_fieldGo); // 连带 Text 子物体
            Object.DestroyImmediate(_canvasGo);
        }

        private static string Params(string inner) => "{" + inner + "}";

        [Test]
        public void Fill_Legacy_SetsValue_AndFiresOnValueChanged()
        {
            var changedCount = 0;
            string? lastArg = null;
            _field.onValueChanged.AddListener(v => { changedCount++; lastArg = v; });

            var result = InputCommands.FillInputField(Params("\"path\":\"FillCanvas/TestField\",\"value\":\"hello world\""));

            Assert.IsTrue(result.success, result.error);
            Assert.AreEqual("legacy", result.field_type);
            Assert.IsTrue(result.value_changed);
            Assert.AreEqual(string.Empty, result.previous_value, "新建 InputField 初始应为空串");
            Assert.AreEqual("hello world", _field.text, "实际写入字段");
            Assert.AreEqual(1, changedCount, "onValueChanged 应被 setter 触发一次");
            Assert.AreEqual("hello world", lastArg);
            CollectionAssert.Contains(result.events_fired, "onValueChanged");
        }

        [Test]
        public void Fill_Submit_FiresOnEndEdit()
        {
            var endEditCount = 0;
            _field.onEndEdit.AddListener(_ => endEditCount++);

            var result = InputCommands.FillInputField(
                Params("\"path\":\"FillCanvas/TestField\",\"value\":\"abc\",\"submit\":true"));

            Assert.IsTrue(result.success, result.error);
            Assert.AreEqual("abc", _field.text);
            Assert.AreEqual(1, endEditCount, "submit=true 应补发 onEndEdit");
            CollectionAssert.Contains(result.events_fired, "onEndEdit");
        }

        [Test]
        public void Fill_SubmitFalse_DoesNotFireOnEndEdit()
        {
            var endEditCount = 0;
            _field.onEndEdit.AddListener(_ => endEditCount++);

            var result = InputCommands.FillInputField(Params("\"path\":\"FillCanvas/TestField\",\"value\":\"abc\""));

            Assert.IsTrue(result.success, result.error);
            Assert.AreEqual(0, endEditCount, "默认不补发 onEndEdit（游戏在 end-edit 提交值时需显式 submit）");
            CollectionAssert.DoesNotContain(result.events_fired, "onEndEdit");
        }

        [Test]
        public void Fill_SameValue_NoChange_NoEvents()
        {
            _field.text = "stable";
            var changedCount = 0;
            _field.onValueChanged.AddListener(_ => changedCount++);

            var result = InputCommands.FillInputField(Params("\"path\":\"FillCanvas/TestField\",\"value\":\"stable\""));

            Assert.IsTrue(result.success, result.error);
            Assert.IsFalse(result.value_changed, "相同值不应报告变更");
            Assert.AreEqual("stable", _field.text);
            Assert.AreEqual(0, changedCount, "相同值不应触发 onValueChanged");
            Assert.IsEmpty(result.events_fired);
            StringAssert.Contains("unchanged", result.note ?? "");
        }

        [Test]
        public void Fill_TargetHasNoInputField_ReturnsError()
        {
            var plainGo = new GameObject("NotAField");
            plainGo.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var result = InputCommands.FillInputField(Params("\"path\":\"NotAField\",\"value\":\"x\""));

                Assert.IsFalse(result.success);
                StringAssert.Contains("no TMP_InputField or InputField", result.error);
            }
            finally
            {
                Object.DestroyImmediate(plainGo);
            }
        }

        [Test]
        public void Fill_MissingValue_ReturnsError()
        {
            var result = InputCommands.FillInputField(Params("\"path\":\"FillCanvas/TestField\""));
            Assert.IsFalse(result.success);
            StringAssert.Contains("value is required", result.error);
        }

        [Test]
        public void Fill_TmpTypeAvailable_IsDetectable()
        {
            // 类型探测冒烟：TMP 存在时 Type.GetType 可解析（fill 的 tmp 分支前提）。
            // 不构造 TMP 组件（编辑模式创建不稳），完整 tmp 路径由狗食流程覆盖。
            var tmpType = System.Type.GetType("TMPro.TMP_InputField, Unity.TextMeshPro");
            if (tmpType == null)
                Assert.Ignore("TextMeshPro not present in host project; tmp detection untestable here");

            Assert.IsNotNull(tmpType, "TMP 存在时应能反射解析 Unity.TextMeshPro 程序集");
        }
    }
}
#endif
