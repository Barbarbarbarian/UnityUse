using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// ?. ?? ??= 空条件/空合并运算符测试
    /// </summary>
    [TestFixture]
    public class ExecutorNullConditionalTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region ?. 成员访问

        [Test]
        public void NullConditional_MemberAccess_NullTarget_ReturnsNull() {
            var result = _testHelper.ExecuteScript("var x = null; x?.field;");
            Assert.IsNull(result);
        }

        [Test]
        public void NullConditional_MemberAccess_ValidTarget_Works() {
            var result = _testHelper.ExecuteScript("var obj = new { field = 42 }; obj?.field;");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void NullConditional_MemberAccess_Chain_FirstNull_ReturnsNull() {
            var result = _testHelper.ExecuteScript("var x = null; x?.a?.b;");
            Assert.IsNull(result);
        }

        [Test]
        public void NullConditional_MemberAccess_Chain_AllValid_Works() {
            var result = _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; arr?.Length;");
            Assert.AreEqual(3, result);
        }

        #endregion

        #region ?. 方法调用

        [Test]
        public void NullConditional_MethodCall_NullTarget_ReturnsNull() {
            var result = _testHelper.ExecuteScript("var x = null; x?.ToString();");
            Assert.IsNull(result);
        }

        [Test]
        public void NullConditional_MethodCall_ValidTarget_Works() {
            var result = _testHelper.ExecuteScript("var s = \"hello\"; s?.ToString();");
            Assert.AreEqual("hello", result);
        }

        [Test]
        public void NullConditional_MethodCall_GenericTypeArg_NullTarget_ReturnsNull() {
            var result = _testHelper.ExecuteScript("var x = null; x?.GetComponent<Transform>();");
            Assert.IsNull(result);
        }

        #endregion

        #region ?? 空合并

        [Test]
        public void NullCoalescing_LeftNull_ReturnsRight() {
            var result = _testHelper.ExecuteScript("null ?? \"default\";");
            Assert.AreEqual("default", result);
        }

        [Test]
        public void NullCoalescing_LeftNonNull_ReturnsLeft() {
            var result = _testHelper.ExecuteScript("\"hello\" ?? \"default\";");
            Assert.AreEqual("hello", result);
        }

        [Test]
        public void NullCoalescing_Chained_ReturnsFirstNonNull() {
            var result = _testHelper.ExecuteScript("null ?? null ?? \"third\";");
            Assert.AreEqual("third", result);
        }

        [Test]
        public void NullCoalescing_LeftZero_ReturnsZero() {
            // 0 不是 null，应返回 0
            var result = _testHelper.ExecuteScript("0 ?? 42;");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void NullCoalescing_ShortCircuit_RightSideEffectNotTriggered() {
            // 左侧非 null，右侧不应求值（不会抛异常）
            var result = _testHelper.ExecuteScript("\"ok\" ?? (null).field;");
            Assert.AreEqual("ok", result);
        }

        [Test]
        public void NullCoalescing_ShortCircuit_RightThrowsWhenLeftNull() {
            // 左侧为 null 时，右侧求值会抛异常
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("null ?? (null).field;"));
            Assert.That(ex.Message, Does.Contain("null object"));
        }

        [Test]
        public void NullCoalescing_Precedence_WithOr() {
            // ?? 优先级高于 ||：(null ?? false) || true → true
            var result = _testHelper.ExecuteScript("null ?? false || true;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void NullCoalescing_Precedence_BelowTernary() {
            // ?? 优先级高于 ?:，所以 false ?? true ? "yes" : "no" 解析为 (false ?? true) ? "yes" : "no" → "no"
            var result = _testHelper.ExecuteScript("false ?? true ? \"yes\" : \"no\";");
            Assert.AreEqual("no", result);
        }

        #endregion

        #region ??= 空合并赋值

        [Test]
        public void NullCoalescingAssignment_NullVariable_Assigns() {
            var result = _testHelper.ExecuteScript("var x = null; x ??= \"fallback\"; x;");
            Assert.AreEqual("fallback", result);
        }

        [Test]
        public void NullCoalescingAssignment_NonNullVariable_NoAssign() {
            var result = _testHelper.ExecuteScript("var y = \"keep\"; y ??= \"ignored\"; y;");
            Assert.AreEqual("keep", result);
        }

        [Test]
        public void NullCoalescingAssignment_ToMember() {
            var result = _testHelper.ExecuteScript("var obj = new { x = null }; obj.x ??= 10; obj.x;");
            Assert.AreEqual(10, result);
        }

        #endregion

        #region 组合使用

        [Test]
        public void Combined_NullConditionalWithCoalescing() {
            // obj?.name ?? "Unnamed" 模式
            var result = _testHelper.ExecuteScript("var obj = null; obj?.name ?? \"Unnamed\";");
            Assert.AreEqual("Unnamed", result);
        }

        [Test]
        public void Combined_ValidChainWithCoalescing() {
            var result = _testHelper.ExecuteScript("var s = \"hello\"; s?.ToString() ?? \"fallback\";");
            Assert.AreEqual("hello", result);
        }

        #endregion

        #region 回归：普通 . 和 ? 三元不受影响

        [Test]
        public void Regression_PlainDot_StillWorks() {
            var result = _testHelper.ExecuteScript("var obj = new { x = 5 }; obj.x;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Regression_Ternary_StillWorks() {
            var result = _testHelper.ExecuteScript("true ? 1 : 2;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Regression_NullMemberAccess_StillThrows() {
            // 普通的 . 在 null 上仍然抛异常
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var x = null; x.field;"));
            Assert.That(ex.Message, Does.Contain("null object"));
        }

        #endregion
    }
}
