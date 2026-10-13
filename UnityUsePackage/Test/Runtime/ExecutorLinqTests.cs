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
    }
}
