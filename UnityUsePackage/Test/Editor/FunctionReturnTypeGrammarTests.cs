#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-13（run3h-CLI S3）：函数返回类型位此前只收单 token（裸短名/builtin/void）——
    /// 点分（UnityEngine.Vector3 GetPos()）与泛型（List&lt;int&gt; GetL()）都解析失败。
    /// 根因有两层：returnType 规则本身 + 语句门卫 IsFunctionDeclarationAhead 的三点式
    /// 前瞻。两处都改为 parameterTypeName 全形态（点分/泛型/嵌套组合）。
    /// 兼锁 NU-10 残留：非数组类型的 = {...} 报错建议不再产出 List&lt;int&gt;[]（List 数组）
    /// 怪胎，泛型形态指向集合初始化器（C# CS0622 同判非法）。
    /// </summary>
    [TestFixture]
    public class FunctionReturnTypeGrammarTests
    {
        private readonly TestHelper _testHelper = new();

        [Test]
        public void DottedReturnType_ParsesAndExecutes()
        {
            var result = _testHelper.ExecuteScript(
                "UnityEngine.Vector3 GetPos() { return new UnityEngine.Vector3(1f, 2f, 3f); }\n" +
                "var p = GetPos();\n" +
                "return \"\" + p.x + p.y;");
            Assert.AreEqual("12", result);
        }

        [Test]
        public void GenericReturnType_ParsesAndExecutes()
        {
            var result = _testHelper.ExecuteScript(
                "System.Collections.Generic.List<int> GetL() {\n" +
                "  var l = new System.Collections.Generic.List<int>();\n" +
                "  l.Add(7);\n" +
                "  return l;\n" +
                "}\n" +
                "var xs = GetL();\n" +
                "return \"\" + xs.Count + xs[0];");
            Assert.AreEqual("17", result);
        }

        [Test]
        public void FunctionPrefixedDottedReturnType_ParsesAndExecutes()
        {
            var result = _testHelper.ExecuteScript(
                "function UnityEngine.Vector3 GetP2() { return new UnityEngine.Vector3(4f, 5f, 6f); }\n" +
                "var q = GetP2();\n" +
                "return \"\" + q.z;");
            Assert.AreEqual("6", result);
        }

        [Test]
        public void BareReturnType_StillParses()
        {
            // 既有形态零回归：裸短名 / builtin / void / 无类型 function
            var result = _testHelper.ExecuteScript(
                "Vector3 GetBare() { return new Vector3(7f, 8f, 9f); }\n" +
                "int GetN() { return 3; }\n" +
                "function NoType() { return 5; }\n" +
                "return \"\" + GetBare().x + GetN() + NoType();");
            Assert.AreEqual("735", result);
        }

        [Test]
        public void ShorthandOnGenericType_AdvicePointsAtCollectionInitializer()
        {
            // NU-10 残留：List<int> x = {1,2} 与 C# 一致地拒绝（CS0622），但建议曾是
            // 机械拼接的 'List<int>[]'（List 数组）怪胎——现在泛型形态指向集合初始化器
            var (_, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
                "List<int> x = { 1, 2 };");
            Assert.IsTrue(errors.Count > 0, "泛型类型 + 数组初始化器必须保持拒绝（C# 同判）");
            var joined = string.Join("\n", errors);
            StringAssert.Contains("collection initializer", joined);
            StringAssert.DoesNotContain("List<int>[] x", joined,
                "不得再建议 List<int>[]（List 数组）怪胎形态");
        }
    }
}
#endif
