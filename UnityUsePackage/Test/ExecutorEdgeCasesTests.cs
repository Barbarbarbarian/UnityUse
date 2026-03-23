using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.Tests {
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
            var result = _testHelper.ExecuteScript("7.0 / 3.0;");
            Assert.AreEqual(2.333, (double)result, 0.01);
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
            Assert.AreEqual(5, _testHelper.ExecuteScript("--5;"));
            Assert.AreEqual(-5, _testHelper.ExecuteScript("---5;"));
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
            // && should short-circuit on first false
            var result = _testHelper.ExecuteScript(@"
var a = ""before"";
var b = ""before"";
(a = true) && (b = false) && (a = ""bad"");
b;
");
            Assert.AreEqual(false, result); // b should be false, a should not be "bad"
        }

        [Test]
        public void Edge_LogicalOr_ShortCircuit()
        {
            // || should short-circuit on first true
            var result = _testHelper.ExecuteScript(@"
var a = ""before"";
var b = ""before"";
(a = true) || (b = ""changed"");
b;
");
            Assert.AreEqual("before", result); // b should not be changed
        }

        [Test]
        public void Edge_LogicalAnd_ReturnsLastTruthy()
        {
            Assert.AreEqual(3, _testHelper.ExecuteScript("1 && 2 && 3;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("1 && true;"));
        }

        [Test]
        public void Edge_LogicalAnd_ReturnsFirstFalsy()
        {
            Assert.AreEqual(false, _testHelper.ExecuteScript("false && 1;"));
            Assert.AreEqual(0, _testHelper.ExecuteScript("1 && 0 && 3;"));
        }

        [Test]
        public void Edge_LogicalOr_ReturnsFirstTruthy()
        {
            Assert.AreEqual(1, _testHelper.ExecuteScript("false || 1;"));
            Assert.AreEqual(1, _testHelper.ExecuteScript("0 || 1 || 2;"));
        }

        [Test]
        public void Edge_LogicalOr_ReturnsLastFalsy()
        {
            Assert.AreEqual(false, _testHelper.ExecuteScript("false || false;"));
            Assert.AreEqual(0, _testHelper.ExecuteScript("false || 0;"));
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

        #region Block and Scope

        [Test]
        public void Edge_Block_Empty()
        {
            var result = _testHelper.ExecuteScript("{} 1;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Edge_Block_VariableShadowing_Disallowed()
        {
            // 变量遮蔽不被允许，内层作用域不能重声明外层已有的变量
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var a = ""outer"";
{
  var a = ""inner"";
  a;
}
"));
            Assert.IsTrue(ex.Message.Contains("already declared in an outer scope"));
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
            Assert.AreEqual(-0.001, (double)result, 0.0001);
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
            // String indexer returns character as string
            var result = _testHelper.ExecuteScript("\"hello\"[0];");
            Assert.AreEqual("h", result);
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
            var result = _testHelper.ExecuteScript("1 + 2.0;");
            Assert.AreEqual(3.0, (double)result, 0.001);
        }

        #endregion
    }
}