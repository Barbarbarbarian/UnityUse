using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityEngine;

namespace UnityUse.Editor.Tests
{
    /// <summary>
    /// Executor C 风格强制类型转换测试
    /// 测试 (Type)expression 语法的解析和执行
    /// </summary>
    [TestFixture]
    public class ExecutorCastTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Basic Numeric Cast Tests

        [Test]
        public void Executor_Cast_FloatToInt_Truncates()
        {
            // float 转 int 应截断小数部分
            var result = _testHelper.ExecuteScript("var f = 3.14f; (int)f;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Cast_FloatToInt_Negative()
        {
            // 负数 float 转 int
            var result = _testHelper.ExecuteScript("var f = -3.9f; (int)f;");
            Assert.AreEqual(-3, result);
        }

        [Test]
        public void Executor_Cast_IntToFloat()
        {
            // int 转 float
            var result = _testHelper.ExecuteScript("var i = 42; (float)i;");
            Assert.AreEqual(42f, result);
        }

        [Test]
        public void Executor_Cast_IntToFloat_Division()
        {
            // 使用类型转换进行浮点除法
            var result = _testHelper.ExecuteScript("var a = 5; var b = 2; (float)a / (float)b;");
            Assert.AreEqual(2.5f, (float)result, 0.001f);
        }

        [Test]
        public void Executor_Cast_LiteralExpression()
        {
            // 直接对字面量进行类型转换
            var result = _testHelper.ExecuteScript("(int)3.14f;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Cast_ComplexExpression()
        {
            // 对复杂表达式进行类型转换
            var result = _testHelper.ExecuteScript("(int)(1.5f + 2.5f);");
            Assert.AreEqual(4, result);
        }

        #endregion

        #region Nested Cast Tests

        [Test]
        public void Executor_Cast_Nested()
        {
            // 嵌套类型转换
            var result = _testHelper.ExecuteScript("(int)(float)3.14;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Cast_Chained()
        {
            // 连续类型转换
            var result = _testHelper.ExecuteScript("var d = 3.99; var f = (float)d; var i = (int)f; i;");
            Assert.AreEqual(3, result);
        }

        #endregion

        #region Unity Type Cast Tests

        [Test]
        public void Executor_Cast_Vector3ToVector2()
        {
            // Vector3 转 Vector2
            var result = _testHelper.ExecuteScript("var v3 = new Vector3(1, 2, 3); (Vector2)v3;");
            Assert.IsInstanceOf<Vector2>(result);
            var v2 = (Vector2)result;
            Assert.AreEqual(1f, v2.x, 0.001f);
            Assert.AreEqual(2f, v2.y, 0.001f);
        }

        [Test]
        public void Executor_Cast_Vector2ToVector3()
        {
            // Vector2 转 Vector3 (z = 0)
            var result = _testHelper.ExecuteScript("var v2 = new Vector2(1, 2); (Vector3)v2;");
            Assert.IsInstanceOf<Vector3>(result);
            var v3 = (Vector3)result;
            Assert.AreEqual(1f, v3.x, 0.001f);
            Assert.AreEqual(2f, v3.y, 0.001f);
            Assert.AreEqual(0f, v3.z, 0.001f);
        }

        #endregion

        #region Cast vs As Comparison Tests

        [Test]
        public void Executor_Cast_CompatibleType_Succeeds()
        {
            // 类型兼容时，cast 应成功
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var comp = go.AddComponent<Rigidbody>();
(Rigidbody)comp;
");
            Assert.IsInstanceOf<Rigidbody>(result);
        }

        [Test]
        public void Executor_Cast_IncompatibleType_ThrowsException()
        {
            // 类型不兼容时，cast 应抛出异常
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var comp = go.AddComponent<Rigidbody>();
(Collider)comp;
"));
            Assert.IsTrue(ex.Message.Contains("Cannot cast"));
        }

        [Test]
        public void Executor_As_IncompatibleType_ReturnsNull()
        {
            // as 在类型不兼容时应返回 null
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var comp = go.AddComponent<Rigidbody>();
comp as Collider;
");
            Assert.IsNull(result);
        }

        #endregion

        #region Null Cast Tests

        [Test]
        public void Executor_Cast_NullToReferenceType_ReturnsNull()
        {
            // null 可以转换为引用类型
            var result = _testHelper.ExecuteScript("var obj = null; (string)obj;");
            Assert.IsNull(result);
        }

        [Test]
        public void Executor_Cast_NullToValueType_ThrowsException()
        {
            // null 不能转换为值类型
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript("var obj = null; (int)obj;"));
            Assert.IsTrue(ex.Message.Contains("Cannot cast null to value type"));
        }

        #endregion

        #region Parenthesized Expression Disambiguation Tests

        [Test]
        public void Executor_Parenthesized_Expression_NotCast()
        {
            // 普通括号表达式不应被解析为类型转换
            var result = _testHelper.ExecuteScript("(1 + 2) * 3;");
            Assert.AreEqual(9, result);
        }

        [Test]
        public void Executor_Cast_AfterParenthesized()
        {
            // 括号表达式后的类型转换
            var result = _testHelper.ExecuteScript("(int)(1 + 2.5);");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_Parenthesized_WithVariable()
        {
            // 括号内的变量表达式
            var result = _testHelper.ExecuteScript("var x = 5; (x + 1) * 2;");
            Assert.AreEqual(12, result);
        }

        #endregion

        #region Invalid Cast Tests

        [Test]
        public void Executor_Cast_InvalidType_ThrowsException()
        {
            // 转换到无法解析的类型应抛出异常
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript("(NonExistentType)1;"));
            Assert.IsTrue(ex.Message.Contains("Cannot resolve type"));
        }

        [Test]
        public void Executor_Cast_StringToInt_ThrowsException()
        {
            // 字符串转 int 应失败
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript("(int)\"hello\";"));
            Assert.IsTrue(ex.Message.Contains("Cannot cast"));
        }

        #endregion

        #region Interface and Custom Type Cast Tests

        [Test]
        public void Executor_Cast_ToInterface_Succeeds()
        {
            // 向接口类型转换（使用完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var dummy = go.AddComponent<UnityUse.Editor.Tests.Dummies.DummyMonoBehaviour>();
(UnityUse.Editor.Tests.Dummies.DummyInterface)dummy;
");
            Assert.IsInstanceOf<Dummies.DummyInterface>(result);
        }

        [Test]
        public void Executor_As_ToInterface_Succeeds()
        {
            // as 向接口类型转换（使用完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var dummy = go.AddComponent<UnityUse.Editor.Tests.Dummies.DummyMonoBehaviour>();
dummy as UnityUse.Editor.Tests.Dummies.DummyInterface;
");
            Assert.IsInstanceOf<Dummies.DummyInterface>(result);
        }

        [Test]
        public void Executor_Cast_ToInterface_IncompatibleType_ThrowsException()
        {
            // 不实现接口的类型转换到接口应抛出异常（使用完全限定类型名）
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var rb = go.AddComponent<Rigidbody>();
(UnityUse.Editor.Tests.Dummies.DummyInterface)rb;
"));
            Assert.IsTrue(ex.Message.Contains("Cannot cast"));
        }

        [Test]
        public void Executor_As_ToInterface_IncompatibleType_ReturnsNull()
        {
            // as 转换到不兼容的接口应返回 null（使用完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var rb = go.AddComponent<Rigidbody>();
rb as UnityUse.Editor.Tests.Dummies.DummyInterface;
");
            Assert.IsNull(result);
        }

        [Test]
        public void Executor_Cast_WithFullyQualifiedName()
        {
            // 使用完全限定类型名进行转换
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var dummy = go.AddComponent<UnityUse.Editor.Tests.Dummies.DummyMonoBehaviour>();
(UnityUse.Editor.Tests.Dummies.DummyInterface)dummy;
");
            Assert.IsInstanceOf<Dummies.DummyInterface>(result);
        }

        [Test]
        public void Executor_Cast_PureCsharpClass_AsObject()
        {
            // 纯 C# 类作为 object 存储后再转换（使用完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var obj = new UnityUse.Editor.Tests.Dummies.PureCsharpClass();
obj.PrivateFieldProp = ""Modified"";
obj.PrivateFieldProp;
");
            Assert.AreEqual("Modified", result);
        }

        [Test]
        public void Executor_Cast_ComponentToMonoBehaviour()
        {
            // Component 转换到 MonoBehaviour（使用完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var dummy = go.AddComponent<UnityUse.Editor.Tests.Dummies.DummyMonoBehaviour>();
(MonoBehaviour)dummy;
");
            Assert.IsInstanceOf<MonoBehaviour>(result);
        }

        #endregion
    }
}
