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
        /// UCMD 解析器实现
        /// </summary>
        public enum UcmdParserImplementation
        {
            /// <summary>手写递归下降解析器</summary>
            Legacy,
            /// <summary>ANTLR4 生成的解析器（产出相同 AST）</summary>
            Antlr,
        }

        /// <summary>
        /// 选择脚本解析器实现。默认 ANTLR（Editor 与 Player 均适用）；如需回退旧解析器，
        /// 在启动时（如 RuntimeInitializeOnLoadMethod 或首帧前）将此静态属性设为 Legacy。
        /// 注意：UCMD 脚本内无法修改该静态字段（静态字段赋值会被当作 StaticMemberReference 忽略）。
        /// </summary>
        public static UcmdParserImplementation ParserImplementation = UcmdParserImplementation.Antlr;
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

            try
            {
                // 注入参数（放在 try 内：注入失败时变成结构化脚本错误而非逃逸）
                var (injectedScript, _) = ScriptParameterHelper.InjectParameters(script, args ?? new Dictionary<string, object>());

                // 默认 null（引用类型语义不变）；所有分支都会在解析后覆盖
                Ast.Program program = null!;

                if (ParserImplementation == UcmdParserImplementation.Antlr)
                {
                    // ANTLR 词法/语法分析
                    var (antlrProgram, antlrErrors) = Antlr.AntlrDriver.Parse(injectedScript);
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
                }
                else
                {
                    // 旧手写词法/语法分析
                    var lexer = new Lexer(injectedScript);
                    var tokens = lexer.Tokenize();
                    var parser = new Parser(tokens);
                    var parseResult = parser.ParseWithErrors();

                    if (parseResult.HasErrors)
                    {
                        var firstError = parseResult.Errors[0];
                        result = ScriptResult.Fail(firstError.line, firstError.column,
                            $"Parse error: {firstError.message}");
                        program = null!; // 解析失败，跳过执行
                    }
                    else
                    {
                        program = parseResult.Program;
                    }
                }

                // 解析失败（program 为 null）时跳过安全检查与执行，result 已置为 Fail
                if (program != null)
                {
                    // 安全检查
                    var safetyChecker = new SafetyChecker();
                    safetyChecker.Check(program);

                    // 执行
                    var executor = new Executor();
                    result = executor.Execute(program, injectedScript, contextObjectPath);
                }
            }
            catch (ScriptParseException ex)
            {
                result = ScriptResult.Fail(ex.Line, ex.Column, $"Parse error: {ex.Message}");
            }
            catch (ScriptSafetyException ex)
            {
                result = ScriptResult.Fail(ex.Line, ex.Column, $"Safety violation: {ex.Message}");
            }
            catch (Exception ex)
            {
                result = ScriptResult.Fail(0, 0, $"Error: {ex.Message}");
            }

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