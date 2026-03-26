using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// Executor 集合相关测试
    /// 包含集合属性、变量成员访问等测试
    /// </summary>
    [TestFixture]
    public class ExecutorCollectionTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Collection Property Tests

        [Test]
        public void Executor_List_Length_Property()
        {
            // 测试 List 的 Length 属性（作为 Count 的别名）
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3 }; a.Length;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_List_Count_Property()
        {
            // 测试 List 的 Count 属性
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3 }; a.Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_EmptyList_Length_Property()
        {
            // 测试空 List 的 Length 属性
            var result = _testHelper.ExecuteScript("var a = new[] { }; a.Length;");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Executor_List_Length_InExpression()
        {
            // 测试在表达式中使用 Length
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3, 4, 5 }; a.Length * 2;");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_List_Length_InCondition()
        {
            // 测试在条件中使用 Length（使用三元表达式返回值）
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2 }; a.Length > 0 ? 1 : 0;");
            Assert.AreEqual(1, result);
        }

        #endregion

        #region Variable Member Access Tests

        [Test]
        public void Executor_VariableMemberAccess_NotConfusedWithType()
        {
            // 测试变量成员访问不会被误解析为类型名
            // "Length" 也是一个类型 (UnityEngine.UIElements.Length)
            // 但这里应该解析为变量的属性
            var result = _testHelper.ExecuteScript("var items = new[] { 1, 2, 3 }; items.Length;");
            Assert.AreEqual(3, result);
            Assert.IsNotInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
        }

        [Test]
        public void Executor_VariableMemberAccess_Chained()
        {
            // 测试链式成员访问（字典用索引器语法）
            var result = _testHelper.ExecuteScript("var obj = new { data = new[] { 1, 2, 3 } }; obj[\"data\"].Length;");
            Assert.AreEqual(3, result);
        }

        #endregion

        #region New Array With Size Expression Tests

        [Test]
        public void Executor_NewArray_FixedSize()
        {
            // 测试固定大小数组创建
            var result = _testHelper.ExecuteScript("var arr = new int[5]; arr.Length;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_NewArray_VariableSize()
        {
            // 测试变量大小数组创建
            var result = _testHelper.ExecuteScript("var count = 3; var arr = new int[count]; arr.Length;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_NewArray_ExpressionSize()
        {
            // 测试表达式大小数组创建
            var result = _testHelper.ExecuteScript("var base = 2; var arr = new int[base + 3]; arr.Length;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_NewArray_WithInitializers()
        {
            // 测试带初始化器的大小数组
            var result = _testHelper.ExecuteScript("var arr = new int[3] { 10, 20, 30 }; arr[1];");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_NewArray_TypeIsArray()
        {
            // 测试创建的是真正的数组类型
            var result = _testHelper.ExecuteScript("var arr = new int[3]; arr.GetType().IsArray;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_NewArray_DefaultValues()
        {
            // 测试数组元素默认值
            var result = _testHelper.ExecuteScript("var arr = new int[3]; arr[0];");
            Assert.AreEqual(0, result);
        }

        #endregion
    }
}
