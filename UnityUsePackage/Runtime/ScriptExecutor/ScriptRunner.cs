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
            // 注入参数
            var (injectedScript, _) = ScriptParameterHelper.InjectParameters(script, args ?? new Dictionary<string, object>());

            try
            {
                // 词法分析
                var lexer = new Lexer(injectedScript);
                var tokens = lexer.Tokenize();

                // 语法分析
                var parser = new Parser(tokens);
                var parseResult = parser.ParseWithErrors();

                if (parseResult.HasErrors)
                {
                    var firstError = parseResult.Errors[0];
                    return ScriptResult.Fail(firstError.line, firstError.column,
                        $"Parse error: {firstError.message}");
                }

                // 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(parseResult.Program);

                // 执行
                var executor = new Executor();
                return executor.Execute(parseResult.Program, injectedScript, contextObjectPath);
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