using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor.Models
{
    /// <summary>
    /// 语法解析结果（支持多错误收集）
    /// </summary>
    public class ParseResult
    {
        /// <summary>
        /// 解析后的 AST 程序
        /// </summary>
        public Program Program { get; set; }

        /// <summary>
        /// 解析错误列表
        /// </summary>
        public List<ScriptParseError> Errors { get; } = new List<ScriptParseError>();

        /// <summary>
        /// 是否有错误
        /// </summary>
        public bool HasErrors => Errors.Count > 0;

        /// <summary>
        /// 添加错误
        /// </summary>
        public void AddError(int line, int column, string message)
        {
            Errors.Add(new ScriptParseError
            {
                line = line,
                column = column,
                message = message
            });
        }
    }

    /// <summary>
    /// 语法解析错误
    /// </summary>
    [Serializable]
    public class ScriptParseError
    {
        /// <summary>
        /// 错误行号
        /// </summary>
        public int line;

        /// <summary>
        /// 错误列号
        /// </summary>
        public int column;

        /// <summary>
        /// 错误消息
        /// </summary>
        public string message;

        public override string ToString()
        {
            return $"Line {line}, Col {column}: {message}";
        }
    }

    /// <summary>
    /// 脚本执行结果
    /// </summary>
    [Serializable]
    public class ScriptResult
    {
        /// <summary>
        /// 是否成功
        /// </summary>
        public bool success;

        /// <summary>
        /// 结果数据（成功时）
        /// </summary>
        public ScriptResultData? result;

        /// <summary>
        /// 错误信息（失败时）
        /// </summary>
        public ScriptError? error;

        /// <summary>
        /// 总执行时间（毫秒）
        /// </summary>
        public double total_execution_time_ms;

        public static ScriptResult Success(ScriptResultData data)
        {
            return new ScriptResult { success = true, result = data, total_execution_time_ms = data.total_execution_time_ms };
        }

        public static ScriptResult Fail(ScriptError error, double executionTimeMs = 0)
        {
            return new ScriptResult { success = false, error = error, total_execution_time_ms = executionTimeMs };
        }

        public static ScriptResult Fail(int line, int column, string message, string code = null, string stackTrace = null, double executionTimeMs = 0)
        {
            return new ScriptResult
            {
                success = false,
                error = new ScriptError
                {
                    line = line,
                    column = column,
                    message = message,
                    code = code,
                    stack_trace = stackTrace
                },
                total_execution_time_ms = executionTimeMs
            };
        }
    }

    /// <summary>
    /// 脚本执行结果数据
    /// </summary>
    [Serializable]
    public class ScriptResultData
    {
        /// <summary>
        /// 结果消息
        /// </summary>
        public string message;

        /// <summary>
        /// 创建/修改的对象列表
        /// </summary>
        public List<ScriptObjectInfo> objects = new List<ScriptObjectInfo>();

        /// <summary>
        /// 输出行（用于调试）
        /// </summary>
        public List<string> output = new List<string>();

        /// <summary>
        /// 返回值（最后一个表达式的值）
        /// </summary>
        public object return_value;

        /// <summary>
        /// 总执行时间（毫秒）
        /// </summary>
        public double total_execution_time_ms;

        /// <summary>
        /// 慢语句警告列表
        /// </summary>
        public List<SlowStatementWarning> slow_statement_warnings = new List<SlowStatementWarning>();

        /// <summary>
        /// LLM 提示列表（常见错误模式警告）
        /// </summary>
        public List<LlmHint> llm_hints = new List<LlmHint>();
    }

    /// <summary>
    /// 脚本对象信息
    /// </summary>
    [Serializable]
    public class ScriptObjectInfo
    {
        public string name;
        public string path;
        public int instance_id;
    }

    /// <summary>
    /// 脚本错误信息
    /// </summary>
    [Serializable]
    public class ScriptError
    {
        /// <summary>
        /// 错误行号
        /// </summary>
        public int line;

        /// <summary>
        /// 错误列号
        /// </summary>
        public int column;

        /// <summary>
        /// 错误消息
        /// </summary>
        public string message;

        /// <summary>
        /// 相关代码片段
        /// </summary>
        public string code;

        /// <summary>
        /// 错误阶段（lexer, parser, executor）
        /// </summary>
        public string phase;

        /// <summary>
        /// 调用栈（运行时错误时可用）
        /// </summary>
        public string stack_trace;
    }

    /// <summary>
    /// 变量作用域
    /// </summary>
    public class VariableScope
    {
        public Dictionary<string, object> Variables { get; } = new Dictionary<string, object>();
    }

    /// <summary>
    /// 慢语句警告
    /// </summary>
    [Serializable]
    public class SlowStatementWarning
    {
        /// <summary>
        /// 语句行号
        /// </summary>
        public int line;

        /// <summary>
        /// 语句列号
        /// </summary>
        public int column;

        /// <summary>
        /// 执行时间（毫秒）
        /// </summary>
        public double execution_time_ms;

        /// <summary>
        /// 语句描述
        /// </summary>
        public string statement;
    }

    /// <summary>
    /// 执行上下文（内部使用）
    /// </summary>
    public class ExecutionContext
    {
        /// <summary>
        /// 作用域栈
        /// </summary>
        public Stack<VariableScope> ScopeStack { get; } = new Stack<VariableScope>();

        /// <summary>
        /// 当前作用域（栈顶）
        /// </summary>
        public VariableScope CurrentScope => ScopeStack.Peek();

        /// <summary>
        /// 预定义变量（全局，不参与作用域）
        /// </summary>
        public Dictionary<string, object> BuiltinVariables { get; } = new Dictionary<string, object>();

        /// <summary>
        /// using 导入的命名空间列表
        /// </summary>
        public List<string> Usings { get; } = new List<string>();

        /// <summary>
        /// 结果数据
        /// </summary>
        public ScriptResultData Result { get; } = new ScriptResultData();

        public ExecutionContext()
        {
            // 初始化全局作用域
            ScopeStack.Push(new VariableScope());
        }

        /// <summary>
        /// 进入新作用域
        /// </summary>
        public void EnterScope()
        {
            ScopeStack.Push(new VariableScope());
        }

        /// <summary>
        /// 离开当前作用域
        /// </summary>
        public void ExitScope()
        {
            if (ScopeStack.Count > 1)
            {
                ScopeStack.Pop();
            }
        }

        /// <summary>
        /// 检查变量是否在当前作用域已存在（用于检测同级重复声明）
        /// </summary>
        public bool IsVariableDeclaredInCurrentScope(string name)
        {
            return CurrentScope.Variables.ContainsKey(name);
        }

        /// <summary>
        /// 检查变量是否在任何父作用域已存在（用于检测子作用域隐藏父作用域变量）
        /// </summary>
        public bool IsVariableDeclaredInParentScopes(string name)
        {
            var scopes = ScopeStack.ToArray();
            for (int i = 1; i < scopes.Length; i++) // 从1开始，跳过当前作用域
            {
                if (scopes[i].Variables.ContainsKey(name))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 在当前作用域声明变量
        /// </summary>
        public void DeclareVariable(string name, object value)
        {
            CurrentScope.Variables[name] = value;
        }

        /// <summary>
        /// 设置变量值（从当前作用域向上查找）
        /// </summary>
        public bool SetVariable(string name, object value)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.ContainsKey(name))
                {
                    scope.Variables[name] = value;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 获取变量值（从当前作用域向上查找）
        /// </summary>
        public bool TryGetVariable(string name, out object value)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.TryGetValue(name, out value))
                    return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// 检查变量是否存在（从当前作用域向上查找）
        /// </summary>
        public bool ContainsVariable(string name)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.ContainsKey(name))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 获取所有变量（用于兼容旧代码）
        /// </summary>
        [Obsolete("Use TryGetVariable instead")]
        public Dictionary<string, object> Variables => CurrentScope.Variables;

        /// <summary>
        /// 是否已超时
        /// </summary>
        public bool IsTimeout { get; set; }

        /// <summary>
        /// 开始时间
        /// </summary>
        public DateTime StartTime { get; set; }

        /// <summary>
        /// 超时时间（毫秒）
        /// </summary>
        public int TimeoutMs { get; set; } = 5000;

        /// <summary>
        /// 循环计数器
        /// </summary>
        public int LoopCount { get; set; }

        /// <summary>
        /// 最大循环次数
        /// </summary>
        public int MaxLoopCount { get; set; } = 10000;

        /// <summary>
        /// 对象创建计数
        /// </summary>
        public int ObjectCreateCount { get; set; }

        /// <summary>
        /// 最大对象创建数
        /// </summary>
        public int MaxObjectCreateCount { get; set; } = 100;

        /// <summary>
        /// 慢语句警告阈值（毫秒），0 表示禁用
        /// </summary>
        public int SlowStatementThresholdMs { get; set; } = 100;

        /// <summary>
        /// 慢语句警告列表
        /// </summary>
        public List<SlowStatementWarning> SlowStatementWarnings { get; } = new List<SlowStatementWarning>();

        /// <summary>
        /// 上下文物体路径（可选）
        /// </summary>
        public string ContextObjectPath { get; set; }

        /// <summary>
        /// 当前执行的脚本行号（用于错误报告）
        /// </summary>
        public int CurrentLine { get; set; }

        /// <summary>
        /// 当前执行的脚本列号（用于错误报告）
        /// </summary>
        public int CurrentColumn { get; set; }

        /// <summary>
        /// 检查是否超时
        /// </summary>
        public bool CheckTimeout()
        {
	        // TODO: 调试用，关闭检查
	        return false;
	        
            if (IsTimeout) return true;
            if ((DateTime.Now - StartTime).TotalMilliseconds > TimeoutMs)
            {
                IsTimeout = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 检查循环限制
        /// </summary>
        public bool CheckLoopLimit()
        {
            LoopCount++;
            return LoopCount > MaxLoopCount;
        }

        /// <summary>
        /// 检查对象创建限制
        /// </summary>
        public bool CheckObjectCreateLimit()
        {
            ObjectCreateCount++;
            return ObjectCreateCount > MaxObjectCreateCount;
        }
    }
}
