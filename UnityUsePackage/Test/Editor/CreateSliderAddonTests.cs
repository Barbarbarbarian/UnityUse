#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;
using Object = UnityEngine.Object;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// Addons/create_slider.ucmd 的外观回归（NU-149）。
    ///
    /// 插件用官方 DefaultControls 建好控件后只改根节点的 width × height，子节点按 Unity 默认锚点跟随：
    /// 轨道 / 填充条占高度的 25%–75%，手柄 20 宽、竖向被拉到控件高度。height 不是默认的 20 时，
    /// 手柄被拉成椭圆；轨道矮于 10 时，内置精灵（九宫格边框 5）的上下边框装不下，
    /// Image.GetAdjustedBorders 只压上下两边，圆头成了扁椭圆。这里按 Image 自己的算法核对边框是否装得下。
    /// </summary>
    [TestFixture]
    public class CreateSliderAddonTests
    {
        private const string SliderName = "SliderAddonTestSlider";

        private GameObject _canvas = null!;
        private Transform _host = null!;
        private bool _hadEventSystem;

        [SetUp]
        public void SetUp()
        {
            // 自己的 Canvas 和父物体，插件的 parent_path 指到这里：不会往用户已打开场景的 Canvas 里加东西
            _canvas = new GameObject("SliderAddonTestCanvas", typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _host = new GameObject("Host", typeof(RectTransform)).transform;
            _host.SetParent(_canvas.transform, false);
            _hadEventSystem = Object.FindObjectOfType<EventSystem>() != null;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_canvas);
            // 插件在没有 EventSystem 时会补建一个（落在当前激活的测试场景里）：测试前没有的，测试后也不留
            if (!_hadEventSystem)
            {
                var created = Object.FindObjectOfType<EventSystem>();
                if (created != null) Object.DestroyImmediate(created.gameObject);
            }
        }

        [TestCase(8f)]
        [TestCase(12f)]
        [TestCase(16f)]
        [TestCase(20f)]
        [TestCase(40f)]
        public void AnyHeight_KnobStaysRoundAndTrackBordersFit(float height)
        {
            var slider = Run(height).GetComponent<Slider>();
            Assert.AreEqual(height, ((RectTransform)slider.transform).rect.height, 0.01f, "控件高度按参数");

            // 编辑态产物里，填充条和滑块的位置要和 value 一致：UCMD 的属性赋值直写 m_Value、不跑 setter，
            // 用 sld.value = v 赋值的话锚点会停在 0，直到进 Play 模式才纠正
            Assert.AreEqual(0.3f, slider.fillRect.anchorMax.x, 1e-4f, "填充条右端应落在 value 处");
            Assert.AreEqual(0.3f, slider.handleRect.anchorMin.x, 1e-4f, "滑块应落在 value 处");
            Assert.AreEqual(0.3f, slider.value, 1e-4f, "取值");

            var knob = slider.handleRect.GetComponent<Image>();
            Assert.IsTrue(knob.preserveAspect, "手柄必须保持宽高比，否则圆形精灵被拉成 20×height 的椭圆");

            foreach (var img in new[] { Part(slider, "Background").GetComponent<Image>(), slider.fillRect.GetComponent<Image>() })
            {
                Assert.AreEqual(Image.Type.Sliced, img.type, img.name);
                // 与 Image.GenerateSlicedSprite 同一个换算：边框换成画布单位后必须装得下矩形
                float pixelsPerUnit = img.pixelsPerUnit * img.pixelsPerUnitMultiplier;
                Vector4 border = img.sprite.border / pixelsPerUnit;
                Rect rect = img.rectTransform.rect;
                Assert.LessOrEqual(border.x + border.z, rect.width + 0.01f, img.name + "：左右边框之和超过宽度");
                Assert.LessOrEqual(border.y + border.w, rect.height + 0.01f, img.name + "：上下边框之和超过高度，圆头被压扁");
            }
        }

        [Test]
        public void DefaultHeight_IsWhatUnitysOwnFactoryMakes()
        {
            // height = 20 是 Unity 自己的尺寸，这条路径上修正不该改变任何几何：与直接调用官方工厂的产物逐项比对
            var mine = Run(20f).GetComponent<Slider>();
            var referenceGo = DefaultControls.CreateSlider(Resources());
            try
            {
                var theirs = referenceGo.GetComponent<Slider>();
                ((RectTransform)referenceGo.transform).sizeDelta = new Vector2(240f, 20f);
                theirs.value = mine.value;
                foreach (var part in new[] { "Background", "Fill", "Handle" })
                {
                    var a = Part(mine, part);
                    var b = Part(theirs, part);
                    Assert.AreEqual(b.rect.size, a.rect.size, part + " 的尺寸应与官方产物一致");
                    var mineImage = a.GetComponent<Image>();
                    Assert.AreEqual(b.GetComponent<Image>().sprite, mineImage.sprite, part + " 的精灵应与官方产物一致");
                    Assert.AreEqual(1f, mineImage.pixelsPerUnitMultiplier, 1e-6f, part + "：默认高度下不缩放边框");
                }
                Assert.AreEqual(new Vector2(20f, 20f), Part(mine, "Handle").rect.size, "默认高度下手柄是 20×20，保持宽高比不改变外观");
            }
            finally
            {
                Object.DestroyImmediate(referenceGo);
            }
        }

        private static RectTransform Part(Slider slider, string part)
        {
            switch (part)
            {
                case "Fill": return slider.fillRect;
                case "Handle": return slider.handleRect;
                default: return (RectTransform)slider.transform.Find("Background");
            }
        }

        private static DefaultControls.Resources Resources()
        {
            return new DefaultControls.Resources
            {
                standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
                background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
                knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
            };
        }

        private GameObject Run(float height)
        {
            var result = ScriptRunner.DoFile(ResolveAddonPath(), new Dictionary<string, object>
            {
                { "name", SliderName },
                { "parent_path", "SliderAddonTestCanvas/Host" },
                { "width", 240f },
                { "height", height },
                { "value", 0.3f },
            });
            Assert.IsTrue(result.success, "create_slider 执行失败：" + Describe(result));
            var slider = _host.Find(SliderName);
            Assert.That(slider, Is.Not.Null, "插件没有在 parent_path 指定的父物体下建出 Slider");
            return slider!.gameObject;
        }

        private static string ResolveAddonPath()
        {
            // 包目录名随宿主工程而异（com.cybermaestro.unityuse / unity_use_package …）：用包里一个已知的脚本资产反查包根目录，不写死
            const string tail = "/Runtime/ScriptExecutor/ScriptRunner.cs";
            foreach (var guid in AssetDatabase.FindAssets("ScriptRunner t:MonoScript"))
            {
                var script = AssetDatabase.GUIDToAssetPath(guid);
                if (!script.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) continue;
                var addon = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                    script.Substring(0, script.Length - tail.Length) + "/Addons/create_slider.ucmd"));
                if (File.Exists(addon)) return addon;
            }
            Assert.Inconclusive("找不到包里的 Addons/create_slider.ucmd");
            return string.Empty;
        }

        private static string Describe(ScriptResult result)
        {
            if (result.success) return "ok";
            var error = result.error;
            return error == null ? "failed without error info" : $"L{error.line}C{error.column}: {error.message}";
        }
    }
}
#endif
