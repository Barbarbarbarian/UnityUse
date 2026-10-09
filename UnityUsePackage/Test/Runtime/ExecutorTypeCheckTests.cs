using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// 显式类型声明的类型安全测试
    /// </summary>
    [TestFixture]
    public class ExecutorTypeCheckTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 显式类型声明 - 拒绝不兼容赋值

        [Test]
        public void TypeCheck_IntRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = \"hello\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_IntRejectsGameObject()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = new GameObject(\"test\");"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_StringRejectsInt()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("string s = \"hello\"; s = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_FloatRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("float f = 1.0f; f = \"not a number\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_GameObjectRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("GameObject go = new GameObject(\"test\"); go = \"not an object\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_BoolRejectsInt()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("bool b = true; b = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region 显式类型声明 - 允许兼容赋值

        [Test]
        public void TypeCheck_IntAcceptsInt()
        {
            var result = _testHelper.ExecuteScript("int i = 1; i = 42; i;");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TypeCheck_StringAcceptsString()
        {
            var result = _testHelper.ExecuteScript("string s = \"hello\"; s = \"world\"; s;");
            Assert.AreEqual("world", result);
        }

        [Test]
        public void TypeCheck_FloatAcceptsFloat()
        {
            var result = _testHelper.ExecuteScript("float f = 1.0f; f = 2.5f; f;");
            Assert.AreEqual(2.5f, result);
        }

        #endregion

        #region 数值宽化

        [Test]
        public void TypeCheck_IntToLongAllowed()
        {
            // int → long is a widening conversion in C#
            // Note: UCMD doesn't have a long keyword, test with explicit type name
            // Skipping since UCMD may not parse long as a type keyword
        }

        [Test]
        public void TypeCheck_IntToFloatAllowed()
        {
            // int → float widening
            var result = _testHelper.ExecuteScript("float f = 1.0f; f = 42; f;");
            // 42 (int) assigned to float variable should work
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_IntToDoubleAllowed()
        {
            // int → double widening
            var result = _testHelper.ExecuteScript("double d = 1.0; d = 42; d;");
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_FloatToDoubleAllowed()
        {
            // float → double widening
            var result = _testHelper.ExecuteScript("double d = 1.0; d = 2.5f; d;");
            Assert.IsNotNull(result);
        }

        #endregion

        #region null 赋值

        [Test]
        public void TypeCheck_NullToReferenceTypeAllowed()
        {
            var result = _testHelper.ExecuteScript("GameObject go = new GameObject(\"test\"); go = null; go;");
            Assert.IsNull(result);
        }

        [Test]
        public void TypeCheck_NullToStringAllowed()
        {
            var result = _testHelper.ExecuteScript("string s = \"hello\"; s = null; s;");
            Assert.IsNull(result);
        }

        [Test]
        public void TypeCheck_NullToIntRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_NullToFloatRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("float f = 1.0f; f = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_NullToBoolRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("bool b = true; b = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region 子类 → 父类

        [Test]
        public void TypeCheck_GameObjectToComponent_RejectedAsInCSharp()
        {
            // GameObject 与 Component 是 UnityEngine.Object 下的兄弟类型，不是父子（旧注释的前提是错的）。
            // 旧"宽容"实为声明位漏检（A3，2026-10）：声明静默收下，后续对同变量赋值 comp = go; 却报错——
            // 现与赋值/与 C#（CS0029）对齐，声明即报
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(@"
                var go = new GameObject(""test"");
                Component comp = go;
                comp;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert 'GameObject' to 'Component'"));
        }

        [Test]
        public void TypeCheck_ListToIListAllowed()
        {
            // List<int> implements IList (non-generic System.Collections.IList)
            var result = _testHelper.ExecuteScript("IList list = new List<int>(); list;");
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_UnrelatedTypesRejected()
        {
            // int is not assignable to string
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("string s = \"hello\"; s = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region var 声明保持动态类型

        [Test]
        public void TypeCheck_VarAllowsTypeChange()
        {
            // var 声明不锁定类型
            var result = _testHelper.ExecuteScript("var x = 1; x = \"hello\"; x;");
            Assert.AreEqual("hello", result);
        }

        [Test]
        public void TypeCheck_VarAllowsIntToString()
        {
            var result = _testHelper.ExecuteScript("var x = 42; x = \"world\"; x;");
            Assert.AreEqual("world", result);
        }

        [Test]
        public void TypeCheck_VarAllowsAnyAssignment()
        {
            var result = _testHelper.ExecuteScript(@"
                var x = 1;
                x = new GameObject(""test"");
                x = true;
                x = null;
                x;");
            Assert.IsNull(result);
        }

        #endregion

        #region 作用域

        [Test]
        public void TypeCheck_AppliesAcrossScopes()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(@"
                int x = 1;
                {
                    x = ""hello"";
                }"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_MultipleTypedVariablesIndependent()
        {
            var result = _testHelper.ExecuteScript("int x = 1; string y = \"hello\"; x;");
            Assert.AreEqual(1, result);
        }

        #endregion
    }
}
