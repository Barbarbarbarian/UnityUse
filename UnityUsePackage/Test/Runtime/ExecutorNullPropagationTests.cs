using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// null 值传播修复测试
    /// 验证 null 值在"错误"语义场景下会抛出 ScriptRuntimeException 而非静默传播
    /// </summary>
    [TestFixture]
    public class ExecutorNullPropagationTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region S1: foreach 在可迭代对象为 null 时抛出异常

        [Test]
        public void NullPropagation_Foreach_NullIterable_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("foreach (var x in null) {}"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_Foreach_NullVariable_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var list = null; foreach (var x in list) {}"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_Foreach_ValidIterable_Works() {
            // 回归测试：正常迭代仍可用
            var result = _testHelper.ExecuteScript(@"
var sum = 0;
foreach (var n in new[] { 1, 2, 3 }) { sum = sum + n; }
sum;
");
            Assert.AreEqual(6, result);
        }

        #endregion

        #region E3: EvaluateIndexer 在 target/index 为 null 时抛出异常

        [Test]
        public void NullPropagation_Indexer_NullTarget_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x[0];"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_Indexer_NullIndex_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; var idx = null; arr[idx];"));
            Assert.That(ex.Message, Does.Contain("Index expression evaluated to null"));
        }

        [Test]
        public void NullPropagation_Indexer_ValidAccess_Works() {
            // 回归测试
            var result = _testHelper.ExecuteScript("var arr = new[] { 10, 20, 30 }; arr[1];");
            Assert.AreEqual(20, result);
        }

        #endregion

        #region E4: as 表达式在类型无法解析时抛出异常

        [Test]
        public void NullPropagation_As_UnknownType_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("42 as CompletelyUnknownType;"));
            Assert.That(ex.Message, Does.Contain("not found in any loaded assembly"));
        }

        [Test]
        public void NullPropagation_As_TypeMismatch_ReturnsNull() {
            // 类型兼容但转换失败返回 null 是正确的 C# 行为
            var result = _testHelper.ExecuteScript("42 as Vector3;");
            Assert.IsNull(result);
        }

        [Test]
        public void NullPropagation_As_NullValue_ReturnsNull() {
            // null as Type 返回 null
            var result = _testHelper.ExecuteScript("null as GameObject;");
            Assert.IsNull(result);
        }

        [Test]
        public void NullPropagation_As_CompatibleType_Works() {
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3) as Vector3;");
            Assert.IsNotNull(result);
        }

        #endregion

        #region H1: 成员赋值时 target 为 null 抛出异常

        [Test]
        public void NullPropagation_MemberAssignment_NullTarget_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x.field = 5;"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_MemberAssignment_ValidTarget_Works() {
            // 回归测试
            var result = _testHelper.ExecuteScript("var obj = new { x = 0 }; obj.x = 42; obj.x;");
            Assert.AreEqual(42, result);
        }

        #endregion

        #region H2: 索引器赋值在 target/index 为 null 时抛出异常

        [Test]
        public void NullPropagation_IndexerAssignment_NullTarget_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x[0] = 5;"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_IndexerAssignment_NullIndex_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; var idx = null; arr[idx] = 5;"));
            Assert.That(ex.Message, Does.Contain("Index expression evaluated to null"));
        }

        [Test]
        public void NullPropagation_IndexerAssignment_ValidTarget_Works() {
            // 回归测试
            var result = _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; arr[0] = 99; arr[0];");
            Assert.AreEqual(99, result);
        }

        #endregion

        #region E1: 成员访问对不存在的成员抛出异常

        [Test]
        public void NullPropagation_MemberAccess_NonExistentMember_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var go = new GameObject(\"Test\"); go.nonExistentField;"));
            Assert.That(ex.Message, Does.Contain("not found"));
        }

        [Test]
        public void NullPropagation_MemberAccess_ValidMember_Works() {
            // 回归测试
            var result = _testHelper.ExecuteScript("var go = new GameObject(\"Test\"); go.name;");
            Assert.AreEqual("Test", result);
        }

        [Test]
        public void NullPropagation_MemberAccess_NullTarget_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x.field;"));
            Assert.That(ex.Message, Does.Contain("null object"));
        }

        #endregion

        #region E2: 方法调用在目标求值为 null 时抛出 NullReferenceException

        [Test]
        public void NullPropagation_MethodCall_NullTarget_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x.SomeMethod();"));
            Assert.That(ex.Message, Does.Contain("NullReferenceException"));
        }

        [Test]
        public void NullPropagation_MethodCall_GlobalPrint_Works() {
            // 回归测试：全局函数（AST 无目标）应正常工作
            Assert.DoesNotThrow(() =>
                _testHelper.ExecuteScript("print(\"hello\");"));
        }

        [Test]
        public void NullPropagation_MethodCall_StaticFallback_Works() {
            // 回归测试：Destroy 是全局函数回退到 UnityEngine.Object 静态方法
            var go = new UnityEngine.GameObject("ToDestroy");
            Assert.DoesNotThrow(() =>
                _testHelper.ExecuteScript("var go = new GameObject(\"ToDestroy\"); Destroy(go);"));
        }

        [Test]
        public void NullPropagation_MethodCall_InstanceMethod_Works() {
            // 回归测试：实例方法应正常工作
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.GetComponent<Transform>();
");
            Assert.IsNotNull(result);
        }

        [Test]
        public void NullPropagation_MethodCall_UnknownGlobal_Throws() {
            // AST 无目标 + 未找到的全局方法应抛出异常
            // BuiltinFunctions.InvokeStaticMethod(typeof(UnityEngine.Object), ...) 内部会抛出异常
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("nonExistentGlobalFunction();"));
        }

        #endregion

        #region R1: CreateInstance 在类型无法解析时抛出异常

        [Test]
        public void NullPropagation_NewObject_UnknownType_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("new UnknownType();"));
            Assert.That(ex.Message, Does.Contain("not found in any loaded assembly"));
        }

        [Test]
        public void NullPropagation_NewObject_ValidType_Works() {
            // 回归测试
            var result = _testHelper.ExecuteScript("new List<int>();");
            Assert.IsNotNull(result);
        }

        #endregion
    }
}
