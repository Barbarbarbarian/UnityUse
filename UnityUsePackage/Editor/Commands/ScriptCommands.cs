#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using Newtonsoft.Json.Linq;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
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
            string? contextObjectPath = null;
            string? scriptPath = null;
            Dictionary<string, object>? args = null;
            bool deleteOnSuccess = false;
            string? resolvedScriptPath = null;  // 解析后的完整路径（用于删除）

            // 解析参数
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var jObj = JObject.Parse(parametersJson!);

                    // 提取基本字段
                    contextObjectPath = jObj["context_object_path"]?.ToString();
                    scriptPath = jObj["script_path"]?.ToString();
                    deleteOnSuccess = jObj["delete_on_success"]?.Value<bool>() ?? false;

                    // 解析 args 参数
                    var argsToken = jObj["args"];
                    if (argsToken != null && argsToken.Type == JTokenType.Object)
                    {
                        args = JObjectToDictionary((JObject)argsToken);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to parse parameters: {ex.Message}");
                }
            }

            var result = new ExecuteScriptResult { success = true };

            // script_path 是必需的
            if (string.IsNullOrWhiteSpace(scriptPath))
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = "script_path is required" }
                };
                LogScriptFailure(result);
                return result;
            }

            // 从文件加载脚本
            string script;
            try
            {
                resolvedScriptPath = ResolveScriptPath(scriptPath!);
                script = LoadScriptFromFile(scriptPath!);
            }
            catch (Exception ex)
            {
                result.success = false;
                result.errors = new List<ExecuteScriptError>
                {
                    new ExecuteScriptError { message = $"Failed to load script file: {ex.Message}" }
                };
                LogScriptFailure(result);
                return result;
            }

            // LLM 提示检查（检查常见错误模式）——无论成功/失败/语法错误都返回，
            // 语法错误时 LLM 最需要这些提示，因此必须在任何提前 return 之前填充
            result.llm_hints = LlmHintChecker.Check(script);

            try
            {
                // 注入参数变量（包含默认值处理）。放在 try 内：注入失败时变成结构化脚本错误，
                // 而不是逃逸成 CommandHandler 的泛化 "Handler error"。
                int lineOffset;
                (script, lineOffset) = InjectParameters(script, args ?? new Dictionary<string, object>());
                result.line_offset = lineOffset;  // 记录行号偏移量供调用者使用

                Program program;

                if (ScriptRunner.ParserImplementation == ScriptRunner.UcmdParserImplementation.Antlr)
                {
                    // 1-2. ANTLR 词法/语法分析（收集所有错误）
                    var (antlrProgram, antlrErrors) = Antlr.AntlrDriver.Parse(script);

                    if (antlrErrors.Count > 0)
                    {
                        result.success = false;
                        result.errors = new List<ExecuteScriptError>();
                        foreach (var err in antlrErrors)
                        {
                            result.errors.Add(new ExecuteScriptError
                            {
                                line = err.Line,
                                column = err.Column,
                                message = err.Message
                            });
                        }
                        return result;
                    }

                    program = antlrProgram!;
                }
                else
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

                    program = parseResult.Program;
                }

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 4. 执行
                // 捕获执行窗口内 Unity 内部 API（如 PrefabUtility.SaveAsPrefabAsset）打的
                // LogError/Exception——这些不抛异常、不影响 success，但意味着 Unity 拒绝了操作。
                // 没有这一层，agent 会看到 success=true 误以为保存成功。
                var capturedUnityErrors = new List<string>();
                void CaptureUnityLog(string condition, string stackTrace, LogType type)
                {
                    if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                    {
                        capturedUnityErrors.Add(condition);
                    }
                }
                Application.logMessageReceived += CaptureUnityLog;

                ScriptResult scriptResult;
                try
                {
                    var executor = new Executor();
                    scriptResult = executor.Execute(program, script, contextObjectPath);
                }
                finally
                {
                    Application.logMessageReceived -= CaptureUnityLog;
                }

                // 5. 返回结果
                result.success = scriptResult.success;
                result.data = scriptResult.result;
                result.script_path = scriptPath;  // 记录脚本路径

                // 把 Unity Console 错误挂到结果数据，让调用方得知 Unity 拒绝了操作
                if (scriptResult.result != null && capturedUnityErrors.Count > 0)
                {
                    scriptResult.result.unity_console_errors = capturedUnityErrors;
                    // 有 Unity 错误但脚本逻辑没报错时，仍然保留 success=true（脚本本身确实跑完了），
                    // 但通过 unity_console_errors 字段把信息暴露给调用方，由 CLI/agent 决定如何处理。
                    // 不强行改 success 是为了不破坏"脚本异常 vs Unity 拒绝"的语义区分。
                }

                if (scriptResult.error != null)
                {
                    result.errors = new List<ExecuteScriptError>
                    {
                        new ExecuteScriptError
                        {
                            line = scriptResult.error.line,
                            column = scriptResult.error.column,
                            message = scriptResult.error.message,
                            code = scriptResult.error.code,
                            stack_trace = scriptResult.error.stack_trace,
                            variable_dump = scriptResult.error.variable_dump
                        }
                    };
                }

                // result 已包含 output 和 objects，无需额外复制

                // 6. 成功后删除临时脚本文件
                if (scriptResult.success && deleteOnSuccess && !string.IsNullOrEmpty(resolvedScriptPath))
                {
                    try
                    {
                        File.Delete(resolvedScriptPath);
                        Debug.Log($"[ScriptExecutor] Deleted temporary script: {resolvedScriptPath}");
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[ScriptExecutor] Failed to delete temporary script: {ex.Message}");
                    }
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
                        stack_trace = ex.ToString()
                    }
                };
            }
            finally
            {
                // 失败时把错误打到 Unity 日志（get_logs 只捕获 UnityEngine.Debug 输出）。
                // 放在 finally 里：无论从哪个路径返回（解析失败提前 return / 异常 / 执行失败）都覆盖，
                // 否则脚本解析/运行失败在 get_logs 里完全静默，用户无法区分"编译失败 / 脚本未加载 / 运行崩溃"。
                LogScriptFailure(result);
            }

            // 脚本执行失败时，将脚本复制到 Temp 目录
            if (!result.success && !string.IsNullOrEmpty(resolvedScriptPath) && File.Exists(resolvedScriptPath))
            {
                try
                {
                    CopyFailedScriptToTemp(resolvedScriptPath);
                }
                catch (Exception copyEx)
                {
                    Debug.LogWarning($"[ScriptExecutor] Failed to copy error script to Temp: {copyEx.Message}");
                }
            }

            // （llm_hints 已在参数注入后、解析之前填充，确保语法错误时也能返回）

            return result;
        }

        #region Models

        [Serializable]
        public class ExecuteScriptResult
        {
            public bool success;
            public ScriptResultData? data;
            public List<ExecuteScriptError>? errors;  // 所有错误（统一使用 errors）
            public string? script_path;  // 实际加载的脚本路径
            public int line_offset;  // 参数注入导致的行号偏移量
            public List<LlmHint> llm_hints = new List<LlmHint>();  // LLM 提示（顶层，确保语法错误时也能返回）
        }

        [Serializable]
        public class ExecuteScriptError
        {
            public int line;
            public int column;
            public string message = "";
            public string? code;          // 错误上下文代码
            public string? stack_trace;
            public string? variable_dump; // 错误发生时的变量 dump
        }

        #endregion

        #region File Loading

        /// <summary>
        /// 脚本失败时把错误输出到 Unity 日志（get_logs 只捕获 UnityEngine.Debug 输出）。
        /// 否则脚本解析/运行失败在 get_logs 里完全静默，用户无法判断脚本是否执行、卡在哪一行。
        /// </summary>
        private static void LogScriptFailure(ExecuteScriptResult result)
        {
            if (result == null || result.success || result.errors == null || result.errors.Count == 0) return;

            foreach (var err in result.errors)
            {
                var loc = err.line > 0 ? $" L{err.line}" : "";
                var msg = $"[UCMD] Script failed{loc}: {err.message}";
                if (!string.IsNullOrEmpty(err.stack_trace))
                    msg += $"\n{err.stack_trace}";
                if (!string.IsNullOrEmpty(err.variable_dump))
                    msg += $"\n{err.variable_dump}";
                Debug.LogError(msg);
            }
        }

        /// <summary>
        /// 将执行失败的脚本复制到 Temp 目录
        /// </summary>
        private static void CopyFailedScriptToTemp(string scriptPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (projectRoot == null) return;

            var tempDir = Path.Combine(projectRoot, "Temp");
            if (!Directory.Exists(tempDir))
            {
                Directory.CreateDirectory(tempDir);
            }

            var originalName = Path.GetFileNameWithoutExtension(scriptPath);
            var destPath = Path.Combine(tempDir, $"ERROR_{originalName}.ucmd");

            File.Copy(scriptPath, destPath, overwrite: true);
            Debug.Log($"[ScriptExecutor] Copied failed script to: {destPath}");
        }

        /// <summary>
        /// 从文件加载脚本
        /// </summary>
        private static string LoadScriptFromFile(string scriptPath)
        {
            // 支持多种路径格式
            string fullPath = ResolveScriptPath(scriptPath!);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Script file not found: {scriptPath}");
            }

            // 读取文件内容
            string content = File.ReadAllText(fullPath);
            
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

            // 2. 相对于项目根目录
            var fullPath = Path.Combine(projectRoot, scriptPath);
            if (File.Exists(fullPath))
            {
                return fullPath;
            }

            // 3. 相对于 Assets 目录
            var assetsPath = Path.Combine(Application.dataPath, scriptPath);
            if (File.Exists(assetsPath))
            {
                return assetsPath;
            }
            
            throw new FileNotFoundException($"Script file not found: {scriptPath}", assetsPath);
        }

        #endregion

        #region JSON Parsing

        /// <summary>
        /// 将 JObject 转换为 Dictionary
        /// </summary>
        internal static Dictionary<string, object> JObjectToDictionary(JObject jObj)
        {
            var result = new Dictionary<string, object>();
            foreach (var kvp in jObj)
            {
                result[kvp.Key] = JTokenToValue(kvp.Value)!;
            }
            return result;
        }

        /// <summary>
        /// 将 JToken 转换为对应的值
        /// </summary>
        internal static object? JTokenToValue(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return null;

            switch (token.Type)
            {
                case JTokenType.Object:
                    return JObjectToDictionary((JObject)token);
                case JTokenType.Array:
                    var arr = (JArray)token;
                    var list = new List<object?>();
                    foreach (var item in arr)
                    {
                        list.Add(JTokenToValue(item));
                    }
                    return list;
                case JTokenType.Integer:
                    return token.Value<long>();
                case JTokenType.Float:
                    return token.Value<float>();
                case JTokenType.String:
                    return token.Value<string>();
                case JTokenType.Boolean:
                    return token.Value<bool>();
                default:
                    return token.ToString();
            }
        }

        #endregion

        #region Parameter Injection (delegates to ScriptParameterHelper)

        /// <summary>
        /// 解析脚本中的 @param 元数据
        /// </summary>
        private static Dictionary<string, (string Type, string? DefaultValue)> ParseParamMetadata(string script)
        {
            var parsed = ScriptParameterHelper.ParseParamMetadata(script);
            var result = new Dictionary<string, (string Type, string? DefaultValue)>();
            foreach (var kvp in parsed)
            {
                result[kvp.Key] = (kvp.Value.Type, kvp.Value.DefaultValue);
            }
            return result;
        }

        /// <summary>
        /// 在脚本开头注入参数变量（包含默认值处理）
        /// </summary>
        internal static (string Script, int LineOffset) InjectParameters(string script, Dictionary<string, object> args)
        {
            return ScriptParameterHelper.InjectParameters(script, args);
        }

        /// <summary>
        /// 解析默认值字符串为对应的值
        /// </summary>
        private static object? ParseDefaultValue(string type, string defaultValue)
        {
            return ScriptParameterHelper.ParseDefaultValue(type, defaultValue);
        }

        /// <summary>
        /// 将值转换为脚本字面量
        /// </summary>
        private static string ValueToLiteral(object? value)
        {
            return ScriptParameterHelper.ValueToLiteral(value);
        }

        #endregion
    }
}
