using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// LINQ 扩展方法测试
    /// 测试通过 using System.Linq 后可用的扩展方法
    /// </summary>
    [TestFixture]
    public class ExecutorLinqTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Count / Any

        [Test]
        public void Executor_Linq_Count()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
list.Count();
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Linq_Any_True()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
list.Any();
");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Linq_Any_False()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { };
list.Any();
");
            Assert.AreEqual(false, result);
        }

        #endregion

        #region First / Last / ElementAt

        [Test]
        public void Executor_Linq_First()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 10, 20, 30 };
list.First();
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_Linq_Last()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 10, 20, 30 };
list.Last();
");
            Assert.AreEqual(30, result);
        }

        [Test]
        public void Executor_Linq_FirstOrDefault_WithElements()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 10, 20, 30 };
list.FirstOrDefault();
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_Linq_FirstOrDefault_Empty()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { };
list.FirstOrDefault();
");
            Assert.IsNull(result);
        }

        [Test]
        public void Executor_Linq_LastOrDefault_WithElements()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 10, 20, 30 };
list.LastOrDefault();
");
            Assert.AreEqual(30, result);
        }

        [Test]
        public void Executor_Linq_ElementAt()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 10, 20, 30 };
list.ElementAt(1);
");
            Assert.AreEqual(20, result);
        }

        #endregion

        #region Reverse / ToArray / ToList

        [Test]
        public void Executor_Linq_Reverse()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
var reversed = list.Reverse();
reversed.First();
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Linq_Reverse_Last()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
list.Reverse().Last();
");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Executor_Linq_ToArray()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
var arr = list.ToArray();
arr.Length;
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Linq_ToList()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
var copy = list.ToList();
copy.Count;
");
            Assert.AreEqual(3, result);
        }

        #endregion

        #region Contains / Concat

        [Test]
        public void Executor_Linq_Contains()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
list.Contains(2);
");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Linq_Contains_NotFound()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3 };
list.Contains(99);
");
            Assert.AreEqual(false, result);
        }

        [Test]
        public void Executor_Linq_Concat()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var a = new[] { 1, 2 };
var b = new[] { 3, 4 };
var combined = a.Concat(b);
combined.Count();
");
            Assert.AreEqual(4, result);
        }

        #endregion

        #region Chaining

        [Test]
        public void Executor_Linq_Chained_Reverse_Count()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var list = new[] { 1, 2, 3, 4, 5 };
list.Reverse().Count();
");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_Linq_Concat_First()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var a = new[] { 10, 20 };
var b = new[] { 30, 40 };
a.Concat(b).First();
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_Linq_Concat_Last()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var a = new[] { 10, 20 };
var b = new[] { 30, 40 };
a.Concat(b).Last();
");
            Assert.AreEqual(40, result);
        }

        #endregion

        #region Without Using (System.* 收敛，2026-10-13)

        [Test]
        public void Executor_Linq_WithoutUsing_FailsWithUsingGuidance()
        {
            // System.Linq 不再默认导入（与真实 Unity C# 一致；默认导入仅剩 UnityEngine/UnityEditor）。
            // 缺 using → 解析失败且错误直接给出 using 正字法（LINQ_MISSING_USING 静态提示之外的最后一道网）
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(@"
var list = new[] { 1, 2, 3 };
list.First();
"));
            StringAssert.Contains("using System.Linq;", ex!.Message,
                "错误应给出 using System.Linq; 建议");
        }

        #endregion

        #region 显式类型实参（NU-101）

        [Test]
        public void Executor_Linq_Select_ExplicitTypeArguments_FullArity()
        {
            // C# 形态 Select<TSource,TResult>：this 是开放泛型 IEnumerable<TSource>，此前的
            // 兼容性守卫对开放泛型 this 恒为假，整族被挡成 Method not found
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new string[] { ""a"", ""bb"", ""ccc"" };
var ys = xs.Select<string, int>(s => s.Length);
return string.Join("","", ys);
");
            Assert.AreEqual("1,2,3", result);
        }

        [Test]
        public void Executor_Linq_Select_ExplicitSingleArgument_FillsFirstMissingSlot()
        {
            // UCMD 宽松形态：一个实参填第一个缺失槽（TSource 已从 this 推断，落 TResult）
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new string[] { ""a"", ""bb"", ""ccc"" };
var ys = xs.Select<int>(s => s.Length).ToList();
return ys[0].GetType().Name + "":"" + ys[2];
");
            Assert.AreEqual("Int32:3", result);
        }

        [Test]
        public void Executor_Linq_OrderBy_ExplicitTypeArguments()
        {
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new string[] { ""ccc"", ""a"", ""bb"" };
var ys = xs.OrderBy<string, int>(s => s.Length);
return string.Join("","", ys);
");
            Assert.AreEqual("a,bb,ccc", result);
        }

        [Test]
        public void Executor_Linq_Select_ExplicitResultType_DecidesElementType()
        {
            // 脚本由此可以声明 Select 的结果元素类型（裸 Select 的 TResult 由 object 回填）
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new string[] { ""a"", ""bb"" };
var ys = xs.Select<string, string>(s => s.ToUpper()).ToList();
return ys[1] + "" "" + ys[1].GetType().Name;
");
            Assert.AreEqual("BB String", result);
        }

        [Test]
        public void Executor_Linq_Select_UnresolvableExplicitTypeArgument_NamesTheType()
        {
            // 类型实参写错：先点名解析不了的那个，而不是 Method not found + 检查拼写（NU-98 残留）
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new string[] { ""a"" };
var ys = xs.Select<NoSuch.Namespace.Thing, int>(s => s.Length);
return ys.Count();
"));
            StringAssert.Contains("type 'NoSuch.Namespace.Thing' not found", ex!.Message);
        }

        [Test]
        public void Executor_Linq_Select_ExplicitTypeArgs_OnInferredTypedArray_Works()
        {
            // NU-108 修复后的头号场景：new[] { "a" } 推断为 string[]（C# 对齐），
            // 显式 TSource 的 Select 不再撞"接收者对不上"——这正是 NU-101 时代被
            // object[] 卡死、只能靠定向报错指路的形态
            var result = _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new[] { ""a"", ""bb"", ""ccc"" };
var ys = xs.Select<string, int>(s => s.Length);
return ys.Sum();
");
            Assert.AreEqual(6, result);
        }

        [Test]
        public void Executor_Linq_Select_ReceiverElementTypeMismatch_NamesBothTypes()
        {
            // 真·异构数组仍回退 object[]（UCMD 宽松形态）：显式 TSource 与接收者对不上时，
            // 定向报错点名双方类型（此前是裸 Convert.ChangeType 的 "Object must implement
            // IConvertible"，看不出与类型实参的关系）
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
using System.Linq;
var xs = new[] { 1, ""a"" };
var ys = xs.Select<string, int>(s => s.Length);
return ys.Count();
"));
            StringAssert.Contains("Cannot apply 'Select<String, Int32>' to a value of type 'System.Object[]'", ex!.Message);
            StringAssert.Contains("new string[] { ... }", ex.Message);
            StringAssert.DoesNotContain("IConvertible", ex.Message);
        }

        #endregion
    }
}
