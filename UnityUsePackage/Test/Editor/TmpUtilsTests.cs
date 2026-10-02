#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityUse.Runtime;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// TmpUtils 测试。
    ///
    /// 按 FillInputFieldTests 的既定策略：无 TMP Essentials 的环境下 TMP 组件创建不稳定，
    /// 自动化不假设可渲染——TMP 侧路径以 Assume.That(TmpUtils.TmpRenderable) 条件跳过，
    /// 由狗食流程覆盖；legacy 侧全量断言。探测布尔值与工厂路由在两种环境下都可直接断言。
    /// </summary>
    [TestFixture]
    public class TmpUtilsTests
    {
        private GameObject _go;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("TmpUtilsTests_Temp");
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        [Test]
        public void Probe_BooleansAreConsistent()
        {
            // TmpRenderable 为真必须蕴含 TmpAvailable（字体判定以程序集探测为前提）
            if (TmpUtils.TmpRenderable) Assert.IsTrue(TmpUtils.TmpAvailable);
        }

        [Test]
        public void AddLegacyText_CreatesTextWithExplicitSettings()
        {
            var comp = TmpUtils.AddLegacyText(_go, "hello", 22, TextAnchor.UpperRight, Color.red);
            var t = _go.GetComponent<Text>();
            Assert.IsNotNull(t);
            Assert.AreSame(t, comp);
            Assert.AreEqual("hello", t.text);
            Assert.AreEqual(22, t.fontSize);
            Assert.AreEqual(TextAnchor.UpperRight, t.alignment);
            Assert.AreEqual(Color.red, t.color);
            // 显式内置字体：player 上 AddComponent<Text>() 的 font 可能为 null
            Assert.IsNotNull(t.font);
        }

        [Test]
        public void AddText_RoutesByRenderable()
        {
            var comp = TmpUtils.AddText(_go, "routed");
            var expectsTmp = TmpUtils.TmpRenderable;
            var isTmp = comp.GetType().Name == "TextMeshProUGUI";
            Assert.AreEqual(expectsTmp, isTmp,
                "AddText 应按 TmpRenderable 路由：" + (expectsTmp ? "TMP" : "legacy"));
            // 文本内容两种形态都可读
            var textProp = comp.GetType().GetProperty("text");
            Assert.AreEqual("routed", textProp.GetValue(comp));
        }

        [Test]
        public void ReplaceWithTmp_PreservesSettings_WhenRenderable()
        {
            if (!TmpUtils.TmpRenderable) Assert.Ignore("TMP Essentials 不可用（无默认字体资产）——TMP 替换路径由狗食流程覆盖");

            var legacy = (Text)TmpUtils.AddLegacyText(_go, "keep me", 26, TextAnchor.MiddleLeft, Color.green);
            legacy.horizontalOverflow = HorizontalWrapMode.Wrap;
            legacy.resizeTextForBestFit = false;

            var replaced = TmpUtils.ReplaceWithTmp(legacy);

            Assert.IsNull(_go.GetComponent<Text>(), "替换后 legacy Text 应已移除");
            Assert.AreEqual("TextMeshProUGUI", replaced.GetType().Name);
            var type = replaced.GetType();
            Assert.AreEqual("keep me", type.GetProperty("text").GetValue(replaced));
            Assert.AreEqual(26f, type.GetProperty("fontSize").GetValue(replaced));
            Assert.AreEqual(Color.green, type.GetProperty("color").GetValue(replaced));
            // MiddleLeft → 512+1 = 513（行列式映射见 TmpUtils.TmpAlignment）
            Assert.AreEqual(513, (int)type.GetProperty("alignment").GetValue(replaced));
            Assert.AreEqual(true, type.GetProperty("enableWordWrapping").GetValue(replaced));
        }

        [Test]
        public void ReplaceWithTmp_NullThrows()
        {
            Assert.Throws<System.ArgumentNullException>(() => TmpUtils.ReplaceWithTmp(null));
        }

        [Test]
        public void CreateButton_ProducesButtonWithSingleLabel()
        {
            var res = new DefaultControls.Resources
            {
                standard = AssetDatabaseBuiltin("UI/Skin/UISprite.psd"),
                background = AssetDatabaseBuiltin("UI/Skin/Background.psd"),
                inputField = AssetDatabaseBuiltin("UI/Skin/InputFieldBackground.psd"),
                knob = AssetDatabaseBuiltin("UI/Skin/Knob.psd"),
                checkmark = AssetDatabaseBuiltin("UI/Skin/Checkmark.psd"),
                dropdown = AssetDatabaseBuiltin("UI/Skin/DropdownArrow.psd"),
                mask = AssetDatabaseBuiltin("UI/Skin/UIMask.psd")
            };
            var go = TmpUtils.CreateButton(res);
            try
            {
                Assert.IsNotNull(go.GetComponent<Button>());
                Assert.AreEqual(160f, ((RectTransform)go.transform).sizeDelta.x);
                // 恰好一个文本子物体（TMP 工厂 = "Text (TMP)"，legacy 工厂 = "Text (Legacy)"）
                var found = 0;
                Component label = null;
                foreach (Transform ch in go.transform)
                {
                    foreach (Component c in ch.GetComponents<Component>())
                    {
                        var typeName = c.GetType().Name;
                        if (typeName != "Text" && typeName != "TextMeshProUGUI") continue;
                        found++;
                        label = c;
                    }
                }
                Assert.AreEqual(1, found, "按钮应有且仅有一个文本子物体");
                Assert.IsNotNull(label);
                if (TmpUtils.TmpRenderable)
                    Assert.AreEqual("TextMeshProUGUI", label.GetType().Name, "可渲染时应走 TMP 工厂");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static Sprite AssetDatabaseBuiltin(string path)
        {
            return UnityEditor.AssetDatabase.GetBuiltinExtraResource<Sprite>(path);
        }
    }
}
#endif
