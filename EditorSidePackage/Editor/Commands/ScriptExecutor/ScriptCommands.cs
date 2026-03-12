using System;
using System.Collections.Generic;
using UnityEngine;
using UnityMcp.Editor.Commands.ScriptExecutor.Ast;
using UnityMcp.Editor.Commands.ScriptExecutor.Models;

namespace UnityMcp.Editor.Commands.ScriptExecutor
{
    /// <summary>
    /// 脚本执行命令入口
    /// </summary>
    public static class ScriptCommands
    {
        /// <summary>
        /// 执行脚本命令
        /// </summary>
        public static ExecuteScriptResult ExecuteScript(string? parametersJson)
        {
            string script = "";
            string? contextObjectPath = null;

            // 解析参数
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonUtility.FromJson<ExecuteScriptParams>(parametersJson);
                    if (parsed != null)
                    {
                        script = parsed.script ?? "";
                        contextObjectPath = parsed.context_object_path;
                    }
                }
                catch
                {
                    // 解析失败，使用默认值
                }
            }

            var result = new ExecuteScriptResult { success = true };

            if (string.IsNullOrWhiteSpace(script))
            {
                result.success = false;
                result.error = "Script is empty";
                return result;
            }

            try
            {
                // 1. 词法分析
                var lexer = new Lexer(script);
                var tokens = lexer.Tokenize();

                // 2. 语法分析
                var parser = new Parser(tokens);
                var program = parser.Parse();

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 4. 执行
                var executor = new Executor();
                var scriptResult = executor.Execute(program, contextObjectPath);

                // 5. 返回结果
                result.success = scriptResult.success;
                result.result = scriptResult.result;
                result.error = scriptResult.error?.message;

                if (scriptResult.result != null)
                {
                    result.objects = scriptResult.result.objects;
                    result.output = scriptResult.result.output;
                }
            }
            catch (ScriptParseException ex)
            {
                result.success = false;
                result.error = $"Parse error at line {ex.Line}, column {ex.Column}: {ex.Message}";
            }
            catch (ScriptSafetyException ex)
            {
                result.success = false;
                result.error = $"Safety violation at line {ex.Line}, column {ex.Column}: {ex.Message}";
            }
            catch (ScriptRuntimeException ex)
            {
                result.success = false;
                result.error = $"Runtime error at line {ex.Line}, column {ex.Column}: {ex.Message}";
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Execution error: {ex.Message}";
            }

            return result;
        }

        #region Models

        [Serializable]
        public class ExecuteScriptParams
        {
            public string script = "";
            public string? context_object_path;
        }

        [Serializable]
        public class ExecuteScriptResult
        {
            public bool success;
            public ScriptResultData? result;
            public List<ScriptObjectInfo>? objects;
            public List<string>? output;
            public string? error;
        }

        #endregion
    }
}
