using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// 浮点字面量类型测试（2026-09 float-literal 批次）：对齐 C# 语义——
    /// 无后缀小数/指数 -> double，f/F -> float，d/D -> double，无后缀整数 -> int。
    /// 回归背景：字面量以 object 传递（序列化/params object[]/反射参数匹配）时
    /// Single/Double 的精确类型差异曾引发 BinaryFormatter 反序列化 InvalidCastException。
    /// </summary>
    [TestFixture]
    public class ExecutorLiteralTypeTests {
        private readonly TestHelper _testHelper = new TestHelper();

        [Test]
        public void Literal_UnsuffixedDecimal_IsDouble()
        {
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var x = 0.0; return x.GetType().Name;"));
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var x = 3.14; return x.GetType().Name;"));
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var x = 1e10; return x.GetType().Name;"));
        }

        [Test]
        public void Literal_FSuffix_IsFloat()
        {
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var y = 1.5f; return y.GetType().Name;"));
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var y = 0.5F; return y.GetType().Name;"));
        }

        [Test]
        public void Literal_DSuffix_IsDouble()
        {
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var z = 2.5d; return z.GetType().Name;"));
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var z = 1.25D; return z.GetType().Name;"));
        }

        [Test]
        public void Literal_Integer_IsInt()
        {
            Assert.AreEqual("Int32", _testHelper.ExecuteScript("var n = 42; return n.GetType().Name;"));
        }

        [Test]
        public void Literal_RoundTrip_KeepsExactRuntimeType()
        {
            // 事故复现路径：object 传递 + 精确类型拆箱
            Assert.AreEqual("System.Double",
                _testHelper.ExecuteScript("object o = 0.0; return o.GetType().FullName;"));
            Assert.AreEqual("System.Single",
                _testHelper.ExecuteScript("object o = 0.0f; return o.GetType().FullName;"));
        }

        [Test]
        public void Literal_ArithmeticPromotion_Double()
        {
            // 0.5 是 double，int + double -> double（不再静默截断/折半精度）
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = 1 + 0.5; return r.GetType().Name;"));
            Assert.AreEqual(1.5, Convert.ToDouble(_testHelper.ExecuteScript("return 1 + 0.5;")), 1e-12);
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = -0.5; return r.GetType().Name;"));
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = 2.0; r++; return r.GetType().Name;"));
            // float 字面量参与运算仍是 float
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var r = 1 + 0.5f; return r.GetType().Name;"));
            // 整数运算仍是整数
            Assert.AreEqual("Int32", _testHelper.ExecuteScript("var r = 1 + 2; return r.GetType().Name;"));
            Assert.AreEqual(2, _testHelper.ExecuteScript("return 7 / 3;"));
            // double 除法
            Assert.AreEqual(2.5, Convert.ToDouble(_testHelper.ExecuteScript("return 5.0 / 2.0;")), 1e-12);
        }
    }
}
