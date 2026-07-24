using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
    /// <summary>
    /// ANTLR-only 放松语法的执行测试（char 字面量、插值格式说明符）。
    /// 这些语法 legacy 解析器拒绝，因此不能用 TestHelper.ExecuteScript
    /// （它要求 legacy 同样接受），直接用 AntlrDriver 解析后执行。
    /// </summary>
    [TestFixture]
    public class ExecutorRelaxedSyntaxTests
    {
        private static object ExecuteAntlr(string source)
        {
            var (program, errors) = AntlrDriver.Parse(source);
            Assert.That(errors, Is.Empty, "ANTLR parse should succeed");
            var result = new Executor().Execute(program!);
            if (!result.success)
                Assert.Fail($"Script failed: {result.error?.message}");
            return result.result?.return_value!;
        }

        #region char 字面量

        [Test]
        public void CharLiteral_BasicValue()
        {
            var value = ExecuteAntlr("var c = 'x'; c;");
            Assert.That(value, Is.EqualTo('x'));
        }

        [Test]
        public void CharLiteral_EscapeSequence()
        {
            var value = ExecuteAntlr("var c = '\\n'; c;");
            Assert.That(value, Is.EqualTo('\n'));
        }

        [Test]
        public void CharLiteral_StringSplit()
        {
            // agent 反馈的真实场景："a,b".Split(',')
            var value = ExecuteAntlr("\"a,b,c\".Split(',').Length;");
            Assert.That(value, Is.EqualTo(3));
        }

        [Test]
        public void CharLiteral_SplitThenJoin()
        {
            var value = ExecuteAntlr("string.Join(\"|\", \"a,b\".Split(','));");
            Assert.That(value, Is.EqualTo("a|b"));
        }

        #endregion

        #region 插值格式说明符

        [Test]
        public void InterpFormat_NumericFormat()
        {
            var value = ExecuteAntlr("var x = 3.14159; $\"x={x:F2}\";");
            Assert.That(value, Is.EqualTo("x=3.14"));
        }

        [Test]
        public void InterpFormat_CustomFormat()
        {
            var value = ExecuteAntlr("var x = 3.14159; $\"x={x:0.00}\";");
            Assert.That(value, Is.EqualTo("x=3.14"));
        }

        [Test]
        public void InterpFormat_Alignment()
        {
            var value = ExecuteAntlr("var x = 42; $\"[{x,5}]\";");
            Assert.That(value, Is.EqualTo("[   42]"));
        }

        [Test]
        public void InterpFormat_NegativeAlignmentWithFormat()
        {
            var value = ExecuteAntlr("var x = 3.14159; $\"[{x,-8:F1}]\";");
            Assert.That(value, Is.EqualTo("[3.1     ]"));
        }

        [Test]
        public void InterpFormat_EscapedBracesAroundHole()
        {
            // 注意 UCMD 与 C# 的既有差异：'{{' 转义为 '{'，但单个 '}' 直接是字面量
            //（没有 '}}' 转义，与 legacy 行为保持一致），因此尾部输出 '}}' 两个字符。
            var value = ExecuteAntlr("var x = 3.7; $\"{{{x:F0}}}\";");
            Assert.That(value, Is.EqualTo("{4}}"));
        }

        [Test]
        public void InterpFormat_MixedTextAndMultipleHoles()
        {
            var value = ExecuteAntlr(
                "var name = \"cube\"; var count = 3; $\"created {count,2} x {name}!\";");
            Assert.That(value, Is.EqualTo("created  3 x cube!"));
        }

        #endregion
    }
}
