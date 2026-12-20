using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// break 控制流异常
    /// </summary>
    internal class BreakException : Exception
    {
        /// <summary>
        /// true = HandleBreak 完成帧栈调整后抛出的"继续执行"信号;
        /// false = try 块/函数体等原子执行区内部逃逸出的控制流(帧未推进,直接重入会无限重执行同一语句)
        /// </summary>
        public bool IsSignal;
    }

    /// <summary>
    /// continue 控制流异常
    /// </summary>
    internal class ContinueException : Exception
    {
        /// <summary>同 BreakException.IsSignal</summary>
        public bool IsSignal;
    }

    /// <summary>
    /// return 控制流异常
    /// </summary>
    internal class ReturnException : Exception
    {
        /// <summary>
        /// return 的值。必须随异常携带:返回值若只存在 _context.Result.return_value 槽里,
        /// 穿透 finally 时会被 finally 内的表达式语句覆写(它们无条件写同一个槽),
        /// 函数会静默返回 null——值跟异常走则不受影响
        /// </summary>
        public object Value;
    }

    /// <summary>
    /// 执行引擎
    /// </summary>
    internal class Executor : ExecutorBase
    {
        protected override Action<Statement> ExecuteStatementForCall => ExecuteStatement;
        /// <summary>
        /// 执行 AST 程序
        /// </summary>
        public ScriptResult Execute(Program program, string sourceCode = null, string contextObjectPath = null)
        {
            // 计时总执行时间
            var totalStopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                // 使用基类的初始化方法。放在 try 内:context_object_path 未命中抛出的
                // ScriptRuntimeException 要变成结构化失败结果,而不是裸逃给调用方
                InitializeContext(contextObjectPath);

                // 保存源代码行用于错误上下文显示
                _context.SourceLines = sourceCode?.Split('\n') ?? Array.Empty<string>();

                // 预扫描：注册所有函数声明（支持前向引用）
                foreach (var stmt in program.Statements)
                {
                    if (stmt is FunctionDeclaration funcDecl)
                        RegisterFunction(funcDecl);
                }

                foreach (var stmt in program.Statements)
                {
                    // 语句边界：Editor 注入的取消进度条在此检查（Player/未注入时为 null 零开销）
                    _context.OnStatementBoundary?.Invoke();

                    // 跳过函数声明（已在预扫描中注册）
                    if (stmt is FunctionDeclaration) continue;

                    ExecuteStatement(stmt);
                }

                // 将慢语句警告复制到结果中
                CopySlowStatementWarnings();

                totalStopwatch.Stop();
                _context.Result.total_execution_time_ms = totalStopwatch.Elapsed.TotalMilliseconds;
                return CompleteResult(null);
            }
            catch (ReturnException rex)
            {
                // return 语句正常结束。值取异常携带(槽可能被 finally 内表达式语句覆写过)
                _context.Result.return_value = rex.Value;
                CopySlowStatementWarnings();
                totalStopwatch.Stop();
                _context.Result.total_execution_time_ms = totalStopwatch.Elapsed.TotalMilliseconds;
                return CompleteResult(null);
            }
            catch (ScriptRuntimeException ex)
            {
                totalStopwatch.Stop();
                var execTime = totalStopwatch.Elapsed.TotalMilliseconds;
                _context.Result.total_execution_time_ms = execTime;
                // 无位置的 SRE 回退到当前语句（NU-92）：反射层在方法解析/参数转换处抛出的
                // "Method not found" 之类不带行列，此前原样报 line/column -1——agent 拿不到任何
                // 定位。与下方非 SRE 分支同一口径（CurrentLine/CurrentColumn = 正在执行的语句）；
                // 还没开始执行任何语句就失败的保持 -1
                var errorLine = ex.Line >= 0 ? ex.Line : _context.CurrentLine > 0 ? _context.CurrentLine : ex.Line;
                var errorColumn = ex.Line >= 0 ? ex.Column : _context.CurrentLine > 0 ? _context.CurrentColumn : ex.Column;
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = _context.GetCodeContext(errorLine);
                var dump = GenerateErrorDump();
                AddLastCreatedHint();
                return CompleteResult(ScriptResult.Fail(errorLine, errorColumn, message, code: codeContext, stackTrace: stackTrace, variableDump: dump, executionTimeMs: execTime, data: _context.Result));
            }
            catch (Exception ex)
            {
                totalStopwatch.Stop();
                var execTime = totalStopwatch.Elapsed.TotalMilliseconds;
                _context.Result.total_execution_time_ms = execTime;
                var (message, stackTrace) = UnwrapException(ex);
                var codeContext = _context.GetCodeContext(_context.CurrentLine);
                var dump = GenerateErrorDump();
                AddLastCreatedHint();
                return CompleteResult(ScriptResult.Fail(_context.CurrentLine, _context.CurrentColumn, $"Runtime error: {message}", code: codeContext, stackTrace: stackTrace, variableDump: dump, executionTimeMs: execTime, data: _context.Result));
            }
            finally
            {
                // 生命周期闩锁（2026-10 lambda 批次）：脚本世界随 Execute 结束——之后被晚调用的
                // lambda 报干净错误（ScriptLambda.InvokeBody 检查），覆盖惰性 IEnumerable 被存进
                // 组件字段后晚枚举的漏网。LifecycleExecutor 刻意不置位：组件存活期内合法
                _context.IsExecutionComplete = true;
            }
        }

        /// <summary>
        /// 所有结果出口的汇合点（NU-100）：闩锁关闭前处理 return_value——成功时实体化可达的、建在脚本
        /// lambda 上的惰性序列并检查每个序列的长度，失败时只把惰性序列换成占位说明。不处理的话惰性序列
        /// 会在响应序列化时才被枚举，撞上已关闭的闩锁，整个响应塌成兜底信封。处理本身失败（有序列超过
        /// 上限 / lambda 体内抛错）按脚本失败报告，位置是产出返回值的那条语句，返回值整个不回传。
        /// failure 为 null 表示脚本成功。
        /// </summary>
        private ScriptResult CompleteResult(ScriptResult failure)
        {
            var succeeded = failure == null;
            try
            {
                LazyResultMaterializer.Process(_context.Result, _context, succeeded);
            }
            catch (Exception ex) when (succeeded)
            {
                // 返回值整个换掉：它还含着没处理完的惰性序列（会在序列化时撞上已关闭的闩锁，落回兜底
                // 信封），或者正是那个超限的序列（留在响应里等于把要拦的东西放出去）
                _context.Result.return_value = LazyResultMaterializer.WithheldStub(
                    ex is ReturnedSequenceTooLongException, _context);
                var (message, stackTrace) = UnwrapException(ex);
                var prefix = ex is ScriptRuntimeException ? "" : "Runtime error: ";
                var dump = GenerateErrorDump();
                AddLastCreatedHint();
                return ScriptResult.Fail(_context.CurrentLine, _context.CurrentColumn, prefix + message,
                    code: _context.GetCodeContext(_context.CurrentLine), stackTrace: stackTrace,
                    variableDump: dump, executionTimeMs: _context.Result.total_execution_time_ms, data: _context.Result);
            }
            return failure ?? ScriptResult.Success(_context.Result);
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

        #region Statement Execution

        /// <summary>
        /// 注册用户定义函数
        /// </summary>
        private void RegisterFunction(FunctionDeclaration decl)
        {
            if (_context.UserFunctions.ContainsKey(decl.Name))
            {
                throw new ScriptRuntimeException(decl.Line, decl.Column,
                    $"Function '{decl.Name}' is already defined.");
            }
            _context.UserFunctions[decl.Name] = decl;
        }

        /// <summary>
        /// 执行单条语句
        /// </summary>
        private void ExecuteStatement(Statement stmt)
        {
            if (stmt == null) return;

            // 更新当前执行位置（用于错误报告）
            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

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
                    ExecuteTryStatement(tryStmt);
                    break;

                case ThrowStatement throwStmt:
                    ExecuteThrowStatement(throwStmt);
                    break;

                case MultiVarDeclaration multiDecl:
                    // 多变量声明（var a = 1, b = 2;）：逐个声明，无额外作用域（与 C# 一致）
                    foreach (var decl in multiDecl.Declarations)
                        ExecuteVarDeclaration(decl);
                    break;

                case FunctionDeclaration funcDecl:
                    RegisterFunction(funcDecl);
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
            return StatementDescriptor.Describe(stmt);
        }

        /// <summary>
        /// 生成错误时的变量 dump
        /// </summary>
        /// <summary>
        /// D4-a（2026-10-29 评测）：失败出口披露最后创建的对象。环形缓冲覆盖 GameObject/
        /// 组件/SO 等 Object 派生（result.objects 列表只收 GameObject——非 GameObject
        /// 创建物此前在任何失败里都不可见）。对象创建限流文案已含同款信息，双通道容忍。
        /// </summary>
        private void AddLastCreatedHint()
        {
            var lastCreated = _context.DescribeLastCreatedObjects();
            if (lastCreated == null) return;
            _context.RuntimeHints.Add(new LlmHint
            {
                code = HintCodes.LastCreatedObjects,
                message = lastCreated,
                suggestion = "The script failed partway; these are the most recent objects it created. Failures do not roll back — decide cleanup yourself (beware: a later SaveAssets can absorb orphan ScriptableObjects into assets)."
            });
        }

        private string GenerateErrorDump()
        {
            try
            {
                return BuiltinFunctions.GenerateVariableDump(_context);
            }
            catch
            {
                // dump 失败降级 null：错误本身仍会正常报告，变量 dump 只是附加诊断
                return null;
            }
        }

        #endregion
    }
}
