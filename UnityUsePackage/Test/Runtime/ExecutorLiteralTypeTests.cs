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
        public void Literal_Hex_Basic()
        {
            Assert.AreEqual(255, _testHelper.ExecuteScript("var h = 0xFF; return h;"));
            Assert.AreEqual(16, _testHelper.ExecuteScript("var h = 0X10; return h;"));
            Assert.AreEqual("Int32", _testHelper.ExecuteScript("var h = 0xFF; return h.GetType().Name;"));
        }

        [Test]
        public void Literal_Hex_Progression_LongThenULong()
        {
            // 0xdeadBEEF = 3735928559：超出 int，升 long 且保持正值（不走 int.TryParse 的符号位回绕）
            Assert.AreEqual(3735928559L, _testHelper.ExecuteScript("return 0xdeadBEEF;"));
            Assert.AreEqual("Int64", _testHelper.ExecuteScript("return 0xdeadBEEF.GetType().Name;"));
            Assert.AreEqual(long.MaxValue, _testHelper.ExecuteScript("return 0x7FFFFFFFFFFFFFFF;"));
            // 超出 long.MaxValue 升 ulong
            Assert.AreEqual(ulong.MaxValue, _testHelper.ExecuteScript("return 0xFFFFFFFFFFFFFFFF;"));
            Assert.AreEqual("UInt64", _testHelper.ExecuteScript("return 0xFFFFFFFFFFFFFFFF.GetType().Name;"));
        }

        [Test]
        public void Literal_Hex_ArithmeticAndEquality()
        {
            // 大十六进制字面量参与算术/比较/自增不再截断或掉进运算符重载兜底
            Assert.AreEqual(3735928560L, _testHelper.ExecuteScript("return 0xdeadBEEF + 1;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("return 0xdeadBEEF > 0xFFFFFF;"));
            // 0x100000000 超出 int → long，自增保持 long 不截断
            Assert.AreEqual(4294967297L, _testHelper.ExecuteScript("var m = 0x100000000; m++; return m;"));
            Assert.AreEqual(2UL, _testHelper.ExecuteScript("var m = 0xFFFFFFFFFFFFFFFF; return m - 0xFFFFFFFFFFFFFFFD;"));
            // 与浮点混合提升为浮点
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var r = 0xFF + 0.5f; return r.GetType().Name;"));
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = 0xFF + 0.5; return r.GetType().Name;"));
            // 位运算（LayerMask 形态）
            Assert.AreEqual(0xFF00, _testHelper.ExecuteScript("return 0xFF00 | 0x1000;")); // 0x1000 的位已包含在 0xFF00 中
            Assert.AreEqual(true, _testHelper.ExecuteScript("return (0xFF & 0x0F) == 0x0F;"));
        }

        [Test]
        public void Literal_Hex_InvalidFormsRejected()
        {
            // 两者都是解析期错误（AntlrAstBuilder.AddError → TestHelper Assert.Fail）
            // 0x 后无数字：0 是整数，x… 被当标识符 → 语法错误
            Assert.Throws<NUnit.Framework.AssertionException>(
                () => _testHelper.ExecuteScript("var h = 0x;"));
            // 超 ulong 上限：字面量转换报 OverflowException
            Assert.Throws<NUnit.Framework.AssertionException>(
                () => _testHelper.ExecuteScript("var h = 0x1FFFFFFFFFFFFFFFF;"));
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
