using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// 边缘情况和边界测试
    /// 部分测试用例改编自 Crafting Interpreters 项目
    /// </summary>
    [TestFixture]
    public class ExecutorEdgeCasesTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Operator Precedence Edge Cases

        [Test]
        public void Edge_Precedence_ComparisonHigherThanEquality()
        {
            // < > <= >= has higher precedence than == !=
            Assert.AreEqual(true, _testHelper.ExecuteScript("false == 2 < 1;"));  // false == true -> false
            Assert.AreEqual(true, _testHelper.ExecuteScript("false == 1 > 2;"));  // false == false -> true
            Assert.AreEqual(true, _testHelper.ExecuteScript("false == 2 <= 1;")); // false == false -> true
            Assert.AreEqual(true, _testHelper.ExecuteScript("false == 1 >= 2;")); // false == false -> true
        }

        [Test]
        public void Edge_Precedence_ParenthesesOverride()
        {
            Assert.AreEqual(4, _testHelper.ExecuteScript("(2 * (6 - (2 + 2)));"));
            Assert.AreEqual(14, _testHelper.ExecuteScript("2 + 3 * 4;"));  // * first
            Assert.AreEqual(20, _testHelper.ExecuteScript("(2 + 3) * 4;")); // () first
        }

        #endregion

        #region Division and Modulo

        [Test]
        public void Edge_Division_IntegerDivision()
        {
            Assert.AreEqual(5, _testHelper.ExecuteScript("20 / 4;"));
            Assert.AreEqual(2, _testHelper.ExecuteScript("7 / 3;"));  // integer division
        }

        [Test]
        public void Edge_Division_FloatDivision()
        {
            // 2026-09 起无后缀小数是 double：这条走 double 除法
            var result = _testHelper.ExecuteScript("7.0 / 3.0;");
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = 7.0 / 3.0; return r.GetType().Name;"));
            Assert.AreEqual(2.333, Convert.ToDouble(result), 0.01);
            // f 后缀仍走 float 除法
            var resultF = _testHelper.ExecuteScript("7.0f / 3.0f;");
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var r = 7.0f / 3.0f; return r.GetType().Name;"));
            Assert.AreEqual(2.333, Convert.ToDouble(resultF), 0.01);
        }

        [Test]
        public void Edge_Modulo_Basic()
        {
            Assert.AreEqual(1, _testHelper.ExecuteScript("7 % 3;"));
            Assert.AreEqual(0, _testHelper.ExecuteScript("9 % 3;"));
            Assert.AreEqual(2, _testHelper.ExecuteScript("5 % 3;"));
        }

        #endregion

        #region Negation Edge Cases

        [Test]
        public void Edge_Negation_DoubleNegation()
        {
            Assert.AreEqual(-5, _testHelper.ExecuteScript("-5;"));
            Assert.AreEqual(5, _testHelper.ExecuteScript("-(-5);"));
            Assert.AreEqual(-5, _testHelper.ExecuteScript("-(-(-5));"));
        }

        [Test]
        public void Edge_Negation_WithExpression()
        {
            Assert.AreEqual(-10, _testHelper.ExecuteScript("-(5 + 5);"));
            Assert.AreEqual(10, _testHelper.ExecuteScript("-(-10);"));
        }

        #endregion

        #region Logical Short-Circuit

        [Test]
        public void Edge_LogicalAnd_ShortCircuit()
        {
            // && should short-circuit on first false。
            // 变量用 null 初始化（2026-10 var 语义收紧后唯一的无约束形态）——短路表达式
            // 内的跨类型赋值（bool 后接 string）依赖它，测试焦点是短路而非类型自由
            var result = _testHelper.ExecuteScript(@"
var a = null;
var b = null;
(a = true) && (b = false) && (a = ""bad"");
b;
");
            Assert.AreEqual(false, result); // b should be false, a should not be "bad"
        }

        [Test]
        public void Edge_LogicalOr_ShortCircuit()
        {
            // || should short-circuit on first true（null 初始化理由同上：短路成功则 b
            // 保持 null，短路失败则 b 变 "changed"——断言两态可区分）
            var result = _testHelper.ExecuteScript(@"
var a = null;
var b = null;
(a = true) || (b = ""changed"");
b;
");
            Assert.AreEqual(null, result); // b should not be changed
        }
        
        #endregion

        #region Chained Assignment

        [Test]
        public void Edge_Assignment_Chained()
        {
            // Assignment returns assigned value
            var result = _testHelper.ExecuteScript(@"
var a = ""before"";
var c = a = ""var"";
c;
");
            Assert.AreEqual("var", result);
        }

        [Test]
        public void Edge_Assignment_ReturnsValue()
        {
            var result = _testHelper.ExecuteScript("var a = 0; a = 5;");
            Assert.AreEqual(5, result);
        }

        #endregion
        

        #region If Statement Edge Cases

        [Test]
        public void Edge_If_DanglingElse()
        {
            // else binds to nearest if
            var result = _testHelper.ExecuteScript("if (true) if (false) 1; else 2;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Edge_If_Nested()
        {
            var result = _testHelper.ExecuteScript(@"
var x = 0;
if (true) {
  if (true) {
    x = 1;
  }
}
x;
");
            Assert.AreEqual(1, result);
        }

        #endregion

        #region Loop Edge Cases

        [Test]
        public void Edge_For_NoInitializer()
        {
            var result = _testHelper.ExecuteScript(@"
var i = 0;
for (; i < 3; i = i + 1) {}
i;
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Edge_For_NoCondition()
        {
            // for without condition should run forever (but we break)
            var result = _testHelper.ExecuteScript(@"
var i = 0;
for (;;) {
  i = i + 1;
  if (i >= 3) break;
}
i;
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Edge_For_NoIncrement()
        {
            var result = _testHelper.ExecuteScript(@"
var i = 0;
for (; i < 2;) {
  i = i + 1;
}
i;
");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Edge_While_Nested()
        {
            var result = _testHelper.ExecuteScript(@"
var sum = 0;
var i = 0;
while (i < 3) {
  var j = 0;
  while (j < 2) {
    sum = sum + 1;
    j = j + 1;
  }
  i = i + 1;
}
sum;
");
            Assert.AreEqual(6, result); // 3 * 2 = 6
        }

        [Test]
        public void Edge_Break_InNestedLoop()
        {
            var result = _testHelper.ExecuteScript(@"
var result = 0;
for (var i = 0; i < 3; i = i + 1) {
  for (var j = 0; j < 3; j = j + 1) {
    if (j == 1) break;
    result = result + 1;
  }
}
result;
");
            Assert.AreEqual(3, result); // i=0: j=0, i=1: j=0, i=2: j=0
        }

        [Test]
        public void Edge_Continue_InLoop()
        {
            var result = _testHelper.ExecuteScript(@"
var sum = 0;
for (var i = 0; i < 5; i = i + 1) {
  if (i == 2) continue;
  sum = sum + i;
}
sum;
");
            Assert.AreEqual(8, result); // 0+1+3+4 = 8 (skip 2)
        }

        #endregion

        #region String Edge Cases

        [Test]
        public void Edge_String_Empty()
        {
            Assert.AreEqual("", _testHelper.ExecuteScript("\"\";"));
        }

        [Test]
        public void Edge_String_WithSpaces()
        {
            Assert.AreEqual("  ", _testHelper.ExecuteScript("\"  \";"));
        }

        [Test]
        public void Edge_String_ConcatEmpty()
        {
            Assert.AreEqual("()", _testHelper.ExecuteScript("\"(\" + \"\" + \")\";"));
        }

        [Test]
        public void Edge_String_ConcatIntWithString()
        {
            // int + string → string concatenation (C# behavior: 0 + ". " → "0. ")
            Assert.AreEqual("0. ", _testHelper.ExecuteScript("0 + \". \";"));
            Assert.AreEqual("42items", _testHelper.ExecuteScript("42 + \"items\";"));
        }

        [Test]
        public void Edge_String_ConcatFloatWithString()
        {
            // float + string → string concatenation
            var result = _testHelper.ExecuteScript("3.14 + \"px\";");
            Assert.AreEqual("3.14px", result);
        }

        #endregion

        #region Boolean Edge Cases

        [Test]
        public void Edge_Bool_NotEqualsOtherTypes()
        {
            // Boolean should not equal other types
            Assert.AreEqual(false, _testHelper.ExecuteScript("true == 1;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("false == 0;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("true == \"true\";"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("false == \"false\";"));
        }

        [Test]
        public void Edge_Bool_NotNotEqualsOtherTypes()
        {
            // Boolean should not equal other types
            Assert.AreEqual(true, _testHelper.ExecuteScript("true != 1;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("false != 0;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("true != \"true\";"));
        }

        #endregion

        #region Null Edge Cases

        [Test]
        public void Edge_Null_Literal()
        {
            Assert.IsNull(_testHelper.ExecuteScript("null;"));
        }

        [Test]
        public void Edge_Null_Equality()
        {
            Assert.AreEqual(true, _testHelper.ExecuteScript("null == null;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("null == 0;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("null == \"\";"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("null == false;"));
        }

        [Test]
        public void Edge_Null_Inequality()
        {
            Assert.AreEqual(false, _testHelper.ExecuteScript("null != null;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("null != 0;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("null != \"\";"));
        }

        #endregion

        #region Number Edge Cases

        [Test]
        public void Edge_Number_LargeIntegers()
        {
            Assert.AreEqual(987654, _testHelper.ExecuteScript("987654;"));
        }

        [Test]
        public void Edge_Number_NegativeFloat()
        {
            var result = _testHelper.ExecuteScript("-0.001;");
            Assert.AreEqual(-0.001, Convert.ToDouble(result), 0.0001);
        }

        [Test]
        public void Edge_Number_Zero()
        {
            Assert.AreEqual(0, _testHelper.ExecuteScript("0;"));
        }

        #endregion

        #region Indexer Edge Cases

        [Test]
        public void Edge_Indexer_StringIndex()
        {
            // 2026-10 批次二（breaking）：字符串索引产出 System.Char（C# 语义）——
            // 此前返回单字符 String，s[0]=='a' 静默 False、(int)s[0] 失败
            var result = _testHelper.ExecuteScript("\"hello\"[0];");
            Assert.AreEqual('h', result);
        }

        [Test]
        public void Edge_Indexer_NegativeIndex()
        {
            // Negative index should throw
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; arr[-1];"));
        }

        [Test]
        public void Edge_Indexer_OutOfBounds()
        {
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var arr = new[] { 1, 2, 3 }; arr[10];"));
        }

        #endregion

        #region Expression Edge Cases

        [Test]
        public void Edge_Expression_ComplexNesting()
        {
            var result = _testHelper.ExecuteScript("((1 + 2) * (3 + 4)) - (5 / 5);");
            Assert.AreEqual(20, result); // (3 * 7) - 1 = 20
        }

        [Test]
        public void Edge_Expression_MixedTypes()
        {
            // 2026-09 起 2.0 是 double：int + double -> double
            var result = _testHelper.ExecuteScript("1 + 2.0;");
            Assert.AreEqual("Double", _testHelper.ExecuteScript("var r = 1 + 2.0; return r.GetType().Name;"));
            Assert.AreEqual(3.0, Convert.ToDouble(result), 0.001);
            // f 后缀：int + float -> float
            Assert.AreEqual("Single", _testHelper.ExecuteScript("var r = 1 + 2.0f; return r.GetType().Name;"));
        }

        #endregion

        #region Unity fake-null

        [Test]
        public void FakeNull_Assignment_ErrorNamesMissingComponentNotTypeIncompatible()
        {
            // run3e ISSUE-3：对无 Light 的 GO，GetComponent 占位符上赋值曾报
            // "value type incompatible (Single → Single)"——类型明明相同，真因是 fake-null
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(
                    "var go = new GameObject(\"fnp\"); var l = go.GetComponent<Light>(); l.intensity = 5f;"));
            StringAssert.Contains("fake-null", ex.Message);
            StringAssert.Contains("missing or destroyed", ex.Message);
        }

        #endregion

        #region Guardrails

        [Test]
        public void Guard_LoopLimit_MessageDisclosesPartialEffects()
        {
            // 脚本无墙钟超时（2026-11-10 移除），循环护栏是唯一"中途停止"路径——
            // 消息必须披露"到此为止已生效不回滚"，否则 agent 把中途停止当未执行盲目重跑
            var ex = Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript("var i = 0; while (true) { i = i + 1; }"));
            StringAssert.Contains("Loop iteration limit exceeded", ex!.Message);
            StringAssert.Contains("NOT rolled back", ex.Message);
            StringAssert.Contains("instead of re-running", ex.Message);
        }

        [Test]
        public void Guard_LongScript_NoWallClockCutoff()
        {
            // 2026-11-10 前这条在 ~5s 墙钟处被 "Script execution timeout" 截断；
            // 现在只要循环计数不越限，慢脚本跑完即成功（语句数少于循环限额即可）
            var result = _testHelper.ExecuteScript(@"
var acc = 0;
for (var i = 0; i < 3000; i = i + 1) { acc = acc + i; }
return acc;");
            Assert.AreEqual(4498500, result);
        }

        #endregion
    }
}