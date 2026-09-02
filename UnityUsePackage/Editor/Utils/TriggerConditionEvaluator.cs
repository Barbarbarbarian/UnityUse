#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// 条件表达式求值：表达式包成 "return (expr);" 脚本，登记时 parse + SafetyChecker 一次并缓存 AST，
    /// 每帧只跑 Executor（不做每帧 DoString）。直接调 Executor 会绕过 ScriptRunner 内置的安全检查，
    /// 所以 Build 里必须补 SafetyChecker.Check。
    /// AST 不可序列化：域重载后缓存丢失，Evaluate 按源码懒重建，失败抛异常（管理器终结规则）。
    /// </summary>
    internal static class TriggerConditionEvaluator
    {
        private static readonly Dictionary<string, Program> _cache = new();
        private static readonly TruthinessProbe _probe = new();

        /// <summary>校验表达式（parse + safety），失败抛 TriggerRuleException。登记与域重载恢复时调用。</summary>
        internal static void Validate(string? expr)
        {
            if (string.IsNullOrWhiteSpace(expr))
                throw new TriggerRuleException("condition trigger requires a non-empty 'expr' (UCMD bool expression)");
            Build(expr!);
        }

        /// <summary>求值并按 truthiness 判定。求值失败抛异常（由调用方终结规则，防止每帧刷错）。</summary>
        internal static bool Evaluate(string ruleId, string expr)
        {
            if (!_cache.TryGetValue(ruleId, out var program))
            {
                program = Build(expr);
                _cache[ruleId] = program;
            }

            var result = new Executor().Execute(program);
            if (!result.success)
                throw new TriggerRuleException(
                    $"condition evaluation failed: {result.error?.message ?? "unknown error"}");

            return _probe.IsTrue(result.result?.return_value);
        }

        /// <summary>规则移除时同步清缓存。</summary>
        internal static void Invalidate(string ruleId) => _cache.Remove(ruleId);

        internal static void ClearCache() => _cache.Clear();

        /// <summary>测试用：直接求值一个表达式（不复用缓存）。</summary>
        internal static bool EvaluateForTest(string expr) =>
            Evaluate("test_" + Guid.NewGuid().ToString("N"), expr);

        private static Program Build(string expr)
        {
            var source = $"return ({expr});";
            var (program, errors) = AntlrDriver.Parse(source);
            if (errors.Count > 0)
            {
                var e = errors[0];
                throw new TriggerRuleException($"condition parse error at L{e.Line}: {e.Message}");
            }

            try
            {
                new SafetyChecker().Check(program!);
            }
            catch (Exception ex)
            {
                throw new TriggerRuleException($"condition safety violation: {ex.Message}");
            }

            return program!;
        }

        /// <summary>
        /// 真值探针：ExecutorBase 的 Truthiness 是 protected（规则见 ExecutorBase.Helper.cs），
        /// 子类化取用，避免在 Editor 侧复制规则导致语义漂移。
        /// </summary>
        private sealed class TruthinessProbe : ExecutorBase
        {
            protected override Action<Statement> ExecuteStatementForCall => _ => { };

            public bool IsTrue(object? value) => IsTruthy(value!);
        }
    }
}
