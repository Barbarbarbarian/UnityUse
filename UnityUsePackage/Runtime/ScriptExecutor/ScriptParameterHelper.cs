using System;
using System.Collections.Generic;
using System.Globalization;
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
                    finalArgs[kvp.Key] = CoerceArgToDeclaredType(kvp.Key, kvp.Value.Type,
                        ParseDefaultValue(kvp.Value.Type, kvp.Value.DefaultValue));
                }
            }

            // 用户参数覆盖默认值
            if (args != null)
            {
                foreach (var kvp in args)
                {
                    // 安全修复(2026-10 P0-3):键会被原样拼进 "var {key} = ...;" ——
                    // 放行未声明的键等于给调用方任意代码注入面("x = 1; Evil(); var y")。
                    // 只有脚本 @param 元数据里声明的参数名可以注入。
                    if (!paramMetadata.ContainsKey(kvp.Key))
                    {
                        var declared = paramMetadata.Count > 0
                            ? string.Join(", ", paramMetadata.Keys)
                            : "none declared";
                        throw new ScriptRuntimeException(
                            $"Parameter '{kvp.Key}' is not declared by this script (@param list: {declared}). " +
                            "Only parameters declared with '// @param name : type' comment lines at the top of the " +
                            "script can be injected. Add the declaration, or embed the value in the script text directly.");
                    }
                    finalArgs[kvp.Key] = CoerceArgToDeclaredType(kvp.Key, paramMetadata[kvp.Key].Type, kvp.Value);
                }
            }

            // 3. 如果没有参数，直接返回原始脚本
            if (finalArgs.Count == 0)
            {
                return (script, 0);
            }

            // 4. 在脚本开头注入参数变量
            var sb = new StringBuilder();
            int lineOffset = 2; // "// === Injected parameters ===" + "// === Script body ==="

            sb.AppendLine("// === Injected parameters ===");
            foreach (var kvp in finalArgs)
            {
                var literal = ValueToLiteral(kvp.Value);
                sb.AppendLine($"var {kvp.Key} = {literal};");
                lineOffset++;
            }

            sb.AppendLine("// === Script body ===");
            sb.Append(script);

            return (sb.ToString(), lineOffset);
        }

        /// <summary>
        /// 把实参收敛到 @param 声明的类型（2026-10 R3 评测"整除静默"根因修复）：
        /// 注入字面量此前按实参运行时类型生成——JSON 7.0 落进 :int 参数成 float（7/2=3.5）、
        /// JSON 2 落进 :float 成 int（ratio/2=1），声明类型形同虚设。现在按声明收敛：
        /// 数值间可无损转换的转过去；不可整化值（:int 收 1.5）显式报错并列参数名，不静默截断；
        /// 四个基元类型族（int/long、float/double、bool、string）之外的原样放行（vector3 等）。
        /// </summary>
        private static object CoerceArgToDeclaredType(string name, string declaredType, object value)
        {
            if (value == null) return null;

            switch (declaredType.ToLower(CultureInfo.InvariantCulture))
            {
                case "int":
                case "long":
                    switch (value)
                    {
                        case int i: return i;
                        case long l: return l;
                        case float f when f == Math.Truncate(f): return (long)f;
                        case double d when d == Math.Truncate(d): return (long)d;
                    }
                    throw new ScriptRuntimeException(
                        $"Parameter '{name}' is declared as '{declaredType}' but got non-integral value {FormatArgValue(value)}. " +
                        "Pass an integer (e.g. 7, not 7.5) — values are never silently truncated.");

                case "float":
                case "double":
                    switch (value)
                    {
                        case float f: return f;
                        case double d: return d;
                        case int i: return (float)i;
                        case long l: return (float)l;
                    }
                    throw new ScriptRuntimeException(
                        $"Parameter '{name}' is declared as '{declaredType}' but got non-numeric value {FormatArgValue(value)}.");

                case "bool":
                    if (value is bool b) return b;
                    throw new ScriptRuntimeException(
                        $"Parameter '{name}' is declared as 'bool' but got {FormatArgValue(value)}.");

                case "string":
                    if (value is string s) return s;
                    throw new ScriptRuntimeException(
                        $"Parameter '{name}' is declared as 'string' but got {FormatArgValue(value)}.");
            }

            return value;   // 未支持的类型 token（vector3 等/自定义）：不收敛，保持原值
        }

        private static string FormatArgValue(object value) =>
            value is string s ? $"'{s}'" : value.ToString();

        /// <summary>
        /// 将值转换为脚本字面量。字符串走 <see cref="EscapeString"/> 全量转义——
        /// 旧实现只转引号,值里的 \" 会变成 \\" 提前闭合字符串,后续文本即任意代码
        /// (2026-10 P0-3 注入原语)。数值固定 InvariantCulture:fr-FR 等 locale 下
        /// float.ToString() 产出 "1,5f" 是非法字面量(2026-10 P3)。
        /// </summary>
        public static string ValueToLiteral(object value)
        {
            if (value == null) return "null";

            switch (value)
            {
                case string s:
                    return $"\"{EscapeString(s)}\"";
                case bool b:
                    return b ? "true" : "false";
                case int i:
                    return i.ToString(CultureInfo.InvariantCulture);
                case long l:
                    return l.ToString(CultureInfo.InvariantCulture);
                case float f:
                    return FmtFloat(f) + "f";
                case double d:
                    return d.ToString("R", CultureInfo.InvariantCulture) + "d";
                case Dictionary<string, object> dict:
                    // 检查是否是 Vector3
                    if (dict.ContainsKey("x") && dict.ContainsKey("y") && dict.ContainsKey("z"))
                    {
                        var x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv, CultureInfo.InvariantCulture) : 0f;
                        var y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv, CultureInfo.InvariantCulture) : 0f;
                        var z = dict.TryGetValue("z", out var zv) ? Convert.ToSingle(zv, CultureInfo.InvariantCulture) : 0f;
                        return $"new Vector3({FmtFloat(x)}, {FmtFloat(y)}, {FmtFloat(z)})";
                    }
                    // 检查是否是 Vector2
                    if (dict.ContainsKey("x") && dict.ContainsKey("y"))
                    {
                        var x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv, CultureInfo.InvariantCulture) : 0f;
                        var y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv, CultureInfo.InvariantCulture) : 0f;
                        return $"new Vector2({FmtFloat(x)}, {FmtFloat(y)})";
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

        private static string FmtFloat(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>
        /// 解析默认值字符串为对应的值
        /// </summary>
        public static object ParseDefaultValue(string type, string defaultValue)
        {
            if (string.IsNullOrEmpty(defaultValue) || defaultValue == "null")
                return null;

            switch (type.ToLower(CultureInfo.InvariantCulture))
            {
                case "string":
                    return defaultValue.Trim('"');
                case "int":
                case "long":
                    if (int.TryParse(defaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                        return intVal;
                    return defaultValue;
                case "float":
                case "double":
                    if (float.TryParse(defaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var floatVal))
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
                    if (float.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
                    {
                        result[key] = val;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 字符串 → UCMD 字符串字面量内容的转义。映射与
        /// AntlrAstBuilder.UnescapeStringToken 严格互逆(\\ \" \n \r \t);
        /// \\ 必须最先转,裸换行/回车必须转(词法器 STRING 规则禁止它们)。
        /// </summary>
        private static string EscapeString(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";

            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
