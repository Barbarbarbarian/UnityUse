using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 单步执行结果
    /// </summary>
    public class StepResult
    {
        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete { get; set; }

        /// <summary>
        /// 当前执行的行号（1-based）
        /// </summary>
        public int CurrentLine { get; set; }

        /// <summary>
        /// 当前执行的列号（1-based）
        /// </summary>
        public int CurrentColumn { get; set; }

        /// <summary>
        /// 当前执行的语句描述
        /// </summary>
        public string StatementDescription { get; set; }

        /// <summary>
        /// 执行后的返回值（如果有）
        /// </summary>
        public object ReturnValue { get; set; }

        /// <summary>
        /// 变量快照（执行后）
        /// </summary>
        public VariableSnapshot Variables { get; set; }

        /// <summary>
        /// 是否有错误
        /// </summary>
        public bool HasError { get; set; }

        /// <summary>
        /// 错误信息
        /// </summary>
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// 变量快照
    /// </summary>
    public class VariableSnapshot
    {
        /// <summary>
        /// 用户变量
        /// </summary>
        public Dictionary<string, object> UserVariables { get; } = new();

        /// <summary>
        /// 内置变量
        /// </summary>
        public Dictionary<string, object> BuiltinVariables { get; } = new();

        /// <summary>
        /// 创建快照
        /// </summary>
        public static VariableSnapshot Create(ExecutionContext context)
        {
            var snapshot = new VariableSnapshot();

            // 复制所有作用域中的用户变量（从内到外，后面的覆盖前面的）
            foreach (var scope in context.ScopeStack.Reverse())
            {
                foreach (var kvp in scope.Variables)
                {
                    snapshot.UserVariables[kvp.Key] = kvp.Value;
                }
            }

            // 复制内置变量
            foreach (var kvp in context.BuiltinVariables)
            {
                snapshot.BuiltinVariables[kvp.Key] = kvp.Value;
            }

            return snapshot;
        }
    }

    /// <summary>
    /// 可单步执行的执行器
    /// </summary>
    public class SteppableExecutor : ExecutorBase
    {
        private Program _program;
        private int _currentIndex;
        private string[] _sourceLines;

        /// <summary>
        /// 当前执行的语句索引
        /// </summary>
        public int CurrentStatementIndex => _currentIndex;

        /// <summary>
        /// 总语句数
        /// </summary>
        public int TotalStatements => _program?.Statements.Count ?? 0;

        /// <summary>
        /// 当前行号（1-based，用于高亮）
        /// </summary>
        public int CurrentLine => _currentIndex < _program?.Statements.Count
            ? _program.Statements[_currentIndex].Line
            : 0;

        /// <summary>
        /// 当前列号（1-based）
        /// </summary>
        public int CurrentColumn => _currentIndex < _program?.Statements.Count
            ? _program.Statements[_currentIndex].Column
            : 0;

        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete => _currentIndex >= (_program?.Statements.Count ?? 0);

        /// <summary>
        /// 执行上下文（用于获取变量）
        /// </summary>
        public ExecutionContext Context => _context;

        /// <summary>
        /// 初始化单步执行器
        /// </summary>
        public bool Initialize(string scriptContent, string contextObjectPath = null)
        {
            try
            {
                // 1. 词法分析
                var lexer = new Lexer(scriptContent);
                var tokens = lexer.Tokenize();

                // 2. 语法分析
                var parser = new Parser(tokens);
                _program = parser.Parse();

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(_program);

                // 4. 初始化执行上下文
                _context = new ExecutionContext
                {
                    StartTime = DateTime.Now,
                    ContextObjectPath = contextObjectPath
                };

                // 保存源代码行用于显示
                _sourceLines = scriptContent?.Split('\n') ?? Array.Empty<string>();

                // 设置上下文物体
                if (!string.IsNullOrEmpty(contextObjectPath))
                {
                    var contextObj = UnityEngine.GameObject.Find(contextObjectPath);
                    if (contextObj != null)
                    {
                        _context.BuiltinVariables["gameObject"] = contextObj;
                        _context.BuiltinVariables["transform"] = contextObj.transform;
                    }
                }

                // 注册预定义变量
                BuiltinFunctions.RegisterVariables(_context);

                // 重置索引
                _currentIndex = 0;

                return true;
            }
            catch (Exception ex)
            {
                return false;
            }
        }

        /// <summary>
        /// 执行下一条语句
        /// </summary>
        public StepResult Step()
        {
            if (IsComplete)
            {
                return new StepResult
                {
                    IsComplete = true,
                    Variables = VariableSnapshot.Create(_context)
                };
            }

            var stmt = _program.Statements[_currentIndex];
            var line = stmt.Line;
            var column = stmt.Column;

            try
            {
                // 检查超时
                if (_context.CheckTimeout())
                {
                    return new StepResult
                    {
                        IsComplete = true,
                        HasError = true,
                        ErrorMessage = "Script execution timeout",
                        CurrentLine = line,
                        CurrentColumn = column
                    };
                }

                // 执行单条语句
                ExecuteSingleStatement(stmt);

                _currentIndex++;

                return new StepResult
                {
                    IsComplete = IsComplete,
                    CurrentLine = IsComplete ? line : CurrentLine,
                    CurrentColumn = IsComplete ? column : CurrentColumn,
                    StatementDescription = GetStatementDescription(stmt),
                    ReturnValue = _context.Result.return_value,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
            catch (ScriptRuntimeException ex)
            {
                return new StepResult
                {
                    IsComplete = true,
                    HasError = true,
                    ErrorMessage = ex.Message,
                    CurrentLine = ex.Line,
                    CurrentColumn = ex.Column,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
            catch (Exception ex)
            {
                return new StepResult
                {
                    IsComplete = true,
                    HasError = true,
                    ErrorMessage = $"Runtime error: {ex.Message}",
                    CurrentLine = line,
                    CurrentColumn = column,
                    Variables = VariableSnapshot.Create(_context)
                };
            }
        }

        /// <summary>
        /// 执行到结束
        /// </summary>
        public StepResult RunToCompletion()
        {
            StepResult result = null;

            while (!IsComplete)
            {
                result = Step();
                if (result.HasError) break;
            }

            return result ?? new StepResult
            {
                IsComplete = true,
                Variables = VariableSnapshot.Create(_context)
            };
        }

        /// <summary>
        /// 执行单条语句
        /// </summary>
        private void ExecuteSingleStatement(Statement stmt)
        {
            // 更新当前执行位置
            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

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
                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        foreach (var s in block.Statements)
                        {
                            ExecuteSingleStatement(s);
                        }
                    }
                    finally
                    {
                        _context.ExitScope();
                    }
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
                    _currentIndex = _program.Statements.Count; // 跳转到结束
                    break;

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

        #region Statement Execution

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
                ExecuteSingleStatement(stmt.ThenBranch);
            }
            else if (stmt.ElseBranch != null)
            {
                ExecuteSingleStatement(stmt.ElseBranch);
            }
        }

        private void ExecuteForStatement(ForStatement stmt)
        {
            // 进入新作用域（用于初始化、条件和迭代器）
            _context.EnterScope();
            try
            {
                // for 循环在单步模式下作为一个整体执行
                // 初始化
                if (stmt.Initializer != null)
                {
                    ExecuteSingleStatement(stmt.Initializer);
                }

                // 循环
                while (true)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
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
                        ExecuteSingleStatement(stmt.Body);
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
                        ExecuteSingleStatement(stmt.Iterator);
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

            if (iterable is System.Collections.IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
                    }

                    // 进入新作用域
                    _context.EnterScope();
                    try
                    {
                        // 在当前作用域声明迭代变量
                        _context.DeclareVariable(stmt.VariableName, item);
                        ExecuteSingleStatement(stmt.Body);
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
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column, "Loop iteration limit exceeded");
                }

                var condition = EvaluateExpression(stmt.Condition);
                if (!IsTruthy(condition)) break;

                // 循环体在新作用域中执行
                _context.EnterScope();
                try
                {
                    ExecuteSingleStatement(stmt.Body);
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

        #endregion

        #region Helpers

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
