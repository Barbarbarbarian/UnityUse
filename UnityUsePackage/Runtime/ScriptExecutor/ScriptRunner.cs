using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 高层脚本执行入口，提供简单的 DoFile/DoString API。
    /// 适用于 InGameDebugConsole 等人工调用场景。
    /// </summary>
    public static class ScriptRunner
    {
        /// <summary>
        /// 加载并执行脚本文件
        /// </summary>
        /// <param name="path">脚本路径。支持绝对路径或 StreamingAssets 下的相对路径</param>
        /// <param name="args">注入参数（覆盖 @param 默认值）</param>
        /// <param name="contextObjectPath">上下文物体路径（可选，使脚本中可访问 gameObject/transform）</param>
        /// <returns>执行结果</returns>
        public static ScriptResult DoFile(string path, Dictionary<string, object> args = null, string contextObjectPath = null)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return ScriptResult.Fail(0, 0, "Script path is empty");
            }

            var fullPath = ResolvePath(path);
            if (!File.Exists(fullPath))
            {
                return ScriptResult.Fail(0, 0, $"Script file not found: {fullPath}");
            }

            string script;
            try
            {
                script = File.ReadAllText(fullPath);
            }
            catch (Exception ex)
            {
                return ScriptResult.Fail(0, 0, $"Failed to read script file: {ex.Message}");
            }

            return ExecuteInternal(script, args, contextObjectPath);
        }

        /// <summary>
        /// 执行脚本文本
        /// </summary>
        /// <param name="script">脚本内容</param>
        /// <param name="args">注入参数（覆盖 @param 默认值）</param>
        /// <param name="contextObjectPath">上下文物体路径（可选）</param>
        /// <returns>执行结果</returns>
        public static ScriptResult DoString(string script, Dictionary<string, object> args = null, string contextObjectPath = null)
        {
            if (string.IsNullOrEmpty(script))
            {
                return ScriptResult.Fail(0, 0, "Script is empty");
            }

            return ExecuteInternal(script, args, contextObjectPath);
        }

        /// <summary>
        /// 解析文件路径：绝对路径直接使用，相对路径基于 StreamingAssets
        /// </summary>
        private static string ResolvePath(string path)
        {
            if (Path.IsPathRooted(path))
            {
                return path;
            }

            return Path.Combine(Application.streamingAssetsPath, path);
        }

        private static ScriptResult ExecuteInternal(string script, Dictionary<string, object> args, string contextObjectPath)
        {
            // 防御性初始化：旧版 Unity 编译器（C# 9）的确定性赋值分析无法推断
            // "program == null 时 result 必已赋值" 的不变量，会报 CS0165；
            // 正常执行路径（解析成功/失败/异常）总会覆盖此默认值。
            ScriptResult result = ScriptResult.Fail(0, 0, "Unknown error");
            // NU-115：执行器提升到方法级——收尾时取 LastContext 的运行期提示；
            // 解析错误同样留存（收尾时喂定向提示）
            Executor executor = null;
            List<Antlr.AntlrParseError> antlrErrors = null;

            try
            {
                // 注入参数（放在 try 内：注入失败时变成结构化脚本错误而非逃逸）
                var (injectedScript, _) = ScriptParameterHelper.InjectParameters(script, args ?? new Dictionary<string, object>());

                // 防御性 null 初始化：C# 9 确定性赋值分析推不出"else 分支必赋值"
                Ast.Program program;

                // ANTLR 词法/语法分析（2026-08 起唯一前端，旧手写解析器已删除）
                var (antlrProgram, parseErrors) = Antlr.AntlrDriver.Parse(injectedScript);
                antlrErrors = parseErrors;
                if (antlrErrors.Count > 0)
                {
                    var firstError = antlrErrors[0];
                    result = ScriptResult.Fail(firstError.Line, firstError.Column,
                        $"Parse error: {firstError.Message}");
                    program = null!; // 解析失败，跳过执行
                }
                else
                {
                    program = antlrProgram!;
                }

                // 解析失败（program 为 null）时跳过安全检查与执行，result 已置为 Fail
                if (program != null)
                {
                    // 安全检查
                    var safetyChecker = new SafetyChecker();
                    safetyChecker.Check(program);

                    // 执行
                    executor = new Executor();
                    result = executor.Execute(program, injectedScript, contextObjectPath);
                }
            }
            catch (ScriptSafetyException ex)
            {
                result = ScriptResult.Fail(ex.Line, ex.Column, $"Safety violation: {ex.Message}");
            }
            catch (Exception ex)
            {
                result = ScriptResult.Fail(0, 0, $"Error: {ex.Message}");
            }

            // NU-115 Player/C# 宿主通道：静态预扫 + 解析失败定向 + 运行期提示汇总进
            // ScriptResult.llm_hints（此前 Player 的 execute 响应完全丢弃 hints；解析
            // 失败路径 executor 为 null，只有静态 + 定向提示）。返回前过统一策略
            //（×N 去重/会话抑制/排序/上限）
            result.llm_hints = LlmHintChecker.Check(script);
            if (antlrErrors != null && antlrErrors.Count > 0)
                LlmHintChecker.ApplyParseFailureHints(result.llm_hints, script, antlrErrors);
            if (executor?.LastContext?.RuntimeHints.Count > 0)
                result.llm_hints.AddRange(executor.LastContext.RuntimeHints);
            HintPipeline.Apply(result.llm_hints);

            // 失败时打到 Unity 日志（get_logs 只捕获 UnityEngine.Debug 输出）：
            // 否则脚本解析/运行失败对 get_logs 完全静默，无法判断脚本是否执行、卡在哪一行。
            LogFailureIfNeeded(result);

            return result;
        }

        /// <summary>
        /// 脚本失败时输出错误到 Unity 日志，使 get_logs 可见。
        /// 不改变返回契约，UcmdBehaviour 等消费者不受影响。
        /// </summary>
        private static void LogFailureIfNeeded(ScriptResult result)
        {
            if (result == null || result.success || result.error == null) return;

            var err = result.error;
            var loc = err.line > 0 ? $" L{err.line}" : "";
            var msg = $"[UCMD] Script failed{loc}: {err.message}";
            if (!string.IsNullOrEmpty(err.stack_trace))
                msg += $"\n{err.stack_trace}";
            Debug.LogError(msg);
        }
    }
}