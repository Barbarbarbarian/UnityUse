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
        /// 选择脚本解析器实现。Editor 默认 ANTLR；Player 在 IL2CPP 验证完成前默认 Legacy。
        /// 可在运行前修改此静态属性覆盖默认值。
        /// </summary>
        public static UcmdParserImplementation ParserImplementation =
#if UNITY_EDITOR
            UcmdParserImplementation.Antlr;
#else
            UcmdParserImplementation.Legacy;
#endif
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
            // 注入参数
            var (injectedScript, _) = ScriptParameterHelper.InjectParameters(script, args ?? new Dictionary<string, object>());

            try
            {
                Ast.Program program;

                if (ParserImplementation == UcmdParserImplementation.Antlr)
                {
                    // ANTLR 词法/语法分析
                    var (antlrProgram, antlrErrors) = Antlr.AntlrDriver.Parse(injectedScript);
                    if (antlrErrors.Count > 0)
                    {
                        var firstError = antlrErrors[0];
                        return ScriptResult.Fail(firstError.Line, firstError.Column,
                            $"Parse error: {firstError.Message}");
                    }

                    program = antlrProgram!;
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
                        return ScriptResult.Fail(firstError.line, firstError.column,
                            $"Parse error: {firstError.message}");
                    }

                    program = parseResult.Program;
                }

                // 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 执行
                var executor = new Executor();
                return executor.Execute(program, injectedScript, contextObjectPath);
            }
            catch (ScriptParseException ex)
            {
                return ScriptResult.Fail(ex.Line, ex.Column, $"Parse error: {ex.Message}");
            }
            catch (ScriptSafetyException ex)
            {
                return ScriptResult.Fail(ex.Line, ex.Column, $"Safety violation: {ex.Message}");
            }
            catch (Exception ex)
            {
                return ScriptResult.Fail(0, 0, $"Error: {ex.Message}");
            }
        }
    }
}