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
                    var jObj = JObject.Parse(parametersJson);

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
                return result;
            }

            // 从文件加载脚本
            string script;
            try
            {
                resolvedScriptPath = ResolveScriptPath(scriptPath);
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

            // 注入参数变量（包含默认值处理）
            int lineOffset;
            (script, lineOffset) = InjectParameters(script, args ?? new Dictionary<string, object>());
            result.line_offset = lineOffset;  // 记录行号偏移量供调用者使用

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
                var scriptResult = executor.Execute(program, script, contextObjectPath);

                // 5. 返回结果
                result.success = scriptResult.success;
                result.result = scriptResult.result;
                result.script_path = scriptPath;  // 记录脚本路径
                result.total_execution_time_ms = scriptResult.total_execution_time_ms;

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

                if (scriptResult.result != null)
                {
                    result.objects = scriptResult.result.objects;
                    result.output = scriptResult.result.output;
                }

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
                        stack_trace = ex.StackTrace
                    }
                };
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

            // LLM 提示检查（检查常见错误模式）
            result.llm_hints = LlmHintChecker.Check(script);

            return result;
        }

        #region Models

        [Serializable]
        public class ExecuteScriptResult
        {
            public bool success;
            public ScriptResultData? result;
            public List<ScriptObjectInfo>? objects;
            public List<string>? output;
            public List<ExecuteScriptError>? errors;  // 所有错误（统一使用 errors）
            public string? script_path;  // 实际加载的脚本路径
            public double total_execution_time_ms;  // 总执行时间（毫秒）
            public int line_offset;  // 参数注入导致的行号偏移量
            public List<LlmHint>? llm_hints;  // LLM 提示（常见错误模式警告）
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

        #region JSON Parsing

        /// <summary>
        /// 将 JObject 转换为 Dictionary
        /// </summary>
        internal static Dictionary<string, object> JObjectToDictionary(JObject jObj)
        {
            var result = new Dictionary<string, object>();
            foreach (var kvp in jObj)
            {
                result[kvp.Key] = JTokenToValue(kvp.Value);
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

        #region Parameter Injection

        // Regex for parsing @param metadata
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(\{[^}]+\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        /// <summary>
        /// 解析脚本中的 @param 元数据
        /// </summary>
        private static Dictionary<string, (string Type, string? DefaultValue)> ParseParamMetadata(string script)
        {
            var result = new Dictionary<string, (string Type, string? DefaultValue)>();
            var lines = script.Split('\n');

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("//"))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        break; // Stop at first non-comment, non-empty line
                    continue;
                }

                var match = ParamRegex.Match(line);
                if (match.Success)
                {
                    var name = match.Groups[1].Value;
                    var type = match.Groups[2].Value;
                    var defaultValue = match.Groups[3].Success ? match.Groups[3].Value.Trim('"') : null;
                    result[name] = (type, defaultValue);
                }
            }

            return result;
        }

        /// <summary>
        /// 在脚本开头注入参数变量（包含默认值处理）
        /// </summary>
        /// <param name="script">原始脚本</param>
        /// <param name="args">参数字典</param>
        /// <returns>注入后的脚本和注入的行数偏移量</returns>
        internal static (string Script, int LineOffset) InjectParameters(string script, Dictionary<string, object> args)
        {
            // 1. 解析脚本的 @param 元数据
            var paramMetadata = ParseParamMetadata(script);

            // 2. 合并参数：用户参数 + 默认值
            var finalArgs = new Dictionary<string, object?>();

            // 先添加所有默认值
            foreach (var kvp in paramMetadata)
            {
                if (kvp.Value.DefaultValue != null)
                {
                    finalArgs[kvp.Key] = ParseDefaultValue(kvp.Value.Type, kvp.Value.DefaultValue);
                }
            }

            // 用户参数覆盖默认值
            foreach (var kvp in args)
            {
                finalArgs[kvp.Key] = kvp.Value;
            }

            // 3. 如果没有参数，直接返回原始脚本
            if (finalArgs.Count == 0)
            {
                return (script, 0);
            }

            // 4. 在脚本开头注入参数变量
            var sb = new System.Text.StringBuilder();
            int lineOffset = 2; // "// === 注入的参数 ===" + 参数行数 + "// === 脚本正文 ==="

            sb.AppendLine("// === 注入的参数 ===");
            foreach (var kvp in finalArgs)
            {
                var literal = ValueToLiteral(kvp.Value);
                sb.AppendLine($"var {kvp.Key} = {literal};");
                lineOffset++;
            }

            sb.AppendLine("// === 脚本正文 ===");
            sb.Append(script);

            return (sb.ToString(), lineOffset);
        }

        /// <summary>
        /// 解析默认值字符串为对应的值
        /// </summary>
        private static object? ParseDefaultValue(string type, string defaultValue)
        {
            if (string.IsNullOrEmpty(defaultValue) || defaultValue == "null")
                return null;

            switch (type.ToLower())
            {
                case "string":
                    // 移除引号
                    return defaultValue.Trim('"');
                case "int":
                case "long":
                    if (int.TryParse(defaultValue, out var intVal))
                        return intVal;
                    return defaultValue;
                case "float":
                case "double":
                    if (float.TryParse(defaultValue, out var floatVal))
                        return floatVal;
                    return defaultValue;
                case "bool":
                    if (bool.TryParse(defaultValue, out var boolVal))
                        return boolVal;
                    return defaultValue;
                case "vector3":
                case "vector2":
                    // 解析 {x:0, y:0, z:0} 格式
                    return ParseVectorDefault(defaultValue);
                default:
                    return defaultValue;
            }
        }

        /// <summary>
        /// 解析 Vector 默认值
        /// </summary>
        private static Dictionary<string, object>? ParseVectorDefault(string value)
        {
            // 解析 {x:0, y:0, z:0} 或 {x:0, y:0} 格式
            if (!value.StartsWith("{") || !value.EndsWith("}"))
                return null;

            var result = new Dictionary<string, object>();
            var content = value.Substring(1, value.Length - 2);
            var parts = content.Split(',');

            foreach (var part in parts)
            {
                var kv = part.Split(':');
                if (kv.Length == 2)
                {
                    var key = kv[0].Trim();
                    if (float.TryParse(kv[1].Trim(), out var val))
                    {
                        result[key] = val;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 将值转换为脚本字面量
        /// </summary>
        private static string ValueToLiteral(object? value)
        {
            if (value == null) return "null";

            switch (value)
            {
                case string s:
                    return $"\"{s.Replace("\"", "\\\"")}\"";
                case bool b:
                    return b ? "true" : "false";
                case int i:
                    return i.ToString();
                case long l:
                    return l.ToString();
                case float f:
                    return $"{f}f";
                case double d:
                    return $"{d}d";
                case Dictionary<string, object> dict:
                    // 检查是否是 Vector3
                    if (dict.ContainsKey("x") && dict.ContainsKey("y") && dict.ContainsKey("z"))
                    {
                        var x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0f;
                        var y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0f;
                        var z = dict.TryGetValue("z", out var zv) ? Convert.ToSingle(zv) : 0f;
                        return $"Vector3({x}, {y}, {z})";
                    }
                    // 检查是否是 Vector2
                    if (dict.ContainsKey("x") && dict.ContainsKey("y"))
                    {
                        var x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0f;
                        var y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0f;
                        return $"Vector2({x}, {y})";
                    }
                    // 其他字典类型转为 JSON 字符串
                    return $"\"{Newtonsoft.Json.JsonConvert.SerializeObject(dict).Replace("\"", "\\\"")}\"";
                case List<object?> list:
                    // 数组类型
                    var items = string.Join(", ", list.Select(ValueToLiteral));
                    return $"new[] {{ {items} }}";
                default:
                    return $"\"{value.ToString()?.Replace("\"", "\\\"")}\"";
            }
        }

        #endregion
    }
}
