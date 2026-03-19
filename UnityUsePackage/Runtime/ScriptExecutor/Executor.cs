using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// break 控制流异常
    /// </summary>
    internal class BreakException : Exception { }

    /// <summary>
    /// continue 控制流异常
    /// </summary>
    internal class ContinueException : Exception { }

    /// <summary>
    /// return 控制流异常
    /// </summary>
    internal class ReturnException : Exception { }

    /// <summary>
    /// 执行引擎
    /// </summary>
    public class Executor : ExecutorBase
    {
        private string[] _sourceLines;

        /// <summary>
        /// 执行 AST 程序
        /// </summary>
        public ScriptResult Execute(Program program, string sourceCode = null, string contextObjectPath = null)
        {
            _context = new ExecutionContext
            {
                StartTime = DateTime.Now,
                ContextObjectPath = contextObjectPath
            };

            // 保存源代码行用于错误上下文显示
            _sourceLines = sourceCode?.Split('\n') ?? Array.Empty<string>();

            // 设置上下文物体
            if (!string.IsNullOrEmpty(contextObjectPath))
            {
                var contextObj = GameObject.Find(contextObjectPath);
                if (contextObj != null)
                {
                    _context.BuiltinVariables["gameObject"] = contextObj;
                    _context.BuiltinVariables["transform"] = contextObj.transform;
                }
            }

            // 注册预定义变量
            BuiltinFunctions.RegisterVariables(_context);

            try
            {
                foreach (var stmt in program.Statements)
                {
                    if (_context.CheckTimeout())
                    {
                        return ScriptResult.Fail(stmt?.Line ?? 0, stmt?.Column ?? 0,
                            "Script execution timeout");
                    }

                    ExecuteStatement(stmt);
                }

                return ScriptResult.Success(_context.Result);
            }
            catch (ReturnException)
            {
                // return 语句正常结束
                return ScriptResult.Success(_context.Result);
            }
            catch (ScriptRuntimeException ex)
            {
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(ex.Line);
                return ScriptResult.Fail(ex.Line, ex.Column, message, code: codeContext, stackTrace: stackTrace);
            }
            catch (Exception ex)
            {
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(_context.CurrentLine);
                return ScriptResult.Fail(_context.CurrentLine, _context.CurrentColumn, $"Runtime error: {message}", code: codeContext, stackTrace: stackTrace);
            }
        }

        /// <summary>
        /// 获取错误位置的代码上下文
        /// </summary>
        private string GetCodeContext(int errorLine)
        {
            if (_sourceLines.Length == 0 || errorLine <= 0 || errorLine > _sourceLines.Length)
                return null;

            var sb = new System.Text.StringBuilder();
            int startLine = Math.Max(1, errorLine - 2);
            int endLine = Math.Min(_sourceLines.Length, errorLine + 2);

            for (int i = startLine; i <= endLine; i++)
            {
                var lineContent = _sourceLines[i - 1];
                // 移除可能的 \r
                lineContent = lineContent.TrimEnd('\r');

                if (i == errorLine)
                {
                    sb.AppendLine($"> {i,3} | {lineContent}  // ← 这里");
                }
                else
                {
                    sb.AppendLine($"  {i,3} | {lineContent}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        #region Statement Execution

        private void ExecuteStatement(Statement stmt)
        {
            if (stmt == null) return;

            // 更新当前执行位置（用于错误报告）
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
                    var value = EvaluateExpression(exprStmt.Expression);
                    _context.Result.return_value = value;
                    break;

                case IfStatement ifStmt:
                    ExecuteIfStatement(ifStmt);
                    break;

                case ForStatement forStmt:
                    ExecuteForStatement(forStmt);
                    break;

                case ForEachStatement forEachStmt:
                    ExecuteForEachStatement(forEachStmt);
                    break;

                case WhileStatement whileStmt:
                    ExecuteWhileStatement(whileStmt);
                    break;

                case BlockStatement block:
                    ExecuteBlock(block);
                    break;

                case BreakStatement:
                    throw new BreakException();

                case ContinueStatement:
                    throw new ContinueException();

                case ReturnStatement returnStmt:
                    object returnValue = null;
                    if (returnStmt.Value != null)
                    {
                        returnValue = EvaluateExpression(returnStmt.Value);
                    }
                    _context.Result.return_value = returnValue;
                    throw new ReturnException();

                case UsingStatement usingStmt:
                    ExecuteUsingStatement(usingStmt);
                    break;
            }
        }

        private void ExecuteUsingStatement(UsingStatement stmt)
        {
            if (!_context.Usings.Contains(stmt.Namespace))
            {
                _context.Usings.Add(stmt.Namespace);
            }
        }

        private void ExecuteVarDeclaration(VarDeclaration stmt)
        {
            // 检查是否在当前作用域重复声明（同级作用域）
            if (_context.IsVariableDeclaredInCurrentScope(stmt.Name))
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    $"Variable '{stmt.Name}' is already declared in the current scope.");
            }

            // 检查是否在父作用域已声明（子作用域不能隐藏父作用域变量）
            if (_context.IsVariableDeclaredInParentScopes(stmt.Name))
            {
                throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                    $"Variable '{stmt.Name}' is already declared in an outer scope and cannot be redeclared.");
            }

            object value = null;
            if (stmt.Initializer != null)
            {
                value = EvaluateExpression(stmt.Initializer);
            }

            _context.DeclareVariable(stmt.Name, value);
        }

        private void ExecuteAssignment(Assignment stmt)
        {
            var value = EvaluateExpression(stmt.Value);
            AssignValue(stmt.Target, value);
        }

        private void ExecuteIfStatement(IfStatement stmt)
        {
            var condition = EvaluateExpression(stmt.Condition);
            var isTrue = IsTruthy(condition);

            if (isTrue)
            {
                ExecuteStatement(stmt.ThenBranch);
            }
            else if (stmt.ElseBranch != null)
            {
                ExecuteStatement(stmt.ElseBranch);
            }
        }

        private void ExecuteForStatement(ForStatement stmt)
        {
            // 进入新作用域（用于初始化、条件和迭代器）
            _context.EnterScope();
            try
            {
                // 初始化
                if (stmt.Initializer != null)
                {
                    ExecuteStatement(stmt.Initializer);
                }

                // 循环
                while (true)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 条件
                    if (stmt.Condition != null)
                    {
                        var condition = EvaluateExpression(stmt.Condition);
                        if (!IsTruthy(condition)) break;
                    }

                    // 循环体（在新作用域中执行）
                    _context.EnterScope();
                    try
                    {
                        ExecuteStatement(stmt.Body);
                    }
                    catch (BreakException)
                    {
                        break;
                    }
                    catch (ContinueException)
                    {
                        // 继续执行迭代器
                    }
                    finally
                    {
                        _context.ExitScope();
                    }

                    // 迭代器
                    if (stmt.Iterator != null)
                    {
                        ExecuteStatement(stmt.Iterator);
                    }
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        private void ExecuteForEachStatement(ForEachStatement stmt)
        {
            var iterable = EvaluateExpression(stmt.Iterable);

            if (iterable is IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        // 在当前作用域声明迭代变量
                        _context.DeclareVariable(stmt.VariableName, item);

                        ExecuteStatement(stmt.Body);
                    }
                    catch (BreakException)
                    {
                        break;
                    }
                    catch (ContinueException)
                    {
                        // 继续下一次迭代
                    }
                    finally
                    {
                        _context.ExitScope();
                    }
                }
            }
        }

        private void ExecuteWhileStatement(WhileStatement stmt)
        {
            while (true)
            {
                if (_context.CheckLoopLimit())
                {
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        "Loop iteration limit exceeded");
                }

                var condition = EvaluateExpression(stmt.Condition);
                if (!IsTruthy(condition)) break;

                // 循环体在新作用域中执行
                _context.EnterScope();
                try
                {
                    ExecuteStatement(stmt.Body);
                }
                catch (BreakException)
                {
                    break;
                }
                catch (ContinueException)
                {
                    // 继续下一次循环
                }
                finally
                {
                    _context.ExitScope();
                }
            }
        }

        private void ExecuteBlock(BlockStatement block)
        {
            // 进入新作用域
            _context.EnterScope();
            try
            {
                foreach (var stmt in block.Statements)
                {
                    ExecuteStatement(stmt);
                }
            }
            finally
            {
                _context.ExitScope();
            }
        }

        #endregion

        #region Exception Handling

        /// <summary>
        /// 解包异常，获取真实的错误信息和调用栈
        /// </summary>
        private (string message, string stackTrace) UnwrapException(Exception ex)
        {
            var message = ex.Message;
            var stackTrace = ex.StackTrace;

            // 解包 TargetInvocationException 等包装异常
            var current = ex;
            while (current.InnerException != null)
            {
                current = current.InnerException;
                // 使用内部异常的消息（更具体）
                message = current.Message;
                // 只使用内部异常的调用栈（不合并解释器内部的栈）
                if (!string.IsNullOrEmpty(current.StackTrace))
                {
                    stackTrace = current.StackTrace;
                }
            }

            // 过滤掉解释器内部的调用栈帧
            stackTrace = FilterStackTrace(stackTrace);

            return (message, stackTrace);
        }

        /// <summary>
        /// 过滤掉脚本解释器内部的调用栈帧
        /// </summary>
        private string FilterStackTrace(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace)) return stackTrace;

            var lines = stackTrace.Split('\n');
            var filtered = new List<string>();

            foreach (var line in lines)
            {
                // 只过滤掉解释器内部的调用栈帧
                if (line.Contains("UnityUse.ScriptExecutor"))
                    continue;
                filtered.Add(line);
            }

            return string.Join("\n", filtered);
        }

        #endregion
    }
}
