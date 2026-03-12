using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityMcp.ScriptExecutor.Ast;
using UnityMcp.ScriptExecutor.Models;

namespace UnityMcp.ScriptExecutor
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
            string? scriptPath = null;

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
                        scriptPath = parsed.script_path;
                    }
                }
                catch
                {
                    // 解析失败，使用默认值
                }
            }

            var result = new ExecuteScriptResult { success = true };

            // 如果提供了脚本路径，从文件读取
            if (!string.IsNullOrWhiteSpace(scriptPath))
            {
                try
                {
                    script = LoadScriptFromFile(scriptPath);
                }
                catch (Exception ex)
                {
                    result.success = false;
                    result.errors = new List<ExecuteScriptError>
                    {
                        new ExecuteScriptError { message = $"Failed to load script file: {ex.Message}" }
                    };
                    return result;
                }
            }

            if (string.IsNullOrWhiteSpace(script))
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = "Script is empty" }
                };
                return result;
            }

            try
            {
                // 1. 词法分析
                var lexer = new Lexer(script);
                var tokens = lexer.Tokenize();

                // 2. 语法分析（收集所有错误）
                var parser = new Parser(tokens);
                var parseResult = parser.ParseWithErrors();

                // 如果有语法错误，返回所有错误
                if (parseResult.HasErrors)
                {
                    result.success = false;
                    result.errors = new List<ExecuteScriptError>();
                    foreach (var err in parseResult.Errors)
                    {
                        result.errors.Add(new ExecuteScriptError
                        {
                            line = err.line,
                            column = err.column,
                            message = err.message
                        });
                    }
                    return result;
                }

                var program = parseResult.Program;

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 4. 执行
                var executor = new Executor();
                var scriptResult = executor.Execute(program, contextObjectPath);

                // 5. 返回结果
                result.success = scriptResult.success;
                result.result = scriptResult.result;
                result.script_path = scriptPath;  // 记录脚本路径

                if (scriptResult.error != null)
                {
                    result.errors = new List<ExecuteScriptError>
                    {
                        new ExecuteScriptError
                        {
                            line = scriptResult.error.line,
                            column = scriptResult.error.column,
                            message = scriptResult.error.message,
                            stack_trace = scriptResult.error.stack_trace
                        }
                    };
                }

                if (scriptResult.result != null)
                {
                    result.objects = scriptResult.result.objects;
                    result.output = scriptResult.result.output;
                }
            }
            catch (ScriptParseException ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        line = ex.Line,
                        column = ex.Column,
                        message = $"Parse error: {ex.Message}"
                    }
                };
            }
            catch (ScriptSafetyException ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        line = ex.Line,
                        column = ex.Column,
                        message = $"Safety violation: {ex.Message}"
                    }
                };
            }
            catch (ScriptRuntimeException ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        line = ex.Line,
                        column = ex.Column,
                        message = $"Runtime error: {ex.Message}",
                        stack_trace = ex.StackTrace
                    }
                };
            }
            catch (Exception ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError
                    {
                        message = $"Execution error: {ex.Message}",
                        stack_trace = ex.StackTrace
                    }
                };
            }

            return result;
        }

        #region Models

        [Serializable]
        public class ExecuteScriptParams
        {
            public string script = "";
            public string? context_object_path;
            public string? script_path;
        }

        [Serializable]
        public class ExecuteScriptResult
        {
            public bool success;
            public ScriptResultData? result;
            public List<ScriptObjectInfo>? objects;
            public List<string>? output;
            public List<ExecuteScriptError>? errors;  // 所有错误（统一使用 errors）
            public string? script_path;  // 实际加载的脚本路径
        }

        [Serializable]
        public class ExecuteScriptError
        {
            public int line;
            public int column;
            public string message = "";
            public string? stack_trace;
        }

        #endregion

        #region File Loading

        /// <summary>
        /// 从文件加载脚本
        /// </summary>
        private static string LoadScriptFromFile(string scriptPath)
        {
            // 支持多种路径格式
            string fullPath = ResolveScriptPath(scriptPath);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Script file not found: {scriptPath}");
            }

            // 读取文件内容
            string content = File.ReadAllText(fullPath);

            // 记录实际加载的路径
            Debug.Log($"[ScriptExecutor] Loaded script from: {fullPath}");

            return content;
        }

        /// <summary>
        /// 解析脚本路径
        /// </summary>
        private static string ResolveScriptPath(string scriptPath)
        {
            // 1. 绝对路径
            if (Path.IsPathRooted(scriptPath))
            {
                return scriptPath;
            }

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null)
            {
                return scriptPath;
            }

            // 2. 默认在 McpScripts 目录下查找
            var mcpScriptsPath = Path.Combine(projectRoot, "McpScripts");
            var fullPathInMcpScripts = Path.Combine(mcpScriptsPath, scriptPath);
            if (File.Exists(fullPathInMcpScripts))
            {
                return fullPathInMcpScripts;
            }

            // 3. 相对于项目根目录
            var fullPath = Path.Combine(projectRoot, scriptPath);
            if (File.Exists(fullPath))
            {
                return fullPath;
            }

            // 4. 相对于 Assets 目录
            var assetsPath = Path.Combine(Application.dataPath, scriptPath);
            if (File.Exists(assetsPath))
            {
                return assetsPath;
            }

            // 5. 尝试添加 .ucmd 后缀
            if (!scriptPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                !scriptPath.EndsWith(".ucmd", StringComparison.OrdinalIgnoreCase))
            {
                // 先在 McpScripts 目录查找
                var withExtensionInMcpScripts = Path.Combine(mcpScriptsPath, scriptPath + ".ucmd");
                if (File.Exists(withExtensionInMcpScripts))
                {
                    return withExtensionInMcpScripts;
                }
            }

            // 6. 返回 McpScripts 目录下的路径（会在后续检查文件是否存在）
            return fullPathInMcpScripts;
        }

        #endregion
    }
}
