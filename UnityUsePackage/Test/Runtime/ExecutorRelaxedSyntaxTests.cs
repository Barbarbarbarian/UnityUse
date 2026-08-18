using System.Linq;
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

        #region try-catch 降级（解析接受、语义降级）

        [Test]
        public void TryCatch_TryBodyExecutes_CatchIgnored()
        {
            // try 块按普通块执行；catch 永不执行
            var value = ExecuteAntlr("var x = 1; try { x = 2; } catch { x = 3; } x;");
            Assert.That(value, Is.EqualTo(2));
        }

        [Test]
        public void TryFinally_FinallyIgnored()
        {
            var value = ExecuteAntlr("var x = 1; try { x = 2; } finally { x = 5; } x;");
            Assert.That(value, Is.EqualTo(2));
        }

        [Test]
        public void TryCatch_ThrowDropped_ExecutionContinues()
        {
            // throw 被丢弃：try 体内 throw 之后的语句继续执行（降级语义）
            var value = ExecuteAntlr("var x = 1; try { throw; x = 2; } catch { x = 3; } x;");
            Assert.That(value, Is.EqualTo(2));
        }

        [Test]
        public void TryCatch_ExceptionInTryBody_TerminatesScript()
        {
            // 降级不等于捕捉：try 体内的真实运行时错误照样终止脚本（catch 不生效）
            var source = "var z = 0; var y = 10 / z; print(y);";
            var (program, errors) = AntlrDriver.Parse(source);
            Assert.That(errors, Is.Empty, "parse should succeed");
            var result = new Executor().Execute(program!);
            Assert.That(result.success, Is.False,
                "runtime exception inside a try body must terminate the script (degraded try-catch does not catch)");
        }

        [Test]
        public void TryCatch_ParseEmitsDegradationWarning()
        {
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, UnityEngine.LogType type) => logs.Add(condition);
            UnityEngine.Application.logMessageReceived += OnLog;
            try
            {
                var (program, errors) = AntlrDriver.Parse(
                    "try { print(1); } catch (System.Exception ex) { print(2); }");
                Assert.That(errors, Is.Empty);
                Assert.That(program, Is.Not.Null);
                Assert.That(logs.Any(m => m.Contains("try-catch") && m.Contains("degraded")), Is.True,
                    "parse should warn about degradation, logs: " + string.Join(" | ", logs));
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= OnLog;
            }
        }

        [Test]
        public void TryCatch_BareTryWithoutCatchOrFinally_Rejected()
        {
            var (program, errors) = AntlrDriver.Parse("try { print(1); }");
            Assert.That(errors, Is.Not.Empty,
                "'try' without catch/finally must stay a parse error (as in C#)");
            Assert.That(program, Is.Null);
        }

        #endregion
    }
}
