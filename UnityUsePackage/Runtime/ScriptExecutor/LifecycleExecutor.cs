using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 生命周期执行器 - 提供持久化执行上下文，支持跨调用状态保持
    /// </summary>
    public class LifecycleExecutor : ExecutorBase
    {
        protected override Action<Statement> ExecuteStatementForCall => ExecuteStatement;

        /// <summary>
        /// 是否已初始化
        /// </summary>
        public bool IsInitialized { get; private set; }

        /// <summary>
        /// 最近一次错误信息
        /// </summary>
        public string LastError { get; private set; }

        /// <summary>
        /// 初始化执行器：解析脚本，执行顶层代码，注册函数
        /// </summary>
        /// <param name="script">脚本内容</param>
        /// <param name="contextObjectPath">上下文物体路径</param>
        /// <returns>null 表示成功，否则返回错误信息</returns>
        public string Initialize(string script, string contextObjectPath = null)
        {
            try
            {
                // 1-2. ANTLR 词法/语法分析（收集所有错误）
                var (program, parseErrors) = Antlr.AntlrDriver.Parse(script);

                if (parseErrors.Count > 0)
                {
                    var errors = string.Join("\n", parseErrors.Select(e => $"Line {e.Line}: {e.Message}"));
                    LastError = errors;
                    return errors;
                }

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(program);

                // 4. 初始化上下文
                InitializeContext(contextObjectPath);
                _context.SourceLines = script.Split('\n');

                // 5. 预扫描：注册所有函数声明
                foreach (var stmt in program.Statements)
                {
                    if (stmt is FunctionDeclaration funcDecl)
                    {
                        if (_context.UserFunctions.ContainsKey(funcDecl.Name))
                        {
                            LastError = $"Function '{funcDecl.Name}' is already defined (line {funcDecl.Line})";
                            return LastError;
                        }
                        _context.UserFunctions[funcDecl.Name] = funcDecl;
                    }
                }

                // 6. 执行顶层非函数语句
                foreach (var stmt in program.Statements)
                {
                    if (stmt is FunctionDeclaration) continue;
                    ExecuteStatement(stmt);
                }

                IsInitialized = true;
                LastError = null;
                return null;
            }
            catch (ScriptSafetyException ex)
            {
                LastError = $"Safety violation: {ex.Message}";
                return LastError;
            }
            catch (ScriptRuntimeException ex)
            {
                LastError = $"Runtime error at line {ex.Line}: {ex.Message}";
                return LastError;
            }
            catch (ReturnException)
            {
                // 顶层 return = 初始化提前完成（C# 顶层语句同款语义），不算失败：
                // 函数已在步骤 5 注册，顶层局部状态保留
                IsInitialized = true;
                LastError = null;
                return null;
            }
            catch (Exception ex)
            {
                LastError = $"Initialization error: {ex.Message}";
                return LastError;
            }
        }

        /// <summary>
        /// 调用已注册的用户函数
        /// </summary>
        /// <param name="name">函数名</param>
        /// <param name="args">参数</param>
        /// <returns>函数返回值（无 return 则 null）</returns>
        public object CallFunction(string name, object[] args = null)
        {
            if (!IsInitialized)
            {
                LastError = "Executor not initialized";
                return null;
            }

            if (!_context.UserFunctions.TryGetValue(name, out var func))
            {
                // 函数不存在不算错误，静默返回
                return null;
            }

            // 重置计时/计数器，避免累积值导致误判
            _context.StartTime = DateTime.Now;
            _context.LoopCount = 0;
            _context.ObjectCreateCount = 0;
            _context.IsTimeout = false;

            try
            {
                var result = CallUserFunction(func, args ?? Array.Empty<object>(), func.Line, func.Column, ExecuteStatement);
                LastError = null;   // 成功调用清除上次错误——错误不跨调用驻留（恢复后 Inspector 不再显示旧错）
                return result;
            }
            catch (ScriptRuntimeException ex)
            {
                LastError = $"Runtime error in '{name}' at line {ex.Line}: {ex.Message}";
                Debug.LogError($"[UcmdBehaviour] {LastError}");
                return null;
            }
            catch (Exception ex)
            {
                LastError = $"Error in '{name}': {ex.Message}";
                Debug.LogError($"[UcmdBehaviour] {LastError}");
                return null;
            }
        }

        /// <summary>
        /// 覆盖上下文物体的 gameObject/transform 内置变量。
        /// 基类 InitializeContext 已修正顺序(先 RegisterVariables 默认值、再 SetupContextObject),
        /// 此方法保留用于初始化后显式改绑到指定物体(如 UcmdBehaviour 绑定宿主组件)。
        /// </summary>
        public void SetContextObject(GameObject go)
        {
            if (_context == null || go == null) return;
            _context.BuiltinVariables["gameObject"] = go;
            _context.BuiltinVariables["transform"] = go.transform;
        }

        /// <summary>
        /// 获取全局作用域中的变量值
        /// </summary>
        public object GetVariable(string name)
        {
            if (_context == null) return null;

            // 先查找 builtin 变量
            if (_context.BuiltinVariables.TryGetValue(name, out var builtinVal))
                return builtinVal;

            // 查找用户变量（从全局 scope）
            if (_context.TryGetVariable(name, out var val))
                return val;

            return null;
        }

        /// <summary>
        /// 设置全局作用域中的变量值
        /// </summary>
        public bool SetVariable(string name, object value)
        {
            if (_context == null) return false;
            return _context.SetVariable(name, value);
        }

        /// <summary>
        /// 列出全局 scope 中的用户变量名
        /// </summary>
        public string[] GetVariableNames()
        {
            if (_context == null) return Array.Empty<string>();
            // 全局 scope 是栈底的 scope
            var scopes = _context.ScopeStack.ToArray();
            if (scopes.Length == 0) return Array.Empty<string>();
            // 栈底是全局 scope（Stack 逆序：数组末尾是栈底）
            var globalScope = scopes[scopes.Length - 1];
            return globalScope.Variables.Keys.ToArray();
        }

        /// <summary>
        /// 列出已注册的函数名
        /// </summary>
        public string[] GetFunctionNames()
        {
            if (_context == null) return Array.Empty<string>();
            return _context.UserFunctions.Keys.ToArray();
        }

        /// <summary>
        /// 检查函数是否存在
        /// </summary>
        public bool HasFunction(string name)
        {
            if (_context == null) return false;
            return _context.UserFunctions.ContainsKey(name);
        }

        /// <summary>
        /// 获取参数元数据（用于 Inspector 展示）
        /// </summary>
        public Dictionary<string, ScriptParameterHelper.ParamInfo> ParamInfo { get; set; }

        /// <summary>
        /// 执行单条语句
        /// </summary>
        private void ExecuteStatement(Statement stmt)
        {
            if (stmt == null) return;

            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

            if (_context.CheckTimeout())
            {
                throw new ScriptRuntimeException(0, 0, "Script execution timeout");
            }

            switch (stmt)
            {
                case VarDeclaration varDecl:
                    ExecuteVarDeclaration(varDecl);
                    break;

                case Assignment assignment:
                    ExecuteAssignment(assignment);
                    break;

                case ExpressionStatement exprStmt:
                    ExecuteExpressionStatement(exprStmt);
                    break;

                case IfStatement ifStmt:
                    ExecuteIfStatement(ifStmt, ExecuteStatement);
                    break;

                case ForStatement forStmt:
                    ExecuteForStatement(forStmt, ExecuteStatement);
                    break;

                case ForEachStatement forEachStmt:
                    ExecuteForEachStatement(forEachStmt, ExecuteStatement);
                    break;

                case WhileStatement whileStmt:
                    ExecuteWhileStatement(whileStmt, ExecuteStatement);
                    break;

                case DoWhileStatement doWhileStmt:
                    ExecuteDoWhileStatement(doWhileStmt, ExecuteStatement);
                    break;

                case SwitchStatement switchStmt:
                    ExecuteSwitchStatement(switchStmt, ExecuteStatement);
                    break;

                case BlockStatement block:
                    ExecuteBlock(block, ExecuteStatement);
                    break;

                case BreakStatement:
                    throw new BreakException();

                case ContinueStatement:
                    throw new ContinueException();

                case ReturnStatement returnStmt:
                    throw new ReturnException { Value = ExecuteReturnStatement(returnStmt) };

                case UsingStatement usingStmt:
                    ExecuteUsingStatement(usingStmt);
                    break;

                case UsingResourceStatement usingRes:
                    ExecuteUsingResourceStatement(usingRes);
                    break;

                case TryStatement tryStmt:
                    // 与主执行器同款：try-catch-finally 真语义（ExecuteTryStatement）
                    ExecuteTryStatement(tryStmt);
                    break;

                case ThrowStatement throwStmt:
                    ExecuteThrowStatement(throwStmt);
                    break;

                case MultiVarDeclaration multiDecl:
                    // 多变量声明（var a = 1, b = 2;）：逐个声明，无额外作用域（与主执行器/C# 一致）
                    foreach (var decl in multiDecl.Declarations)
                        ExecuteVarDeclaration(decl);
                    break;

                case FunctionDeclaration funcDecl:
                    // 运行时遇到函数声明直接注册
                    if (_context.UserFunctions.ContainsKey(funcDecl.Name))
                    {
                        throw new ScriptRuntimeException(funcDecl.Line, funcDecl.Column,
                            $"Function '{funcDecl.Name}' is already defined.");
                    }
                    _context.UserFunctions[funcDecl.Name] = funcDecl;
                    break;
            }
        }
    }
}
