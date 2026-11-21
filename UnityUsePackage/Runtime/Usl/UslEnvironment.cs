#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.Runtime.Utils;
using UnityEngine;

namespace UnityUse.Usl
{
    /// <summary>
    /// 运行环境抽象：调度器保持纯 C#（可单测、可双宿主），时钟/激活查询/日志钩子由此提供。
    /// 时钟用 Stopwatch（编辑态/播放态/测试手动 Tick 全部确定）。
    /// </summary>
    internal interface IUslEnvironment : IDisposable
    {
        double NowSeconds();
        /// <summary>目标出现 = 解析成功且激活（SceneAddress 统一寻址，scene:/DDOL 可寻址）。</summary>
        bool IsTargetActive(string path);
        /// <summary>
        /// 登记驱动自写日志的原文（步骤回显行）：wait-until-log 轮询时精确排除这些行——
        /// 回显含过滤词原文，不排除则任何 wait-until-log 都立即自匹配（wait_failed 不可达）。
        /// log 动词的输出不经此登记，保持可匹配。
        /// </summary>
        void ExcludeLogFromWait(string message);
        bool LogContains(string filter, double sinceSeconds);
        /// <summary>
        /// wait-until-true 谓词求值（UCMD bool 表达式，§3.8 契约：严格 bool、只读、逐帧便宜）。
        /// 返回 false 且 error 非空 = 求值失败（编译错/类型非 bool/运行时异常）——与"假"严格区分。
        /// </summary>
        bool EvalCondition(string expr, out string? error);
    }

    /// <summary>每次运行创建：自起点捕获 Unity 日志（Editor/Player 同一实现），用完 Dispose。</summary>
    internal sealed class UslRunEnvironment : IUslEnvironment, IDisposable
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<(double t, string msg)> _logs = new();
        private readonly HashSet<string> _selfEchoes = new(System.StringComparer.Ordinal);
        private readonly object _logLock = new();

        private UslRunEnvironment()
        {
            Application.logMessageReceived += OnLog;
        }

        public static UslRunEnvironment Create() => new();

        public void Dispose()
        {
            Application.logMessageReceived -= OnLog;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            lock (_logLock)
            {
                _logs.Add((_clock.Elapsed.TotalSeconds, condition));
                if (_logs.Count > 2000) _logs.RemoveAt(0);   // 防跑飞（长跑脚本日志量大时丢最旧）
            }
        }

        public double NowSeconds() => _clock.Elapsed.TotalSeconds;

        public bool IsTargetActive(string path)
        {
            try
            {
                return SceneAddress.Resolve(path) is { activeInHierarchy: true };
            }
            catch
            {
                return false;   // 未知 scheme 等寻址异常：视为未出现（谓词不抛）
            }
        }

        /// <summary>步骤回显原文登记（调度器在 Debug.Log 前调用；逐字匹配——原文由调度器在同一调用点合成，无重建误差）。</summary>
        public void ExcludeLogFromWait(string message)
        {
            lock (_logLock)
            {
                _selfEchoes.Add(message);
            }
        }

        public bool LogContains(string filter, double sinceSeconds)
        {
            lock (_logLock)
            {
                for (var i = _logs.Count - 1; i >= 0; i--)
                {
                    if (_logs[i].t < sinceSeconds) break;
                    if (_selfEchoes.Contains(_logs[i].msg)) continue;   // 驱动自回显不进匹配面
                    if (_logs[i].msg.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        // ── wait-until-true 谓词求值（Runtime 版 TriggerConditionEvaluator 同款手法） ──

        private readonly Dictionary<string, UnityUse.ScriptExecutor.Ast.Program> _exprCache = new();

        public bool EvalCondition(string expr, out string? error)
        {
            error = null;
            try
            {
                if (!_exprCache.TryGetValue(expr, out var program))
                {
                    // 包成 return 语句 → 复用整程序解析管线（词法/语法/安全检查一次完成，按源码缓存）
                    var (parsed, parseErrors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
                        "return (" + expr + ");");
                    if (parseErrors.Count > 0)
                    {
                        error = "expression parse error: " + parseErrors[0].Message;
                        return false;
                    }
                    new UnityUse.ScriptExecutor.SafetyChecker().Check(parsed!);
                    program = parsed!;
                    _exprCache[expr] = program;
                }

                var executor = new UnityUse.ScriptExecutor.Executor();
                var run = executor.Execute(program);
                if (!run.success)
                {
                    error = run.error != null ? run.error.message : "evaluation failed";
                    return false;
                }
                var result = run.result?.return_value;
                if (result is bool b) return b;   // §3.8：严格 bool，不做真值判断
                error = $"expression must be bool, got {(result == null ? "null" : result.GetType().Name)}";
                return false;
            }
            catch (UnityUse.ScriptExecutor.ScriptSafetyException ex)
            {
                error = "safety violation: " + ex.Message;
                return false;
            }
            catch (UnityUse.ScriptExecutor.ScriptRuntimeException ex)
            {
                error = $"evaluation error at line {ex.Line}: {ex.Message}";
                return false;
            }
            catch (Exception ex)
            {
                error = "evaluation error: " + ex.Message;
                return false;
            }
        }
    }
}
