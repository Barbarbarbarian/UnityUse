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
            // 使用基类的初始化方法
            InitializeContext(contextObjectPath);

            // 保存源代码行用于错误上下文显示
            _sourceLines = sourceCode?.Split('\n') ?? Array.Empty<string>();

            // 计时总执行时间
            var totalStopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                foreach (var stmt in program.Statements)
                {
                    if (_context.CheckTimeout())
                    {
                        totalStopwatch.Stop();
                        var execTime = totalStopwatch.Elapsed.TotalMilliseconds;
                        _context.Result.total_execution_time_ms = execTime;
                        return ScriptResult.Fail(stmt?.Line ?? 0, stmt?.Column ?? 0,
                            "Script execution timeout", executionTimeMs: execTime);
                    }

                    ExecuteStatement(stmt);
                }

                // 将慢语句警告复制到结果中
                CopySlowStatementWarnings();

                totalStopwatch.Stop();
                _context.Result.total_execution_time_ms = totalStopwatch.Elapsed.TotalMilliseconds;
                return ScriptResult.Success(_context.Result);
            }
            catch (ReturnException)
            {
                // return 语句正常结束
                CopySlowStatementWarnings();
                totalStopwatch.Stop();
                _context.Result.total_execution_time_ms = totalStopwatch.Elapsed.TotalMilliseconds;
                return ScriptResult.Success(_context.Result);
            }
            catch (ScriptRuntimeException ex)
            {
                totalStopwatch.Stop();
                var execTime = totalStopwatch.Elapsed.TotalMilliseconds;
                _context.Result.total_execution_time_ms = execTime;
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(ex.Line);
                return ScriptResult.Fail(ex.Line, ex.Column, message, code: codeContext, stackTrace: stackTrace, executionTimeMs: execTime);
            }
            catch (Exception ex)
            {
                totalStopwatch.Stop();
                var execTime = totalStopwatch.Elapsed.TotalMilliseconds;
                _context.Result.total_execution_time_ms = execTime;
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = GetCodeContext(_context.CurrentLine);
                return ScriptResult.Fail(_context.CurrentLine, _context.CurrentColumn, $"Runtime error: {message}", code: codeContext, stackTrace: stackTrace, executionTimeMs: execTime);
            }
        }

        /// <summary>
        /// 将慢语句警告复制到结果中
        /// </summary>
        private void CopySlowStatementWarnings()
        {
            if (_context.SlowStatementWarnings.Count > 0)
            {
                _context.Result.slow_statement_warnings.AddRange(_context.SlowStatementWarnings);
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

            // 计时执行语句
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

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

                case BlockStatement block:
                    ExecuteBlock(block, ExecuteStatement);
                    break;

                case BreakStatement:
                    throw new BreakException();

                case ContinueStatement:
                    throw new ContinueException();

                case ReturnStatement returnStmt:
                    ExecuteReturnStatement(returnStmt);
                    throw new ReturnException();

                case UsingStatement usingStmt:
                    ExecuteUsingStatement(usingStmt);
                    break;
            }

            stopwatch.Stop();

            // 检查慢语句
            if (_context.SlowStatementThresholdMs > 0 &&
                stopwatch.Elapsed.TotalMilliseconds > _context.SlowStatementThresholdMs)
            {
                _context.SlowStatementWarnings.Add(new SlowStatementWarning
                {
                    line = stmt.Line,
                    column = stmt.Column,
                    execution_time_ms = stopwatch.Elapsed.TotalMilliseconds,
                    statement = GetStatementDescription(stmt)
                });
            }
        }

        private string GetStatementDescription(Statement stmt)
        {
            return stmt switch
            {
                VarDeclaration v => $"var {v.Name} = ...",
                Assignment a => "assignment",
                ExpressionStatement e => "expression",
                IfStatement i => $"if ({i.Condition})",
                ForStatement f => "for loop",
                ForEachStatement fe => $"foreach ({fe.VariableName})",
                WhileStatement w => $"while ({w.Condition})",
                BlockStatement b => $"block ({b.Statements.Count} statements)",
                BreakStatement => "break",
                ContinueStatement => "continue",
                ReturnStatement r => r.Value != null ? "return ..." : "return",
                UsingStatement u => $"using {u.Namespace}",
                _ => stmt.GetType().Name
            };
        }

        #endregion
    }
}
