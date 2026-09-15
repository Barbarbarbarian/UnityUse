#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// 集合/对象初始化器测试（2026-09 collection-initializer 批次）：
    /// new T(...) { e1, e2 } 逐元素 Add；new Dictionary<K,V> { {k,v} } 二元 Add；
    /// new T { Prop = v } 属性赋值。数组初始化器（new T[] {...} / new[] {...}）不在本批次，见既有用例。
    /// </summary>
    [TestFixture]
    public class ExecutorInitializerTests {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void CollectionInit_List_Int()
        {
            var result = _testHelper.ExecuteScript(
                "var list = new System.Collections.Generic.List<int> { 1, 2, 3 }; return list.Count;");
            Assert.AreEqual(3, result);
            Assert.AreEqual(2, _testHelper.ExecuteScript(
                "var l = new System.Collections.Generic.List<int> { 1, 2, 3 }; return l[1];"));
        }

        [Test]
        public void CollectionInit_HashSet_String()
        {
            var result = _testHelper.ExecuteScript(
                "var set = new System.Collections.Generic.HashSet<string> { \"a\", \"b\" }; return set.Count;");
            Assert.AreEqual(2, result);
            Assert.AreEqual(true, _testHelper.ExecuteScript(
                "var s = new System.Collections.Generic.HashSet<string> { \"a\" }; return s.Contains(\"a\");"));
        }

        [Test]
        public void CollectionInit_Dictionary_Pairs()
        {
            Assert.AreEqual(2, _testHelper.ExecuteScript(
                "var d = new System.Collections.Generic.Dictionary<string, int> { { \"x\", 1 }, { \"y\", 2 } }; return d.Count;"));
            Assert.AreEqual(2, _testHelper.ExecuteScript(
                "var d = new System.Collections.Generic.Dictionary<string, int> { { \"x\", 1 }, { \"y\", 2 } }; return d[\"y\"];"));
        }

        [Test]
        public void CollectionInit_EmptyAndWithCtorArgs()
        {
            Assert.AreEqual(0, _testHelper.ExecuteScript(
                "var e = new System.Collections.Generic.List<int> { }; return e.Count;"));
            // 带构造参数 + 初始化器并存（C# 允许：先走构造器再 Add）
            Assert.AreEqual(3, _testHelper.ExecuteScript(
                "var l = new System.Collections.Generic.List<int>(8) { 7, 8 }; l.Add(9); return l.Count;"));
        }

        [Test]
        public void CollectionInit_ExpressionsAsElements()
        {
            // 元素可以是任意表达式（含变量、算术、索引访问）
            // (1+2) + (1+2+3) = 9
            Assert.AreEqual(9, _testHelper.ExecuteScript(@"
var base2 = new System.Collections.Generic.List<int> { 1, 2 };
var l = new System.Collections.Generic.List<int> { base2[0] + base2[1], 1 + 2 + 3 };
return l[0] + l[1];"));
        }

        [Test]
        public void CollectionInit_NonCollectionType_Rejected()
        {
            // Random 不是 IEnumerable（也无 Add）→ 按规范报清晰错误
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var r = new System.Random { 1, 2 };"));
            StringAssert.Contains("IEnumerable", ex.Message);
        }

        [Test]
        public void ObjectInit_PropertyAssignment()
        {
            // 对象初始化器：属性赋值语义（非 Add）
            Assert.AreEqual(64, _testHelper.ExecuteScript(
                "var sb = new System.Text.StringBuilder { Capacity = 64 }; return sb.Capacity;"));
            Assert.AreEqual("AB", _testHelper.ExecuteScript(
                "var sb = new System.Text.StringBuilder { Capacity = 32 }; sb.Append(\"A\"); sb.Append(\"B\"); return sb.ToString();"));
        }

        [Test]
        public void ObjectInit_MultipleProperties()
        {
            // 属性 + 公共字段混合赋值（PureCsharpClass.PrivateFieldProp 有 setter，PublicField 是字段）
            Assert.AreEqual(true, _testHelper.ExecuteScript(@"
var o = new UnityUse.Test.Dummies.PureCsharpClass { PrivateFieldProp = ""pp"", PublicField = ""ff"" };
return o.PrivateFieldProp == ""pp"" && o.PublicField == ""ff"";"));
        }

        [Test]
        public void ObjectInit_UnknownMember_Throws()
        {
            // 只读属性（StringBuilder.MaxCapacity 无 setter）与不存在成员都要清晰报错
            var ex1 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var sb = new System.Text.StringBuilder { MaxCapacity = 128 };"));
            StringAssert.Contains("MaxCapacity", ex1.Message);
            var ex2 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "var sb = new System.Text.StringBuilder { Nope = 1 };"));
            StringAssert.Contains("Nope", ex2.Message);
        }

        [Test]
        public void Initializer_MixingElements_ParseError()
        {
            // C# 不允许集合元素与属性赋值混用——解析期报错（负例语料 n_col_init_mixed 同源）
            Assert.Throws<NUnit.Framework.AssertionException>(() => _testHelper.ExecuteScript(
                "var bad = new System.Collections.Generic.List<int> { 1, Capacity = 2 };"));
        }

        [Test]
        public void Initializer_ArrayForms_Unchanged()
        {
            // 回归基线：数组初始化器行为不变
            Assert.AreEqual(2, _testHelper.ExecuteScript("var a = new string[] { \"Assets\", \"B\" }; return a.Length;"));
            Assert.AreEqual(3, _testHelper.ExecuteScript("var a = new[] { 1, 2, 3 }; return a.Length;"));
            Assert.AreEqual(2, _testHelper.ExecuteScript(
                "var a = new UnityEngine.Vector3[] { UnityEngine.Vector3.zero, UnityEngine.Vector3.one }; return a.Length;"));
        }
    }
}
