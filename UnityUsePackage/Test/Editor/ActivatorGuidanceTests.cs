#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-6（run3g S4）：Activator.CreateInstance 被沙箱拒绝的报错曾只带文件读/进程类
    /// 指引——与"造实例"的意图完全无关。现在两层守卫（SafetyChecker 静态层先拦、
    /// RuntimeTypeGuard 兜底）都点名正路：new 表达式（嵌套/泛型类型可解析）+
    /// [SerializeReference] 槽走 PropUtils。反馈原文建议的 ManagedReference 绕行
    /// 路径也保留在指引中，但最短正路（new）排在最前。
    /// </summary>
    [TestFixture]
    public class ActivatorGuidanceTests
    {
        private readonly TestHelper _testHelper = new();

        [Test]
        public void ActivatorCreateInstance_RejectionPointsToNew()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var t = findType(\"UnityEngine.Vector3\");\n" +
                    "var inst = System.Activator.CreateInstance(t);\n" +
                    "return inst;"));
            StringAssert.Contains("System.Activator", ex.Message);
            StringAssert.Contains("new", ex.Message); // 两层措辞都有 new 指路
            StringAssert.Contains("SerializeReference", ex.Message);
            StringAssert.Contains("SerializeReference", ex.Message);
        }

        [Test]
        public void NewExpression_ForSameType_Works()
        {
            // 指引指向的路必须真的通：new 嵌套类型 + 泛型（拒绝理由若指向死路则比无指引更糟）
            var go = _testHelper.ExecuteScript(
                "var v = new UnityEngine.Vector3(1f, 2f, 3f);\n" +
                "var l = new System.Collections.Generic.List<int>();\n" +
                "l.Add(5);\n" +
                "return \"\" + v.x + l[0];");
            Assert.AreEqual("15", go);
        }
    }
}
#endif
