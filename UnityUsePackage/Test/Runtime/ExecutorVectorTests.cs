using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// Vector 类型运算测试
    /// 验证 UCMD 解释器对 Vector2/Vector3/Vector4 运算符重载的支持
    /// </summary>
    [TestFixture]
    public class ExecutorVectorTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Vector3 Arithmetic

        [Test]
        public void Vector3_Addition()
        {
            var result = (Vector3)_testHelper.ExecuteScript(
                "new Vector3(1, 2, 3) + new Vector3(4, 5, 6);");
            Assert.AreEqual(new Vector3(5, 7, 9), result);
        }

        [Test]
        public void Vector3_Subtraction()
        {
            var result = (Vector3)_testHelper.ExecuteScript(
                "new Vector3(4, 5, 6) - new Vector3(1, 2, 3);");
            Assert.AreEqual(new Vector3(3, 3, 3), result);
        }

        [Test]
        public void Vector3_ScalarMultiplication()
        {
            // Vector3 * float
            var result1 = (Vector3)_testHelper.ExecuteScript(
                "new Vector3(1, 2, 3) * 2f;");
            Assert.AreEqual(new Vector3(2, 4, 6), result1);

            // float * Vector3
            var result2 = (Vector3)_testHelper.ExecuteScript(
                "3f * new Vector3(1, 2, 3);");
            Assert.AreEqual(new Vector3(3, 6, 9), result2);
        }

        [Test]
        public void Vector3_ScalarDivision()
        {
            var result = (Vector3)_testHelper.ExecuteScript(
                "new Vector3(6, 9, 12) / 3f;");
            Assert.AreEqual(new Vector3(2, 3, 4), result);
        }

        [Test]
        public void Vector3_VariableSubtraction()
        {
            // 模拟实际场景：bounds.center - cam.transform.position
            var result = (Vector3)_testHelper.ExecuteScript(@"
var a = new Vector3(1.5, 2.0, 3.0);
var b = new Vector3(0.5, 1.0, 2.0);
a - b;
");
            Assert.AreEqual(new Vector3(1, 1, 1), result);
        }

        #endregion

        #region Vector2 Arithmetic

        [Test]
        public void Vector2_Addition()
        {
            var result = (Vector2)_testHelper.ExecuteScript(
                "new Vector2(1, 2) + new Vector2(3, 4);");
            Assert.AreEqual(new Vector2(4, 6), result);
        }

        [Test]
        public void Vector2_Subtraction()
        {
            var result = (Vector2)_testHelper.ExecuteScript(
                "new Vector2(3, 4) - new Vector2(1, 2);");
            Assert.AreEqual(new Vector2(2, 2), result);
        }

        #endregion

        #region Vector4 Arithmetic

        [Test]
        public void Vector4_Addition()
        {
            var result = (Vector4)_testHelper.ExecuteScript(
                "new Vector4(1, 2, 3, 4) + new Vector4(1, 1, 1, 1);");
            Assert.AreEqual(new Vector4(2, 3, 4, 5), result);
        }

        [Test]
        public void Vector4_Subtraction()
        {
            var result = (Vector4)_testHelper.ExecuteScript(
                "new Vector4(2, 3, 4, 5) - new Vector4(1, 1, 1, 1);");
            Assert.AreEqual(new Vector4(1, 2, 3, 4), result);
        }

        #endregion

        #region Unsupported Operator Error

        [Test]
        public void Vector_UnsupportedOperator_ThrowsException()
        {
            // Vector3 % Vector3 不存在运算符重载，应抛出异常
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("new Vector3(1, 2, 3) % new Vector3(1, 1, 1);"));
        }

        #endregion
    }
}
