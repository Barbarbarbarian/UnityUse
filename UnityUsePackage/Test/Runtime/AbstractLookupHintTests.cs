using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
    /// <summary>
    /// NU-124：GetComponent 家族以抽象基类为类型实参时的空结果披露。查找匹配派生组件——
    /// 命中时绝不提示（原静态预扫 TMP_TEXT 无条件声称 returns null，与事实相反，已删除）；
    /// 只有结果为 null / 空数组才追加 ABSTRACT_LOOKUP_EMPTY，按（方法、类型、目标）每脚本一次。
    /// 夹具用本文件定义的一对抽象/具体组件，不依赖 TMP 或 UGUI 包（注意 UnityEngine.Renderer
    /// 在 2022.3 里不是抽象类，当不了夹具）。
    /// 注意：headless runner 只反射无参 [Test]，[TestCase] 参数化用例会被静默丢弃，所以逐条内联。
    /// </summary>
    [TestFixture]
    public class AbstractLookupHintTests
    {
        private const string Code = "ABSTRACT_LOOKUP_EMPTY";

        /// <summary>脚本头：夹具类型在测试程序集里，脚本按 using 解析。</summary>
        private const string Head = "using UnityUse.Test;\n";

        private static List<LlmHint> Run(string script)
        {
            var (program, parseErrors) = AntlrDriver.Parse(Head + script);
            Assert.AreEqual(0, parseErrors.Count, parseErrors.Count > 0 ? $"parse error: {parseErrors[0]}" : "parse failed");
            var executor = new Executor();
            var result = executor.Execute(program);
            Assert.IsTrue(result.success, result.error?.message);
            var returned = result.result?.return_value;
            Assert.IsTrue(returned is bool b && b, "脚本自带的断言必须成立，否则下面的提示断言没有意义（返回值：{0}）", returned);
            return executor.LastContext.RuntimeHints.Where(h => h.code == Code).ToList();
        }

        [Test]
        public void Abstract_GetComponent_MissOnBareObject_IsDisclosed()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_bare\");\n" +
                "var r = go.GetComponent<Nu124AbstractProbe>();\n" +
                "var isNull = r == null;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return isNull;");

            Assert.AreEqual(1, hints.Count, "抽象基类落空必须留痕");
            StringAssert.Contains("GetComponent<Nu124AbstractProbe>() found nothing on 'nu124_bare'", hints[0].message);
            StringAssert.Contains("matches its derived components", hints[0].message);
        }

        [Test]
        public void Abstract_GetComponent_HitOnDerivedComponent_IsSilent()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_hit\");\n" +
                "go.AddComponent<Nu124ConcreteProbe>();\n" +
                "var r = go.GetComponent<Nu124AbstractProbe>();\n" +
                "var hit = r != null && r.GetType().Name == \"Nu124ConcreteProbe\";\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return hit;");

            Assert.AreEqual(0, hints.Count, "抽象基类命中派生组件是正常用法——提示它就是与事实相反");
        }

        [Test]
        public void Concrete_GetComponent_Miss_IsSilent()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_plain\");\n" +
                "var f = go.GetComponent<Nu124ConcreteProbe>();\n" +
                "var isNull = f == null;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return isNull;");

            Assert.AreEqual(0, hints.Count, "非抽象类型落空只是普通的没找到，不归这条提示管");
        }

        [Test]
        public void Abstract_GetComponents_EmptyArray_IsDisclosed()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_all\");\n" +
                "var all = go.GetComponents<Nu124AbstractProbe>();\n" +
                "var none = all.Length == 0;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return none;");

            Assert.AreEqual(1, hints.Count);
            StringAssert.Contains("GetComponents<Nu124AbstractProbe>() found nothing on 'nu124_all'", hints[0].message);
        }

        [Test]
        public void Repeated_Miss_SameTarget_IsDisclosedOnce()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_loop\");\n" +
                "Nu124AbstractProbe r = null;\n" +
                "var sawNull = true;\n" +
                "for (var i = 0; i < 3; i++) {\n" +
                "    r = go.GetComponent<Nu124AbstractProbe>();\n" +
                "    sawNull = sawNull && r == null;\n" +
                "}\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return sawNull;");

            Assert.AreEqual(1, hints.Count, "遍历里同一目标反复落空只提示一次");
        }

        [Test]
        public void CrossMethod_Miss_SameTargetAndType_IsDisclosedOnce()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_cross\");\n" +
                "var one = go.GetComponent<Nu124AbstractProbe>();\n" +
                "var all = go.GetComponents<Nu124AbstractProbe>();\n" +
                "var bothEmpty = one == null && all.Length == 0;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return bothEmpty;");

            Assert.AreEqual(1, hints.Count, "同一对象上 GetComponent 与 GetComponents 先后落空是同一件事，只提示一次");
            StringAssert.Contains("GetComponent<Nu124AbstractProbe>()", hints[0].message, "点名的是最先落空的那个方法");
        }

        [Test]
        public void ComponentEntryPoint_TransformGetComponent_Miss_IsDisclosed()
        {
            var hints = Run(
                "var go = new GameObject(\"nu124_comp\");\n" +
                "var r = go.transform.GetComponent<Nu124AbstractProbe>();\n" +
                "var isNull = r == null;\n" +
                "UnityEngine.Object.DestroyImmediate(go);\n" +
                "return isNull;");

            Assert.AreEqual(1, hints.Count, "Component 入口（transform.GetComponent）与 GameObject 入口同一披露");
            StringAssert.Contains("found nothing on 'nu124_comp'", hints[0].message);
        }

        [Test]
        public void Abstract_GetComponentInChildren_HitThroughConcreteChild_IsSilent()
        {
            var hints = Run(
                "var parent = new GameObject(\"nu124_parent\");\n" +
                "var child = new GameObject(\"nu124_child\");\n" +
                "child.AddComponent<Nu124ConcreteProbe>();\n" +
                "child.transform.SetParent(parent.transform, false);\n" +
                "var r = parent.GetComponentInChildren<Nu124AbstractProbe>();\n" +
                "var hit = r != null && r.GetType().Name == \"Nu124ConcreteProbe\";\n" +
                "UnityEngine.Object.DestroyImmediate(parent);\n" +
                "return hit;");

            Assert.AreEqual(0, hints.Count, "SKILL 写明的用法：GetComponentInChildren(抽象基类) 返回子对象上的具体子类");
        }

        [Test]
        public void Abstract_GetComponentInChildren_Miss_IsDisclosed()
        {
            var hints = Run(
                "var parent = new GameObject(\"nu124_parent2\");\n" +
                "var child = new GameObject(\"nu124_child2\");\n" +
                "child.transform.SetParent(parent.transform, false);\n" +
                "var r = parent.GetComponentInChildren<Nu124AbstractProbe>(true);\n" +
                "var isNull = r == null;\n" +
                "UnityEngine.Object.DestroyImmediate(parent);\n" +
                "return isNull;");

            Assert.AreEqual(1, hints.Count);
            StringAssert.Contains("GetComponentInChildren<Nu124AbstractProbe>() found nothing on 'nu124_parent2'", hints[0].message);
        }

        [Test]
        public void Suggestion_NamesBothConcreteTypesForTmp_GenericOtherwise()
        {
            StringAssert.Contains("TextMeshProUGUI (UGUI) and TextMeshPro (world-space 3D)",
                UnityMethodInvoker.AbstractLookupSuggestion("TMPro.TMP_Text"));
            StringAssert.DoesNotContain("TextMeshProUGUI",
                UnityMethodInvoker.AbstractLookupSuggestion("UnityEngine.UI.UIBehaviour"));
            StringAssert.Contains("get_object", UnityMethodInvoker.AbstractLookupSuggestion("UnityEngine.UI.UIBehaviour"));
        }
    }

    /// <summary>NU-124 夹具：抽象基类查找的"家族"。</summary>
    public abstract class Nu124AbstractProbe : MonoBehaviour { }

    /// <summary>NU-124 夹具：上述抽象基类的具体子类。</summary>
    public class Nu124ConcreteProbe : Nu124AbstractProbe { }
}
