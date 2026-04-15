using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本参数解析和注入工具类（Runtime 程序集可用）
    /// </summary>
    public static class ScriptParameterHelper
    {
        /// <summary>
        /// 参数元数据
        /// </summary>
        public struct ParamInfo
        {
            public string Name;
            public string Type;
            public string DefaultValue;
            public string Description;
        }

        // Regex for parsing @param metadata
        private static readonly Regex ParamRegex = new(
            @"@param\s+(\w+)\s*:\s*(\w+)(?:\s*=\s*(\{[^}]+\}|""[^""]*""|[^\s""]+))?(?:\s*""([^""]*)"")?",
            RegexOptions.Compiled);

        /// <summary>
        /// 解析脚本中的 @param 元数据
        /// </summary>
        public static Dictionary<string, ParamInfo> ParseParamMetadata(string script)
        {
            var result = new Dictionary<string, ParamInfo>();
            var lines = script.Split('\n');

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("//"))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        break;
                    continue;
                }

                var match = ParamRegex.Match(line);
                if (match.Success)
                {
                    var name = match.Groups[1].Value;
                    var type = match.Groups[2].Value;
                    var defaultValue = match.Groups[3].Success ? match.Groups[3].Value.Trim('"') : null;
                    var description = match.Groups[4].Success ? match.Groups[4].Value : null;
                    result[name] = new ParamInfo
                    {
                        Name = name,
                        Type = type,
                        DefaultValue = defaultValue,
                        Description = description
                    };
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
        public static (string Script, int LineOffset) InjectParameters(string script, Dictionary<string, object> args)
        {
            // 1. 解析脚本的 @param 元数据
            var paramMetadata = ParseParamMetadata(script);

            // 2. 合并参数：用户参数 + 默认值
            var finalArgs = new Dictionary<string, object>();

            // 先添加所有默认值
            foreach (var kvp in paramMetadata)
            {
                if (kvp.Value.DefaultValue != null)
                {
                    finalArgs[kvp.Key] = ParseDefaultValue(kvp.Value.Type, kvp.Value.DefaultValue);
                }
            }

            // 用户参数覆盖默认值
            if (args != null)
            {
                foreach (var kvp in args)
                {
                    finalArgs[kvp.Key] = kvp.Value;
                }
            }

            // 3. 如果没有参数，直接返回原始脚本
            if (finalArgs.Count == 0)
            {
                return (script, 0);
            }

            // 4. 在脚本开头注入参数变量
            var sb = new StringBuilder();
            int lineOffset = 2; // "// === 注入的参数 ===" + "// === 脚本正文 ==="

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
        /// 将值转换为脚本字面量
        /// </summary>
        public static string ValueToLiteral(object value)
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
                        return $"new Vector3({x}, {y}, {z})";
                    }
                    // 检查是否是 Vector2
                    if (dict.ContainsKey("x") && dict.ContainsKey("y"))
                    {
                        var x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0f;
                        var y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0f;
                        return $"new Vector2({x}, {y})";
                    }
                    // 其他字典类型
                    return $"\"{EscapeString(dict.ToString())}\"";
                case System.Collections.IList list:
                    var items = string.Join(", ", list.Cast<object>().Select(ValueToLiteral));
                    return $"new[] {{ {items} }}";
                default:
                    return $"\"{EscapeString(value.ToString())}\"";
            }
        }

        /// <summary>
        /// 解析默认值字符串为对应的值
        /// </summary>
        public static object ParseDefaultValue(string type, string defaultValue)
        {
            if (string.IsNullOrEmpty(defaultValue) || defaultValue == "null")
                return null;

            switch (type.ToLower())
            {
                case "string":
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
                    return ParseVectorDefault(defaultValue);
                default:
                    return defaultValue;
            }
        }

        /// <summary>
        /// 解析 Vector 默认值
        /// </summary>
        public static Dictionary<string, object> ParseVectorDefault(string value)
        {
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

        private static string EscapeString(string s)
        {
            return s?.Replace("\"", "\\\"") ?? "";
        }
    }
}
