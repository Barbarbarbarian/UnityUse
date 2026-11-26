#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// NU-95 探针类型：三个互不相同的 MonoBehaviour，保证所查类型在测试场景里只有本测试创建的实例
    /// （测试程序集之外不会有这些类型）。Editor 测试程序集引用本程序集，共用同一组类型。
    /// </summary>
    public class Nu95HiddenProbe : MonoBehaviour { }
    public class Nu95PlainProbe : MonoBehaviour { }
    public class Nu95AbsentProbe : MonoBehaviour { }

    /// <summary>
    /// FindObjectsOfType / FindObjectOfType 空结果的 DontSave 核实提示（NU-95）。背景（NU-91）：
    /// Unity 的 FindObjectsOfType 不返回带 HideFlags.DontSave 的对象（文档行为，C# 同），MolecularViewer
    /// 的程序化分子对象整批带该标志，agent 把空集读成"UCMD 不可靠"并误报产品缺陷。
    /// 锁定：四种调用形态都挂提示、无实例/非空结果不挂、每类型每脚本只核实一次、
    /// 仅组件自身带标志的实例同样计入（排除按实例自身 hideFlags 判定）。
    /// </summary>
    [TestFixture]
    public class FindObjectsDontSaveHintTests
    {
        private const string Hidden = "UnityUse.Test.Nu95HiddenProbe";
        private const string Plain = "UnityUse.Test.Nu95PlainProbe";
        private const string Absent = "UnityUse.Test.Nu95AbsentProbe";
        private const string HintCode = "FINDOBJECTS_DONTSAVE_HIDDEN";

        private readonly List<GameObject> _created = new();

        [SetUp]
        public void SetUp()
        {
            // 形态同 MolecularViewer：在 GameObject 上设 DontSave（会传播到它的全部组件）
            var goFlagged = new GameObject("Nu95_GoFlagged") { hideFlags = HideFlags.DontSave };
            goFlagged.AddComponent<Nu95HiddenProbe>();
            // 对照形态：只有组件自身带 DontSave，GameObject 不带
            var compOnly = new GameObject("Nu95_CompOnly");
            compOnly.AddComponent<Nu95HiddenProbe>().hideFlags = HideFlags.DontSave;
            var plain = new GameObject("Nu95_Plain");
            plain.AddComponent<Nu95PlainProbe>();
            _created.Add(goFlagged);
            _created.Add(compOnly);
            _created.Add(plain);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
            {
                if (go != null) Object.DestroyImmediate(go);
            }
            _created.Clear();
        }

        private List<LlmHint> Run(string code)
        {
            var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(code);
            Assert.IsEmpty(errors, "parse must be clean");
            var executor = new Executor();
            var result = executor.Execute(program!);
            Assert.IsTrue(result.success, "script must succeed: " + (result.error?.message ?? ""));
            return executor.LastContext!.RuntimeHints;
        }

        private LlmHint? SingleHint(string code)
        {
            var hints = Run(code).Where(h => h.code == HintCode).ToList();
            Assert.AreEqual(1, hints.Count, "exactly one DontSave hint expected");
            return hints[0];
        }

        [Test]
        public void TypeOverload_EmptyBecauseDontSave_HintCountsHiddenSceneInstances()
        {
            var hint = SingleHint($"var all = Object.FindObjectsOfType(typeof({Hidden}), true); return all.Length;");

            StringAssert.Contains("Object.FindObjectsOfType returned an empty array", hint!.message);
            StringAssert.Contains("HideFlags.DontSave", hint.message);
            StringAssert.Contains(Hidden, hint.message);
            StringAssert.Contains("2 instances of it exist", hint.message, "GameObject 带标志的与仅组件带标志的都应计入");
            StringAssert.Contains("in loaded scene(s)", hint.message);
            StringAssert.Contains("same call in C# returns the same result", hint.message,
                "要点明这不是 UCMD 的行为差异");
            StringAssert.Contains("find_objects", hint.suggestion ?? "");
            StringAssert.Contains($"Resources.FindObjectsOfTypeAll(typeof({Hidden}))", hint.suggestion ?? "");
        }

        [Test]
        public void GenericOverload_Empty_Hint()
        {
            var hint = SingleHint($"return Object.FindObjectsOfType<{Hidden}>(true).Length;");
            StringAssert.Contains("Object.FindObjectsOfType returned an empty array", hint!.message);
            StringAssert.Contains(Hidden, hint.message, "泛型形式从 MethodInfo 取 T");
        }

        [Test]
        public void BareCall_GlobalFallback_Empty_Hint()
        {
            // 不带 Object. 前缀走全局回退路径——此前该路径不带 ExecutionContext，运行期 hint 挂不上
            var hint = SingleHint($"return FindObjectsOfType(typeof({Hidden}), true).Length;");
            StringAssert.Contains("Object.FindObjectsOfType returned an empty array", hint!.message);
        }

        [Test]
        public void FindObjectOfType_NullBecauseDontSave_Hint()
        {
            var hint = SingleHint($"return Object.FindObjectOfType(typeof({Hidden}), true) == null;");
            StringAssert.Contains("Object.FindObjectOfType returned null", hint!.message);
        }

        [Test]
        public void FindObjectOfType_Generic_Null_Hint()
        {
            var hint = SingleHint($"return Object.FindObjectOfType<{Hidden}>() == null;");
            StringAssert.Contains("Object.FindObjectOfType returned null", hint!.message);
            StringAssert.Contains(Hidden, hint.message, "返回 null 时无法从结果取类型——必须从 MethodInfo 取 T");
        }

        [Test]
        public void NoInstances_EmptyResult_NoHint()
        {
            var hints = Run($"return Object.FindObjectsOfType(typeof({Absent}), true).Length;");
            Assert.IsFalse(hints.Any(h => h.code == HintCode), "场景里确实没有：空结果是实话，不挂提示");
        }

        [Test]
        public void NonEmptyResult_NoHint()
        {
            var hints = Run($"return Object.FindObjectsOfType(typeof({Plain}), true).Length;");
            Assert.IsFalse(hints.Any(h => h.code == HintCode), "结果非空不触发核实");
        }

        [Test]
        public void SameTypeQueriedRepeatedly_HintOnce()
        {
            var hints = Run(
                $"var a = Object.FindObjectsOfType(typeof({Hidden}), true);\n" +
                $"var b = Object.FindObjectsOfType<{Hidden}>(true);\n" +
                $"var c = FindObjectOfType(typeof({Hidden}), true);\n" +
                "return a.Length + b.Length + (c == null ? 1 : 0);");

            Assert.AreEqual(1, hints.Count(h => h.code == HintCode), "同类型反复调用只核实/提示一次（检测有成本）");
        }

        [Test]
        public void NonComponentType_IsNotProbed()
        {
            // 非组件/非 GameObject 类型（如资源类型）不属"找场景对象"的意图，不触发核实
            var hints = Run("return Object.FindObjectsOfType(typeof(UnityEngine.Texture2D), true).Length;");
            Assert.IsFalse(hints.Any(h => h.code == HintCode));
        }
    }
}
