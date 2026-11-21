using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 调试命令处理 - 维护活跃的 SteppableExecutor 调试会话
    /// </summary>
    internal static class DebugCommands
    {
        private static SteppableExecutor _activeExecutor;
        private static string _activeSessionId;
        private static int _sessionCounter;

        #region Command Handlers

        /// <summary>
        /// debug_start - 初始化调试会话
        /// </summary>
        public static object Start(string parametersJson)
        {
            string scriptContent = null;
            string contextObjectPath = null;
            List<int> breakpoints = null;
            Dictionary<string, object> args = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var jObj = JObject.Parse(parametersJson);
                scriptContent = jObj["script_content"]?.ToString();
                contextObjectPath = jObj["context_object_path"]?.ToString();

                var bpToken = jObj["breakpoints"];
                if (bpToken != null && bpToken.Type == JTokenType.Array)
                {
                    breakpoints = bpToken.Values<int>().ToList();
                }

                // 解析 args 参数（复用 ScriptCommands 的 JSON 转换逻辑）
                var argsToken = jObj["args"];
                if (argsToken != null && argsToken.Type == JTokenType.Object)
                {
                    args = ScriptCommands.JObjectToDictionary((JObject)argsToken);
                }
            }

            if (string.IsNullOrWhiteSpace(scriptContent))
            {
                return new { success = false, error = "script_content is required" };
            }

            // 清理已有会话
            CleanupActiveSession();

            // 参数注入（自动解析 @param 默认值，args 覆盖默认值）
            int lineOffset = 0;
            var (injectedScript, offset) = ScriptCommands.InjectParameters(
                scriptContent, args ?? new Dictionary<string, object>());
            lineOffset = offset;

            // 创建新的执行器（使用注入后的脚本）
            var executor = new SteppableExecutor();
            if (!executor.Initialize(injectedScript, contextObjectPath))
            {
                // 透传具体原因(解析错误带行号/安全违规信息),不再折叠成一句泛化文案
                return new { success = false, error = $"Failed to initialize executor: {executor.LastInitializeError ?? "unknown error"}" };
            }

            // 设置断点（调用方应已加上 lineOffset）
            if (breakpoints != null && breakpoints.Count > 0)
            {
                executor.SetBreakpoints(breakpoints);
            }

            _activeExecutor = executor;
            _activeSessionId = $"debug_{++_sessionCounter}";

            return new
            {
                success = true,
                session_id = _activeSessionId,
                total_statements = executor.TotalStatements,
                current_line = executor.CurrentLine,
                current_column = executor.CurrentColumn,
                is_complete = executor.IsComplete,
                line_offset = lineOffset
            };
        }

        /// <summary>
        /// debug_step - 执行单步
        /// </summary>
        public static object Step(string parametersJson)
        {
            var (sessionId, error) = ValidateSession(parametersJson);
            if (error != null) return error;

            var result = _activeExecutor.Step();
            return ConvertStepResult(result);
        }

        /// <summary>
        /// debug_continue - 运行到下一个断点或完成
        /// </summary>
        public static object Continue(string parametersJson)
        {
            var (sessionId, error) = ValidateSession(parametersJson);
            if (error != null) return error;

            var result = _activeExecutor.StepUntilBreakpointOrCompletion();
            return ConvertStepResult(result);
        }

        /// <summary>
        /// debug_stop - 终止调试会话
        /// </summary>
        public static object Stop(string parametersJson)
        {
            var (sessionId, error) = ValidateSession(parametersJson);
            if (error != null) return error;

            CleanupActiveSession();
            return new { success = true };
        }

        /// <summary>
        /// debug_set_breakpoints - 设置断点
        /// </summary>
        public static object SetBreakpoints(string parametersJson)
        {
            var (sessionId, error) = ValidateSession(parametersJson);
            if (error != null) return error;

            List<int> breakpoints = null;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                var jObj = JObject.Parse(parametersJson);
                var bpToken = jObj["breakpoints"];
                if (bpToken != null && bpToken.Type == JTokenType.Array)
                {
                    breakpoints = bpToken.Values<int>().ToList();
                }
            }

            _activeExecutor.SetBreakpoints(breakpoints ?? new List<int>());
            return new { success = true, breakpoints = breakpoints ?? new List<int>() };
        }

        /// <summary>
        /// debug_get_state - 获取当前调试状态
        /// </summary>
        public static object GetState(string parametersJson)
        {
            var (sessionId, error) = ValidateSession(parametersJson);
            if (error != null) return error;

            var executor = _activeExecutor;
            var variables = executor.Context != null
                ? VariableSnapshot.Create(executor.Context)
                : null;

            return new
            {
                success = true,
                line = executor.CurrentLine,
                column = executor.CurrentColumn,
                is_complete = executor.IsComplete,
                variables = ConvertVariableSnapshot(variables)
            };
        }

        #endregion

        #region Private Helpers

        private static void CleanupActiveSession()
        {
            _activeExecutor = null;
            _activeSessionId = null;
        }

        private static (string sessionId, object error) ValidateSession(string parametersJson)
        {
            string sessionId = null;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                var jObj = JObject.Parse(parametersJson);
                sessionId = jObj["session_id"]?.ToString();
            }

            if (_activeExecutor == null || _activeSessionId == null)
            {
                return (null, new { success = false, error = "No active debug session" });
            }

            if (sessionId != null && sessionId != _activeSessionId)
            {
                return (null, new { success = false, error = $"Session mismatch: expected {_activeSessionId}, got {sessionId}" });
            }

            return (_activeSessionId, null);
        }

        private static object ConvertStepResult(StepResult result)
        {
            return new
            {
                success = !result.HasError,
                is_complete = result.IsComplete,
                current_line = result.CurrentLine,
                current_column = result.CurrentColumn,
                statement_description = result.StatementDescription,
                return_value = SerializeValue(result.ReturnValue),
                hit_breakpoint = result.HitBreakpoint,
                has_error = result.HasError,
                error_message = result.ErrorMessage,
                execution_time_ms = result.ExecutionTimeMs,
                variables = ConvertVariableSnapshot(result.Variables)
            };
        }

        private static object ConvertVariableSnapshot(VariableSnapshot snapshot)
        {
            if (snapshot == null) return null;

            return new
            {
                user_variables = snapshot.UserVariables.ToDictionary(
                    kvp => kvp.Key,
                    kvp => SerializeValue(kvp.Value)
                ),
                builtin_variables = snapshot.BuiltinVariables.ToDictionary(
                    kvp => kvp.Key,
                    kvp => SerializeValue(kvp.Value)
                )
            };
        }

        /// <summary>
        /// 将变量值序列化为可读的字符串表示
        /// </summary>
        private static string SerializeValue(object value)
        {
            if (value == null) return "null";

            // Unity 对象
            if (value is UnityEngine.Object obj)
            {
                if (obj == null) return "null (Destroyed)";
                return $"{obj.GetType().Name}: {obj.name}";
            }

            // Vector 类型
            if (value is Vector3 v3) return $"Vector3({v3.x}, {v3.y}, {v3.z})";
            if (value is Vector2 v2) return $"Vector2({v2.x}, {v2.y})";
            if (value is Vector4 v4) return $"Vector4({v4.x}, {v4.y}, {v4.z}, {v4.w})";
            if (value is Quaternion q) return $"Quaternion({q.x}, {q.y}, {q.z}, {q.w})";
            if (value is Color c) return $"Color({c.r}, {c.g}, {c.b}, {c.a})";
            if (value is Rect r) return $"Rect({r.x}, {r.y}, {r.width}, {r.height})";

            // 基础类型
            if (value is string || value is bool || value.IsNumericType())
            {
                return value.ToString();
            }

            // 枚举
            if (value is Enum e) return $"{e.GetType().Name}.{e}";

            // 数组 / 列表
            if (value is System.Collections.IList list)
            {
                var items = new List<string>();
                var count = Math.Min(list.Count, 20); // 最多显示 20 个元素
                for (int i = 0; i < count; i++)
                {
                    items.Add($"[{i}] = {SerializeValue(list[i])}");
                }
                if (list.Count > 20) items.Add($"... ({list.Count} total)");
                return $"[{string.Join(", ", items)}]";
            }

            // 字典
            if (value is System.Collections.IDictionary dict)
            {
                var entries = new List<string>();
                var count = 0;
                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    if (count >= 20) break;
                    entries.Add($"{entry.Key} = {SerializeValue(entry.Value)}");
                    count++;
                }
                return $"{{{string.Join(", ", entries)}}}";
            }

            // 其他类型
            try
            {
                return $"{value.GetType().Name}: {value}";
            }
            catch
            {
                return $"{value.GetType().Name}";
            }
        }

        #endregion
    }

    internal static class NumericTypeExtensions
    {
        public static bool IsNumericType(this object obj)
        {
            return obj is int || obj is long || obj is float || obj is double
                || obj is decimal || obj is short || obj is byte
                || obj is uint || obj is ulong || obj is ushort || obj is sbyte;
        }
    }
}
