#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test
{
    /// <summary>
    /// Executor 与 SteppableExecutor 的一致性测试：同一份脚本语料，分别用
    /// Executor.Execute（递归遍历）和 SteppableExecutor.Initialize + RunToCompletion
    /// （语句级状态机）跑完，断言 success / 错误消息 / return_value / output 完全一致。
    ///
    /// 动机：两个执行器共享表达式求值（ExecutorBase），但语句控制流是两份独立实现
    /// （SteppableExecutor 1374 行状态机 vs Executor 递归），且已有一处文档化的分叉
    /// （try/catch/finally 语义，见 AGENTS.md 与 CSharpCompatibility.md §15）。
    /// 本测试是防漂移护栏：新增 AST 节点或语句语义改动若只同步了一个执行器，会在这里被抓到。
    ///
    /// 已知例外（try/finally）单独成测试：TryFinally_* 系列按"当前各自行为"断言，
    /// 任何一个执行器的行为变化都会显式触发，而不是被跨比较默默吞掉。
    ///
    /// 约束：语料必须确定性（无 Unity 对象/Time/随机依赖），AntlrTestRunner 只支持
    /// 无参 [Test]，因此主测试为"全量跑 + 差异聚合报告"而非逐用例断言。
    /// </summary>
    [TestFixture]
    public class ExecutorConsistencyTests
    {
        /// <summary>一致性语料：(名称, 脚本)。错误用例与成功用例混合。</summary>
        private static readonly (string name, string script)[] Corpus =
        {
            // ── 表达式层（理论上共享，顺带回归）──
            ("arithmetic_precedence", "return 1 + 2 * 3 - 4 / 2;"),
            ("parenthesized", "return (1 + 2) * (3 - 1);"),
            ("string_concat", "var s = \"ab\" + 1; return s;"),
            ("string_methods", "return \"Hello\".ToUpper().Substring(1, 2);"),
            ("ternary", "return 3 > 2 ? \"yes\" : \"no\";"),
            ("null_coalescing", "var s = null; var v = s ?? \"def\"; return v;"),
            ("truthiness_positions", "if (0) { return \"zero\"; } else if (\"x\") { return \"str\"; } return \"none\";"),
            ("static_method_call", "return System.Math.Max(3, 7) + System.Math.Min(1, 2);"),
            ("short_circuit_avoids_error", "return false && (1 / 0 == 0);"),

            // ── 语句层（双实现的真实分叉面）──
            ("compound_assignment", "var x = 10; x += 5; x -= 3; x *= 2; return x;"),
            ("for_loop", "var t = 0; for (var i = 0; i < 10; i++) { t += i; } return t;"),
            ("for_break_continue", "var t = 0; for (var i = 0; i < 10; i++) { if (i % 2 == 0) continue; if (i > 7) break; t += i; } return t;"),
            ("while_loop", "var n = 0; var x = 1; while (n < 5) { x *= 2; n++; } return x;"),
            ("foreach_array", "var s = 0; foreach (var v in new int[] { 1, 2, 3, 4 }) { s += v; } return s;"),
            ("foreach_typed_mismatch", "var l = new List<string>(); l.Add(\"x\"); foreach (Transform c in l) { } return 1;"),
            ("foreach_list", "var l = new List<int>(); l.Add(10); l.Add(20); var s = 0; foreach (var v in l) { s += v; } return s;"),
            ("nested_loops_with_if", "var s = 0; for (var i = 0; i < 3; i++) { for (var j = 0; j < 3; j++) { if (j == i) { s += 1; } } } return s;"),
            ("array_index_assign", "var a = new int[3]; a[0] = 5; a[2] = 7; return a[0] + a[2];"),
            ("dictionary_ops", "var d = new Dictionary<string, int>(); d[\"x\"] = 1; d[\"y\"] = 2; return d[\"x\"] + d[\"y\"];"),
            ("object_literal_access", "var o = new { x = 1, y = \"s\" }; return o.x + o.y.Length;"),
            ("typed_declarations", "var a = 1; int b = 2; string c = \"s\"; return a + b + c.Length;"),
            ("last_expression_value", "var q = 5; q + 1;"),

            // ── 函数 ──
            ("function_def_call", "int Add(int a, int b) { return a + b; } return Add(2, 3);"),
            ("function_recursion", "int Fib(int n) { if (n < 2) { return n; } return Fib(n - 1) + Fib(n - 2); } return Fib(10);"),
            ("function_forward_ref", "return Later(); int Later() { return 42; }"),

            // ── using / LINQ（注意：UCMD 不支持 lambda，见 ScriptLanguage.md；只用无参 LINQ）──
            ("using_directive", "using System.Text; var sb = new StringBuilder(); sb.Append(\"ab\"); sb.Append(\"cd\"); return sb.ToString();"),
            ("linq_parameterless", "using System.Linq; var a = new int[] { 5, 1, 4, 2 }; return a.Count() + a.First() + a.Last();"),
            ("loop_filter_linq_style", "var s = 0; foreach (var v in new int[] { 5, 1, 4, 2 }) { if (v > 2) { s += v; } } return s;"),

            // ── 输出 builtin ──
            ("output_builtins", "print(\"p1\"); log(\"l1\"); warn(\"w1\"); error(\"e1\"); return 1;"),

            // ── 错误路径（两边都必须以相同方式失败）──
            ("err_divide_by_zero", "var z = 0; return 1 / z;"),
            ("err_undefined_variable", "return nope + 1;"),
            ("err_undefined_function", "return Nope(1);"),
            ("err_null_member", "string s = null; return s.Length;"),
        };

        [Test]
        public void ExecutorAndSteppable_ProduceIdenticalResults()
        {
            // output_builtins 语料的 warn("w1")/error("e1") 会双写到 Unity 控制台（两个执行器各跑一次）：
            // 正式 Test Runner 下 Error 级日志不 Expect 会判测试失败；AntlrTestRunner 无 log scope，
            // Expect 抛 "No log scope is available"——防御性包裹，两边兼容（同 Wrapper 退场测试的模式）。
            // ⚠️ 注册顺序必须严格等于到达顺序（UTF 的期望日志队列是 FIFO）：语料先经 Executor 再经
            // Steppable 执行，各产出一组 w1→e1；按类型分组注册会让 Error 命中非队首期望，
            // 以 "arrived out of order" 判失败（且该失败不打控制台日志，只出现在测试结果里）
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, "w1");
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "e1");
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, "w1");
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "e1");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { /* 无 log scope（自定义 runner）——不需要日志断言 */ }

            var divergences = new List<string>();

            foreach (var (name, script) in Corpus)
            {
                var viaExecutor = RunViaExecutor(script);
                var viaSteppable = RunViaSteppable(script);

                var diffs = new List<string>();

                if (viaExecutor.success != viaSteppable.success)
                    diffs.Add($"success: executor={viaExecutor.success} steppable={viaSteppable.success}");

                var msgA = NormalizeError(viaExecutor.error);
                var msgB = NormalizeError(viaSteppable.error);
                if (!string.Equals(msgA, msgB, StringComparison.Ordinal))
                    diffs.Add($"error: executor=\"{msgA}\" steppable=\"{msgB}\"");

                if (!ValuesEqual(viaExecutor.returnValue, viaSteppable.returnValue))
                    diffs.Add($"return_value: executor={Describe(viaExecutor.returnValue)} steppable={Describe(viaSteppable.returnValue)}");

                if (!OutputEquals(viaExecutor.output, viaSteppable.output))
                    diffs.Add($"output: executor=[{string.Join(" | ", viaExecutor.output)}] steppable=[{string.Join(" | ", viaSteppable.output)}]");

                if (diffs.Count > 0)
                    divergences.Add($"[{name}] {script}\n    " + string.Join("\n    ", diffs));
            }

            Assert.IsEmpty(divergences,
                $"{divergences.Count}/{Corpus.Length} 个语料在两个执行器间出现分歧（新增 AST 节点或语句语义改动只同步了一个执行器？）:\n\n" +
                string.Join("\n\n", divergences));
        }

        // ── try/finally：文档化的已知分叉（AGENTS.md / CSharpCompatibility.md §15）──
        // 主 Executor 的 finally 在正常完成/异常/控制流穿透三条路径都执行；
        // SteppableExecutor 把 try 块整体原子执行。以下按"当前各自行为"显式断言，
        // 任何一边变化都会失败并暴露——包括未来把分叉修齐的那天（届时改断言即可）。

        [Test]
        public void TryFinally_NormalCompletion_BothExecutors()
        {
            const string script = "var r = 0; try { r = 1; } finally { r = 2; } return r;";
            Assert.AreEqual(2, RunViaExecutor(script).returnValue, "Executor: 正常路径 finally 应执行");
            Assert.AreEqual(2, RunViaSteppable(script).returnValue, "Steppable: 正常路径 finally 应执行");
        }

        [Test]
        public void TryFinally_OutputSideEffect_BothExecutors()
        {
            const string script = "var r = 0; try { r = 1; } finally { print(\"fin\"); } return r;";
            var a = RunViaExecutor(script);
            var b = RunViaSteppable(script);
            Assert.IsTrue(a.success);
            Assert.IsTrue(b.success);
            CollectionAssert.AreEqual(new[] { "fin" }, a.output, "Executor: finally 内的输出可见");
            CollectionAssert.AreEqual(new[] { "fin" }, b.output, "Steppable: finally 内的输出可见");
        }

        [Test]
        public void TryFinally_ErrorInBody_BothExecutorsFail()
        {
            // 异常不被捕获（catch 降级），两边的失败是分叉最少的公共断言；
            // finally-on-error 的可观察差异（如内部副作用）刻意不做跨比较
            const string script = "var r = 0; try { var z = 0; r = 5 / z; } finally { r = 99; } return r;";
            Assert.IsFalse(RunViaExecutor(script).success, "Executor: try 体内异常应使脚本失败（catch 已降级）");
            Assert.IsFalse(RunViaSteppable(script).success, "Steppable: try 体内异常应使脚本失败");
        }

        // ── 双跑通道 ──

        private sealed class RunOutcome
        {
            public bool success;
            public string? error;
            public object? returnValue;
            public List<string> output = new();
        }

        private static RunOutcome RunViaExecutor(string script)
        {
            var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(script);
            Assert.AreEqual(0, errors.Count, $"语料本身应可解析: {errors.FirstOrDefault()}");
            var executor = new Executor();
            var result = executor.Execute(program!);
            return new RunOutcome
            {
                success = result.success,
                error = result.error?.message,
                returnValue = result.result?.return_value,
                output = result.result?.output ?? new List<string>(),
            };
        }

        private static RunOutcome RunViaSteppable(string script)
        {
            var steppable = new SteppableExecutor();
            Assert.IsTrue(steppable.Initialize(script), "Steppable Initialize 失败（解析/安全检查不过）");
            var result = steppable.RunToCompletion();
            return new RunOutcome
            {
                success = !result.HasError,
                error = result.ErrorMessage,
                // RunToCompletion 的 ReturnValue 只在最后一步带出，统一从共享上下文取
                returnValue = steppable.Context.Result.return_value,
                output = steppable.Context.Result.output ?? new List<string>(),
            };
        }

        // ── 比较辅助（容错但保守：数值按 double 比，其余严格）──

        private static string? NormalizeError(string? message)
        {
            // Executor 的 generic-exception 路径加 "Runtime error: " 前缀，Steppable 同款；
            // 归一后比较，其他任何文本差异都算分叉
            const string Prefix = "Runtime error: ";
            if (message != null && message.StartsWith(Prefix, StringComparison.Ordinal))
                return message[Prefix.Length..];
            return message;
        }

        private static bool ValuesEqual(object? a, object? b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a is bool || b is bool) return a.Equals(b);
            if (IsNumeric(a) && IsNumeric(b))
                return Convert.ToDouble(a).Equals(Convert.ToDouble(b));
            if (a is string || b is string)
                return string.Equals(a.ToString(), b.ToString(), StringComparison.Ordinal);
            return a.Equals(b);
        }

        private static bool IsNumeric(object v) =>
            v is int or long or short or byte or float or double or decimal;

        private static bool OutputEquals(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static string Describe(object? v) => v == null ? "null" : $"{v} ({v.GetType().Name})";
    }
}
