using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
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
        /// 用户定义的函数（预扫描注册，支持前向引用）
        /// </summary>
        public Dictionary<string, Ast.FunctionDeclaration> UserFunctions { get; } = new Dictionary<string, Ast.FunctionDeclaration>();

        /// <summary>
        /// 当前函数调用深度
        /// </summary>
        public int CallDepth { get; set; }

        /// <summary>
        /// 最大函数调用深度
        /// </summary>
        public int MaxCallDepth { get; set; } = 50;

        /// <summary>
        /// 结果数据
        /// </summary>
        public ScriptResultData Result { get; } = new ScriptResultData();

        /// <summary>已捕获输出行的累计字符数（预算记账，不序列化）。</summary>
        private int _outputChars;

        /// <summary>
        /// 捕获一行脚本输出（log()/print()/dump()）。超过行数或字符预算时丢弃并计数，
        /// 防止大量/超长输出把响应撑过协议 256KB 上限——那样整个命令会失败而不是降级。
        /// </summary>
        public void AddOutput(string line)
        {
            if (Result.output.Count >= ScriptResultData.MaxOutputEntries ||
                _outputChars + line.Length > ScriptResultData.MaxOutputTotalChars)
            {
                Result.output_truncated++;
                return;
            }
            Result.output.Add(line);
            _outputChars += line.Length;
        }

        /// <summary>
        /// 记录一个脚本创建的对象。超过条目上限时丢弃并计数（对象已真实创建，只是不进列表）。
        /// </summary>
        public void AddObject(ScriptObjectInfo info)
        {
            if (Result.objects.Count >= ScriptResultData.MaxObjectEntries)
            {
                Result.objects_truncated++;
                return;
            }
            Result.objects.Add(info);
        }

        /// <summary>
        /// 默认导入的命名空间（无需脚本中显式 using）
        /// </summary>
        private static readonly string[] DefaultNamespaces = new[]
        {
            "System.Linq",
            "UnityEngine",
#if UNITY_EDITOR
            // 编辑器下默认导入 UnityEditor（AssetDatabase 等短名直达）；
            // Player 构建不编译此项，UnityEditor 程序集本就不存在于 Player
            "UnityEditor"
#endif
        };

        public ExecutionContext()
        {
            // 初始化全局作用域
            ScopeStack.Push(new VariableScope());

            // 导入默认命名空间
            foreach (var ns in DefaultNamespaces)
            {
                Usings.Add(ns);
            }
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
        /// 在当前作用域声明变量（带显式类型）
        /// </summary>
        public void DeclareVariable(string name, object value, Type declaredType)
        {
            CurrentScope.Variables[name] = value;
            CurrentScope.VariableTypes[name] = declaredType;
        }

        /// <summary>
        /// 获取变量的声明类型（从当前作用域向上查找），未找到返回 null
        /// </summary>
        public Type GetVariableDeclaredType(string name)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.VariableTypes.TryGetValue(name, out var type))
                    return type;
            }
            return null;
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
        // 512：城堡/关卡搭建类真实工作流（README 使用案例）的对象量级，100 会误伤；
        // 护栏性质不变（失控防线仍是超时 + MaxLoopCount，此处为第三层纵深）。
        // 注意与 Editor 侧 ExecutorSettings.DefaultMaxObjectCreateCount 保持同步（跨编译域无法合一）。
        public int MaxObjectCreateCount { get; set; } = 512;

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
        /// 源代码按行拆分的数组（用于代码上下文显示）
        /// </summary>
        public string[] SourceLines { get; set; }

        /// <summary>
        /// 获取指定行号的代码上下文（前后各 2 行）
        /// </summary>
        public string GetCodeContext(int line)
        {
            var lines = SourceLines;
            if (lines == null || lines.Length == 0 || line <= 0 || line > lines.Length)
                return null;

            var sb = new System.Text.StringBuilder();
            int startLine = System.Math.Max(1, line - 2);
            int endLine = System.Math.Min(lines.Length, line + 2);

            for (int i = startLine; i <= endLine; i++)
            {
                var lineContent = lines[i - 1];
                lineContent = lineContent.TrimEnd('\r');

                if (i == line)
                {
                    sb.AppendLine($"> {i,3} | {lineContent}  // ← here");
                }
                else
                {
                    sb.AppendLine($"  {i,3} | {lineContent}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 检查是否超时
        /// </summary>
        public bool CheckTimeout()
        {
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