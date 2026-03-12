using System;
using System.Collections.Generic;
using UnityEngine;
using UnityMcp.ScriptExecutor;
using UnityMcp.ScriptExecutor.Models;
using Newtonsoft.Json.Linq;

namespace UnityMcp.Editor.Commands
{
    /// <summary>
    /// 插件命令处理器
    /// </summary>
    public static class AddonCommands
    {
        /// <summary>
        /// 列出所有可用插件
        /// </summary>
        public static AddonListResult ListAddons(string? parametersJson)
        {
            AddonLoader.EnsureLoaded();

            var addons = AddonLoader.Addons;
            var result = new AddonListResult
            {
                count = addons.Count
            };

            foreach (var kvp in addons)
            {
                result.addons.Add(kvp.Value.ToListItem());
            }

            return result;
        }

        /// <summary>
        /// 调用插件
        /// </summary>
        public static CallAddonResult CallAddon(string? parametersJson)
        {
            var result = new CallAddonResult
            {
                success = false
            };

            if (string.IsNullOrEmpty(parametersJson))
            {
                result.errors = new List<string> { "parameters are required" };
                return result;
            }

            try
            {
                var parsed = JsonUtility.FromJson<CallAddonParams>(parametersJson);
                if (parsed == null || string.IsNullOrEmpty(parsed.addon_id))
                {
                    result.errors = new List<string> { "addon_id is required" };
                    return result;
                }

                result.addon_id = parsed.addon_id;

                // 获取插件
                var addon = AddonLoader.GetAddon(parsed.addon_id);
                if (addon == null)
                {
                    result.errors = new List<string> { $"Addon not found: {parsed.addon_id}" };
                    return result;
                }

                result.addon_name = addon.name;

                // 解析参数
                Dictionary<string, object>? args = null;
                if (!string.IsNullOrEmpty(parsed.args_json))
                {
                    try
                    {
                        args = ParseArgsJson(parsed.args_json);
                    }
                    catch (Exception ex)
                    {
                        result.errors = new List<string> { $"Failed to parse args: {ex.Message}" };
                        return result;
                    }
                }

                // 构建脚本,注入参数
                var script = BuildScriptWithArgs(addon, args);

                // 执行脚本 - 手动构建 JSON 避免匿名对象序列化问题
                var scriptParams = $"{{\"script\":\"{EscapeJsonString(script)}\"}}";
                var scriptResult = ScriptCommands.ExecuteScript(scriptParams);

                if (scriptResult.success)
                {
                    result.success = true;
                    result.result = scriptResult.result?.return_value;
                    result.output = scriptResult.result?.output;
                }
                else
                {
                    result.errors = FormatScriptErrors(scriptResult.errors);
                }

                return result;
            }
            catch (Exception ex)
            {
                result.errors = new List<string> { ex.Message };
                return result;
            }
        }

        /// <summary>
        /// 重新加载插件
        /// </summary>
        public static object ReloadAddons(string? parametersJson)
        {
            AddonLoader.ReloadAddons();
            return new { success = true, count = AddonLoader.Addons.Count };
        }

        /// <summary>
        /// 解析参数 JSON
        /// </summary>
        private static Dictionary<string, object>? ParseArgsJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;

            try
            {
                var jObj = JObject.Parse(json);
                return JObjectToDictionary(jObj);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AddonCommands] Failed to parse args JSON: {ex.Message}\nJSON: {json}");
                throw new ArgumentException($"Invalid JSON: {ex.Message}");
            }
        }

        /// <summary>
        /// 将 JObject 转换为 Dictionary
        /// </summary>
        private static Dictionary<string, object> JObjectToDictionary(JObject jObj)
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
        private static object? JTokenToValue(JToken? token)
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

        /// <summary>
        /// 构建带参数注入的脚本
        /// </summary>
        private static string BuildScriptWithArgs(AddonInfo addon, Dictionary<string, object>? args)
        {
            var scriptBuilder = new System.Text.StringBuilder();

            // 注入参数变量
            if (addon.parameters.Count > 0)
            {
                foreach (var param in addon.parameters)
                {
                    var value = GetParamValue(param, args);
                    var valueLiteral = ValueToLiteral(value, param.type);
                    scriptBuilder.AppendLine($"var {param.name} = {valueLiteral};");
                }
            }

            // 添加原始脚本
            scriptBuilder.Append(addon.script);

            return scriptBuilder.ToString();
        }

        /// <summary>
        /// 获取参数值（优先使用传入值，其次使用默认值）
        /// </summary>
        private static object? GetParamValue(AddonParameter param, Dictionary<string, object>? args)
        {
            if (args != null && args.TryGetValue(param.name, out var value))
            {
                return value;
            }

            if (!string.IsNullOrEmpty(param.defaultValue))
            {
                return ParseDefaultValue(param.defaultValue, param.type);
            }

            // 返回类型默认值
            return GetTypeDefault(param.type);
        }

        /// <summary>
        /// 解析默认值
        /// </summary>
        private static object? ParseDefaultValue(string defaultValue, string type)
        {
            if (defaultValue == "null") return null;
            if (defaultValue == "true") return true;
            if (defaultValue == "false") return false;

            switch (type.ToLower())
            {
                case "int":
                    return int.TryParse(defaultValue, out var intVal) ? intVal : 0;
                case "float":
                    return float.TryParse(defaultValue, out var floatVal) ? floatVal : 0f;
                case "bool":
                    return bool.TryParse(defaultValue, out var boolVal) && boolVal;
                case "string":
                    return defaultValue.Trim('"');
                case "vector3":
                    return ParseVector3(defaultValue);
                case "vector2":
                    return ParseVector2(defaultValue);
                default:
                    return defaultValue;
            }
        }

        /// <summary>
        /// 获取类型默认值
        /// </summary>
        private static object? GetTypeDefault(string type)
        {
            return type.ToLower() switch
            {
                "int" => 0,
                "float" => 0f,
                "bool" => false,
                "string" => "",
                "vector3" => new Dictionary<string, object> { ["x"] = 0f, ["y"] = 0f, ["z"] = 0f },
                "vector2" => new Dictionary<string, object> { ["x"] = 0f, ["y"] = 0f },
                _ => null
            };
        }

        /// <summary>
        /// 解析 Vector3 默认值
        /// </summary>
        private static Dictionary<string, object>? ParseVector3(string value)
        {
            try
            {
                var obj = JObject.Parse(value);
                var result = new Dictionary<string, object>();
                foreach (var prop in obj.Properties())
                {
                    result[prop.Name] = JTokenToValue(prop.Value);
                }
                return result;
            }
            catch
            {
                return new Dictionary<string, object> { ["x"] = 0f, ["y"] = 0f, ["z"] = 0f };
            }
        }

        /// <summary>
        /// 解析 Vector2 默认值
        /// </summary>
        private static Dictionary<string, object>? ParseVector2(string value)
        {
            try
            {
                var obj = JObject.Parse(value);
                var result = new Dictionary<string, object>();
                foreach (var prop in obj.Properties())
                {
                    result[prop.Name] = JTokenToValue(prop.Value);
                }
                return result;
            }
            catch
            {
                return new Dictionary<string, object> { ["x"] = 0f, ["y"] = 0f };
            }
        }

        /// <summary>
        /// 将值转换为脚本字面量
        /// </summary>
        private static string ValueToLiteral(object? value, string type)
        {
            if (value == null) return "null";

            switch (type.ToLower())
            {
                case "string":
                    return $"\"{value.ToString()?.Replace("\"", "\\\"")}\"";
                case "vector3":
                    if (value is Dictionary<string, object> v3)
                    {
                        var x = v3.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0;
                        var y = v3.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0;
                        var z = v3.TryGetValue("z", out var zv) ? Convert.ToSingle(zv) : 0;
                        return $"Vector3({x}, {y}, {z})";
                    }
                    return "Vector3.zero";
                case "vector2":
                    if (value is Dictionary<string, object> v2)
                    {
                        var x = v2.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0;
                        var y = v2.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0;
                        return $"Vector2({x}, {y})";
                    }
                    return "Vector2.zero";
                default:
                    return value.ToString() ?? "null";
            }
        }

        /// <summary>
        /// 格式化脚本错误列表
        /// </summary>
        private static List<string> FormatScriptErrors(List<ScriptCommands.ExecuteScriptError>? errors)
        {
            if (errors == null || errors.Count == 0)
                return new List<string> { "Unknown error" };

            var result = new List<string>();
            foreach (var error in errors)
            {
                if (error.line > 0)
                {
                    result.Add($"Line {error.line}: {error.message}");
                }
                else
                {
                    result.Add(error.message ?? "Unknown error");
                }
            }
            return result;
        }

        /// <summary>
        /// 转义 JSON 字符串中的特殊字符
        /// </summary>
        private static string EscapeJsonString(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", "\\n")
                    .Replace("\r", "\\r")
                    .Replace("\t", "\\t");
        }
    }
}
