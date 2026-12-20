#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor.Models
{
    /// <summary>
    /// 语法解析结果（支持多错误收集）
    /// </summary>
    internal class ParseResult
    {
        /// <summary>
        /// 解析后的 AST 程序
        /// </summary>
        public Program Program { get; set; } = null!;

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
    internal class ScriptParseError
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
        public string message = null!;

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
        /// LLM 提示（NU-115 Player 通道）：静态预扫 + 运行期提示经 HintPipeline 策略后
        /// 由 ScriptRunner 填充——此前 Player 的 execute 响应完全丢弃 hints。C# 宿主
        ///（ScriptRunner 直调）同样可见。Editor 命令层（ScriptCommands）不经过此字段，
        /// 它在自己的 ExecuteScriptResult 顶层组装 llm_hints。
        /// </summary>
        public List<LlmHint> llm_hints = new List<LlmHint>();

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

        /// <summary>
        /// 失败结果。data：失败前已累积的结果数据（log() 输出等）——传入时随错误一起返回，
        /// 失败不再吞掉已打印的输出（2026-10 评测：侦察脚本打印半份发现后崩溃，诊断信息全丢）。
        /// </summary>
        public static ScriptResult Fail(int line, int column, string message, string? code = null, string? stackTrace = null, string? variableDump = null, double executionTimeMs = 0, ScriptResultData? data = null)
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
                    stack_trace = stackTrace,
                    variable_dump = variableDump
                },
                total_execution_time_ms = executionTimeMs,
                result = data
            };
        }
    }

    /// <summary>
    /// 脚本执行结果数据
    /// </summary>
    [Serializable]
    public class ScriptResultData
    {
        /// <summary>output 列表的行数上限：超出的 log()/print()/dump() 不捕获，计入 output_truncated。</summary>
        public const int MaxOutputEntries = 500;

        /// <summary>output 列表的累计字符预算：防止少数超长行（大对象 dump）撑爆响应。</summary>
        public const int MaxOutputTotalChars = 64 * 1024;

        /// <summary>objects 列表的条目上限：超出的创建对象不计入，计入 objects_truncated。</summary>
        public const int MaxObjectEntries = 200;

        /// <summary>
        /// 结果消息
        /// </summary>
        public string message = null!;

        /// <summary>
        /// 创建/修改的对象列表
        /// </summary>
        public List<ScriptObjectInfo> objects = new List<ScriptObjectInfo>();

        /// <summary>
        /// 输出行（用于调试）
        /// </summary>
        public List<string> output = new List<string>();

        /// <summary>
        /// 因 MaxOutputEntries/MaxOutputTotalChars 上限未捕获的输出行数（脚本本身正常执行完毕）。
        /// </summary>
        public int output_truncated;

        /// <summary>
        /// 因 MaxObjectEntries 上限未记录的创建对象数（对象确实创建了，只是不进列表）。
        /// </summary>
        public int objects_truncated;

        /// <summary>
        /// 返回值（最后一个表达式的值）
        /// </summary>
        public object? return_value = null;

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

        /// <summary>
        /// 脚本执行期间 Unity Console 产生的 Error/Exception 日志（如 PrefabUtility.SaveAsPrefabAsset
        /// 保存含 missing script 的 prefab 时 Unity 会打 LogError 但不抛异常）。
        /// Unity 内部 API 的失败不会进 errors（那只捕获脚本层异常），所以单独在此暴露，
        /// 让调用方得知"Unity 拒绝了这次操作"。仅 Error/Exception 级别（不含 Warning）。
        /// </summary>
        public List<string> unity_console_errors = new List<string>();

        // 条件序列化：未发生截断时不输出字段，正常响应零膨胀
        public bool ShouldSerializeoutput_truncated() => output_truncated > 0;
        public bool ShouldSerializeobjects_truncated() => objects_truncated > 0;
    }

    /// <summary>
    /// 脚本对象信息
    /// </summary>
    [Serializable]
    public class ScriptObjectInfo
    {
        public string name = null!;
        public string path = null!;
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
        public string message = null!;

        /// <summary>
        /// 相关代码片段
        /// </summary>
        public string? code;

        /// <summary>
        /// 错误阶段（lexer, parser, executor）
        /// </summary>
        public string phase = null!;

        /// <summary>
        /// 调用栈（运行时错误时可用）
        /// </summary>
        public string? stack_trace;

        /// <summary>
        /// 错误发生时的变量 dump（运行时错误时可用）
        /// </summary>
        public string? variable_dump;
    }

    /// <summary>
    /// 变量类型绑定的来源（2026-10 var 语义收紧）：赋值失败消息按来源区分措辞
    /// </summary>
    public enum VariableBindingKind
    {
        /// <summary>显式类型标注（int x = ...; / catch (Exception ex) 的标注绑定）</summary>
        Explicit,
        /// <summary>var 声明按初始化值运行时类型绑定（var x = 5 → Int32；foreach var 逐元素同）</summary>
        Initializer,
        /// <summary>foreach 迭代变量：只读槽位（C# CS1654 的运行时等价——赋值一律拒绝）</summary>
        LoopVariable,
    }

    /// <summary>
    /// 变量作用域
    /// </summary>
    public class VariableScope
    {
        public Dictionary<string, object?> Variables { get; } = new Dictionary<string, object?>();

        /// <summary>
        /// 带类型绑定的变量类型（显式标注，或 var 按初始化值运行时类型绑定——
        /// 2026-10 var 语义收紧；null 初始化的 var 不记录，保持无约束）
        /// </summary>
        public Dictionary<string, Type> VariableTypes { get; } = new Dictionary<string, Type>();

        /// <summary>
        /// 类型绑定的来源（与 VariableTypes 同键）。缺失视为 Explicit（历史语义：
        /// catch 子句等既有绑定点）
        /// </summary>
        public Dictionary<string, VariableBindingKind> VariableBindingKinds { get; }
            = new Dictionary<string, VariableBindingKind>();

        /// <summary>
        /// 函数体边界（NU-122，CallUserFunction 压入时置位）：最近的函数边界界定
        /// "本声明空间"——函数体（含嵌套块）与全局顶层及其他函数互为独立声明空间
        ///（C# 方法局部 vs 字段同名可遮蔽）。见 IsVariableDeclaredInParentScopes。
        /// </summary>
        public bool IsFunctionScope { get; set; }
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
        public string statement = null!;
    }
}
