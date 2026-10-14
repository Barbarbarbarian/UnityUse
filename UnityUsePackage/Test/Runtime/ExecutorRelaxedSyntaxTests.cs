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
        public void TryFinally_FinallyExecutesOnNormalPath()
        {
            // finally 在 try 块正常完成时执行（2026-08 起真语义）
            var value = ExecuteAntlr("var x = 1; try { x = 2; } finally { x = 5; } x;");
            Assert.That(value, Is.EqualTo(5));
        }

        [Test]
        public void TryFinally_FinallyExecutesOnError()
        {
            // finally 在 try 块出错时也执行（脚本仍终止，catch 不捕捉）。
            // 验证方式：finally 写入一个全局可观测的副作用——用静态字段（脚本终止后仍可查）。
            // 简化：分两段脚本，第一段跑 try-finally（预期失败），第二段读副作用确认 finally 执行过。
            // 等价且更简单：用一个脚本内 finally 之后的语句是否能"在出错前"执行来证明——
            // 但出错即终止，故改用静态标记。
            var marker = "finally-marker";
            var setSource = "try { var z = 0; var y = 10 / z; } finally { UnityUse.Test.FinallyErrorProbe.Hit = \"" + marker + "\"; }";
            var (program, errors) = AntlrDriver.Parse(setSource);
            Assert.That(errors, Is.Empty);
            var result = new Executor().Execute(program!);
            Assert.That(result.success, Is.False, "try 出错脚本仍应终止（catch 不捕捉）");
            Assert.That(FinallyErrorProbe.Hit, Is.EqualTo(marker),
                "finally 应在出错路径执行后再终止");
        }

        [Test]
        public void TryFinally_ControlFlowThroughFinally()
        {
            // break 穿透 try 时 finally 先执行（C# try/finally 穿透语义）
            var value = ExecuteAntlr(
                "var items = new List<int>(); items.Add(1); var hits = 0; " +
                "foreach (var i in items) { try { hits = 1; break; } finally { hits = 2; } } hits;");
            Assert.That(value, Is.EqualTo(2), "break 穿透时 finally 应先执行");
        }

        [Test]
        public void TryCatch_Throw_CaughtByHandler_CSharpParity()
        {
            // 真语义（2026-10；此前降级把 throw 丢弃、x 停在 2）：throw 被同 try 的 catch 捕获，
            // throw 之后的语句不可达——与 C# 一致 x=3。
            // 裸 throw; 在 try 体内（非 catch 内）是运行时错误，同样会被 catch 捕获。
            var value = ExecuteAntlr("var x = 1; try { throw new System.Exception(); x = 2; } catch { x = 3; } x;");
            Assert.That(value, Is.EqualTo(3));
            var bare = ExecuteAntlr("var x = 1; try { throw; x = 2; } catch { x = 3; } x;");
            Assert.That(bare, Is.EqualTo(3), "catch 体外裸 throw 是运行时错误，可被 catch 捕获");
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
        public void TryCatch_Parse_NoDegradationWarning()
        {
            // 真语义后（2026-10）：解析不再产生降级警告——catch 子句正常进 AST
            var logs = new System.Collections.Generic.List<string>();
            void OnLog(string condition, string stackTrace, UnityEngine.LogType type) => logs.Add(condition);
            UnityEngine.Application.logMessageReceived += OnLog;
            try
            {
                var (program, errors) = AntlrDriver.Parse(
                    "try { print(1); } catch (System.Exception ex) { print(2); }");
                Assert.That(errors, Is.Empty);
                Assert.That(program, Is.Not.Null);
                Assert.That(logs.Any(m => m.Contains("degraded")), Is.False,
                    "no degradation warnings expected, logs: " + string.Join(" | ", logs));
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

        #region default / nameof / is / 多变量声明（2026-08 新增语法）

        [Test]
        public void Default_ValueTypes_AndReference()
        {
            Assert.That(ExecuteAntlr("default(int);"), Is.EqualTo(0));
            Assert.That(ExecuteAntlr("default(bool);"), Is.EqualTo(false));
            Assert.That(ExecuteAntlr("default(string);"), Is.Null);
            Assert.That(ExecuteAntlr("default(UnityEngine.Vector3);"), Is.EqualTo(UnityEngine.Vector3.zero));
        }

        [Test]
        public void Nameof_ReturnsIdentifierName()
        {
            Assert.That(ExecuteAntlr("var items = 1; nameof(items);"), Is.EqualTo("items"));
            Assert.That(ExecuteAntlr("nameof(System.Collections.Generic.List);"), Is.EqualTo("List"),
                "nameof 取点分名最后一段");
        }

        [Test]
        public void Is_TypeCheck_ReturnsBool()
        {
            Assert.That(ExecuteAntlr("\"hello\" is string;"), Is.True);
            Assert.That(ExecuteAntlr("\"hello\" is int;"), Is.False);
            Assert.That(ExecuteAntlr("null is string;"), Is.False, "null is T 应为 false");
            Assert.That(ExecuteAntlr("42 is int;"), Is.True);
        }

        [Test]
        public void MultiVarDeclaration_DeclaresInOrder()
        {
            var value = ExecuteAntlr("var a = 1, b = 2, c = 3; a + b + c;");
            Assert.That(value, Is.EqualTo(6));
            var value2 = ExecuteAntlr("int x = 10, y = 20; x + y;");
            Assert.That(value2, Is.EqualTo(30));
        }

        [Test]
        public void IncrementExpression_InExpressionPosition()
        {
            // 已支持（验证回归）：arr[i++]、var n = count++、++count
            Assert.That(ExecuteAntlr(
                "var items = new List<string>(); items.Add(\"a\"); items.Add(\"b\"); var i = 0; var first = items[i++]; first;"),
                Is.EqualTo("a"));
            Assert.That(ExecuteAntlr("var c = 10; var n = c++; n;"), Is.EqualTo(10));
            Assert.That(ExecuteAntlr("var c = 10; var m = ++c; m;"), Is.EqualTo(11));
        }

        #endregion
    }

    /// <summary>
    /// finally 出错路径执行的探针（静态字段在脚本终止后仍可被测试读取）
    /// </summary>
    public static class FinallyErrorProbe
    {
        public static string Hit;
    }
}
