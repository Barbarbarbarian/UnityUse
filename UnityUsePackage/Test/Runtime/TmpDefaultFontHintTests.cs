using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
    /// <summary>
    /// NU-151：AddComponent 创建 TMP 组件时的默认字体披露（ADDCOMPONENT_TMP_DEFAULT_FONT）。
    /// 组件拿到的是 TMP 包内无空格 LiberationSansSDF 变体，不是工程 TMP Essentials 的
    /// "LiberationSans SDF" 资产——两变体并存时按名找会歧义，验收比对才暴露。按组件类型
    /// 每脚本提示一次（批量建 N 个同型组件只提示一次）。类型经运行期程序集扫描解析，
    /// 测试程序集无需引用 TMPro（AbstractLookupHintTests 同款边界）。
    /// 注意：headless runner 只反射无参 [Test]。
    /// </summary>
    [TestFixture]
    public class TmpDefaultFontHintTests
    {
        private const string Code = "ADDCOMPONENT_TMP_DEFAULT_FONT";

        /// <summary>HeadlessTestProject 未装 TMP——无 TMP 的宿主 self-skip（Ignore 计数），
        /// 装了 TMP 的宿主（BioMed 等狗食工程）照常验证。</summary>
        private static void RequireTmp()
        {
            if (!System.AppDomain.CurrentDomain.GetAssemblies()
                    .Any(a => a.GetName().Name == "Unity.TextMeshPro"))
                Assert.Ignore("TMPro not imported in this host project — the hint needs real TMP types");
        }

        private static List<LlmHint> Run(string script)
        {
            var (program, parseErrors) = AntlrDriver.Parse(script);
            Assert.AreEqual(0, parseErrors.Count, parseErrors.Count > 0 ? $"parse error: {parseErrors[0]}" : "parse failed");
            var executor = new Executor();
            var result = executor.Execute(program);
            Assert.IsTrue(result.success, result.error?.message);
            return executor.LastContext.RuntimeHints.Where(h => h.code == Code).ToList();
        }

        [Test]
        public void AddComponent_TmpUgui_DisclosesDefaultFont()
        {
            RequireTmp();
            var hints = Run(
                "using TMPro;\n" +
                "var go = new GameObject(\"nu151_ugui\");\n" +
                "go.AddComponent<TextMeshProUGUI>();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return true;");

            Assert.AreEqual(1, hints.Count, "TMP 组件创建必须披露默认字体来源");
            StringAssert.Contains("LiberationSansSDF", hints[0].message);
            StringAssert.Contains("LiberationSans SDF", hints[0].message, "带空格的 Essentials 资产名必须点名");
        }

        [Test]
        public void AddComponent_TmpUgui_Twice_HintOncePerTypePerScript()
        {
            RequireTmp();
            var hints = Run(
                "using TMPro;\n" +
                "var go = new GameObject(\"nu151_dup\");\n" +
                "go.AddComponent<TextMeshProUGUI>();\n" +
                "var go2 = new GameObject(\"nu151_dup2\");\n" +
                "go2.AddComponent<TextMeshProUGUI>();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "UnityEngine.Object.DestroyImmediate(go2);\n" +
                "return true;");

            Assert.AreEqual(1, hints.Count, "按组件类型每脚本一次——两个对象两个实例也不刷屏");
        }

        [Test]
        public void AddComponent_NonTmp_Silent()
        {
            var hints = Run(
                "var go = new GameObject(\"nu151_plain\");\n" +
                "go.AddComponent<Rigidbody>();\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return true;");

            Assert.AreEqual(0, hints.Count, "非 TMP 组件不挂默认字体提示");
        }
    }
}
