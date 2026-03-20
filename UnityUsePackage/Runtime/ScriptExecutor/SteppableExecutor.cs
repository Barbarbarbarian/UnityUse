using System;
using System.Collections;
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

        /// <summary>
        /// 语句执行时间（毫秒）
        /// </summary>
        public double ExecutionTimeMs { get; set; }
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
    /// 可单步执行的执行器 - 使用执行栈模型支持 Step Into
    /// </summary>
    public class SteppableExecutor : ExecutorBase
    {
        /// <summary>
        /// 帧类型
        /// </summary>
        private enum FrameType
        {
            Program,        // 顶层程序
            Block,          // 语句块
            ForLoop,        // for 循环
            WhileLoop,      // while 循环
            ForEachLoop,    // foreach 循环
            IfBranch,       // if 分支
            ForLoopBody,    // for 循环体（不自动管理作用域）
            WhileLoopBody,  // while 循环体（不自动管理作用域）
            ForEachLoopBody // foreach 循环体（不自动管理作用域）
        }

        /// <summary>
        /// for 循环阶段
        /// </summary>
        private enum ForLoopPhase
        {
            Initializer,  // 初始化阶段
            Condition,    // 条件检查阶段
            Body,         // 循环体阶段
            Iterator      // 迭代器阶段
        }

        /// <summary>
        /// while 循环阶段
        /// </summary>
        private enum WhileLoopPhase
        {
            FirstCondition, // 第一次条件检查
            Body,           // 循环体阶段
            NextCondition   // 后续条件检查（需要先退出作用域）
        }

        /// <summary>
        /// foreach 循环阶段
        /// </summary>
        private enum ForEachLoopPhase
        {
            Init,           // 获取枚举器
            FirstCondition, // 第一次条件检查
            Body,           // 循环体阶段
            NextCondition   // 后续条件检查（需要先退出作用域）
        }

        /// <summary>
        /// 执行帧
        /// </summary>
        private class ExecutionFrame
        {
            public FrameType Type;
            public List<Statement> Statements;
            public int CurrentIndex;

            // For 循环专用
            public ForStatement ForStmt;
            public ForLoopPhase ForPhase;

            // While 循环专用
            public WhileStatement WhileStmt;
            public WhileLoopPhase WhilePhase;

            // ForEach 循环专用
            public ForEachStatement ForEachStmt;
            public ForEachLoopPhase ForEachPhase;
            public IEnumerator Enumerator;

            // If 专用
            public bool IsElseBranch;

            // 标记帧是否刚创建（需要执行第一条语句）
            public bool IsNewFrame = true;
        }

        private Program _program;
        private Stack<ExecutionFrame> _frameStack;
        private string[] _sourceLines;

        /// <summary>
        /// 总语句数
        /// </summary>
        public int TotalStatements => _program?.Statements.Count ?? 0;

        /// <summary>
        /// 当前执行位置（用于调试器显示）
        /// </summary>
        public int CurrentLine
        {
            get
            {
                if (_frameStack == null || _frameStack.Count == 0)
                    return 0;

                var frame = _frameStack.Peek();
                return GetCurrentLineFromFrame(frame);
            }
        }

        /// <summary>
        /// 当前列号（1-based）
        /// </summary>
        public int CurrentColumn
        {
            get
            {
                if (_frameStack == null || _frameStack.Count == 0)
                    return 0;

                var frame = _frameStack.Peek();
                return GetCurrentColumnFromFrame(frame);
            }
        }

        /// <summary>
        /// 是否执行完成
        /// </summary>
        public bool IsComplete => _frameStack == null || _frameStack.Count == 0;

        /// <summary>
        /// 即将执行的语句描述（用于调试器显示）
        /// </summary>
        public string PendingStatementDescription
        {
            get
            {
                if (IsComplete) return null;
                var frame = _frameStack.Peek();
                return GetStatementDescriptionFromFrame(frame);
            }
        }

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

                // 4. 初始化执行上下文（使用基类方法，确保与 Executor 行为一致）
                InitializeContext(contextObjectPath);

                // 保存源代码行用于显示
                _sourceLines = scriptContent?.Split('\n') ?? Array.Empty<string>();

                // 5. 初始化执行栈
                _frameStack = new Stack<ExecutionFrame>();

                // 创建顶层帧
                if (_program.Statements.Count > 0)
                {
                    var programFrame = new ExecutionFrame
                    {
                        Type = FrameType.Program,
                        Statements = _program.Statements,
                        CurrentIndex = 0
                    };
                    _frameStack.Push(programFrame);
                }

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

            var frame = _frameStack.Peek();
            var (line, column) = GetCurrentPosition(frame);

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

                // 执行单条语句并计时
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                var stmtDescription = ExecuteStep();
                stopwatch.Stop();

                // 获取执行后的位置（下一条语句的位置）
                var (nextLine, nextColumn) = IsComplete ? (line, column) : GetCurrentPosition(_frameStack.Peek());

                return new StepResult
                {
                    IsComplete = IsComplete,
                    CurrentLine = nextLine,
                    CurrentColumn = nextColumn,
                    StatementDescription = stmtDescription,
                    ReturnValue = _context.Result.return_value,
                    Variables = VariableSnapshot.Create(_context),
                    ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds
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
            catch (BreakException)
            {
                // 处理 break，继续执行下一步
                return Step();
            }
            catch (ContinueException)
            {
                // 处理 continue，继续执行下一步
                return Step();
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
        /// 执行单步操作
        /// </summary>
        private string ExecuteStep()
        {
            if (_frameStack.Count == 0)
                return null;

            var frame = _frameStack.Peek();

            // 根据帧类型处理
            switch (frame.Type)
            {
                case FrameType.ForLoop:
                    return ExecuteForLoopStep(frame);

                case FrameType.WhileLoop:
                    return ExecuteWhileLoopStep(frame);

                case FrameType.ForEachLoop:
                    return ExecuteForEachLoopStep(frame);

                default:
                    return ExecuteNormalStep(frame);
            }
        }

        /// <summary>
        /// 执行普通帧的单步（Program, Block, IfBranch）
        /// </summary>
        private string ExecuteNormalStep(ExecutionFrame frame)
        {
            if (frame.CurrentIndex >= frame.Statements.Count)
            {
                // 帧执行完毕，弹出
                PopFrame(frame);
                return null;
            }

            var stmt = frame.Statements[frame.CurrentIndex];
            _context.CurrentLine = stmt.Line;
            _context.CurrentColumn = stmt.Column;

            string description = GetStatementDescription(stmt);

            // 执行语句
            ExecuteStatementWithFrameManagement(stmt, frame);

            return description;
        }

        /// <summary>
        /// 执行语句，根据类型决定是否创建新帧
        /// </summary>
        private void ExecuteStatementWithFrameManagement(Statement stmt, ExecutionFrame currentFrame)
        {
            switch (stmt)
            {
                case VarDeclaration varDecl:
                    ExecuteVarDeclaration(varDecl);
                    AdvanceFrame(currentFrame);
                    break;

                case Assignment assignment:
                    ExecuteAssignment(assignment);
                    AdvanceFrame(currentFrame);
                    break;

                case ExpressionStatement exprStmt:
                    var value = EvaluateExpression(exprStmt.Expression);
                    _context.Result.return_value = value;
                    AdvanceFrame(currentFrame);
                    break;

                case IfStatement ifStmt:
                    // 评估条件，决定进入哪个分支
                    var condition = EvaluateExpression(ifStmt.Condition);
                    var isTrue = IsTruthy(condition);
                    Statement branch = isTrue ? ifStmt.ThenBranch : ifStmt.ElseBranch;

                    if (branch != null)
                    {
                        // 推进当前帧索引（下次回到这个帧时执行下一条语句）
                        currentFrame.CurrentIndex++;

                        // 将分支语句转换为语句列表并压入新帧
                        var branchStatements = StatementToList(branch);
                        if (branchStatements.Count > 0)
                        {
                            PushBlockFrame(branchStatements, FrameType.IfBranch);
                        }
                    }
                    else
                    {
                        // 没有分支可执行，直接推进
                        AdvanceFrame(currentFrame);
                    }
                    break;

                case ForStatement forStmt:
                    // 推进当前帧索引
                    currentFrame.CurrentIndex++;

                    // 压入 for 循环帧
                    PushForFrame(forStmt);
                    break;

                case WhileStatement whileStmt:
                    // 推进当前帧索引
                    currentFrame.CurrentIndex++;

                    // 压入 while 循环帧
                    PushWhileFrame(whileStmt);
                    break;

                case ForEachStatement forEachStmt:
                    // 推进当前帧索引
                    currentFrame.CurrentIndex++;

                    // 压入 foreach 循环帧
                    PushForEachFrame(forEachStmt);
                    break;

                case BlockStatement block:
                    if (block.Statements.Count > 0)
                    {
                        // 推进当前帧索引
                        currentFrame.CurrentIndex++;

                        // 压入块帧
                        PushBlockFrame(block.Statements, FrameType.Block);
                    }
                    else
                    {
                        AdvanceFrame(currentFrame);
                    }
                    break;

                case BreakStatement:
                    // 弹出直到循环帧，并标记需要退出循环
                    HandleBreak();
                    break;

                case ContinueStatement:
                    // 弹出直到循环帧，并标记需要继续下一次迭代
                    HandleContinue();
                    break;

                case ReturnStatement returnStmt:
                    _context.Result.return_value = ExecuteReturnStatement(returnStmt);
                    // 清空栈，结束执行
                    _frameStack.Clear();
                    break;

                case UsingStatement usingStmt:
                    ExecuteUsingStatement(usingStmt);
                    AdvanceFrame(currentFrame);
                    break;
            }
        }

        /// <summary>
        /// 推进帧索引
        /// </summary>
        private void AdvanceFrame(ExecutionFrame frame)
        {
            frame.CurrentIndex++;

            // 检查是否需要弹出帧
            if (frame.CurrentIndex >= frame.Statements.Count)
            {
                PopFrame(frame);
            }
        }

        /// <summary>
        /// 弹出帧
        /// </summary>
        private void PopFrame(ExecutionFrame frame)
        {
            if (_frameStack.Count > 0 && _frameStack.Peek() == frame)
            {
                _frameStack.Pop();

                // Block 和 IfBranch 需要退出作用域
                // 注意：循环体帧（ForLoopBody, WhileLoopBody, ForEachLoopBody）不在这里退出作用域
                // 它们的作用域由对应的循环帧管理
                if (frame.Type == FrameType.Block || frame.Type == FrameType.IfBranch)
                {
                    _context.ExitScope();
                }
            }
        }

        /// <summary>
        /// 压入块帧
        /// </summary>
        private void PushBlockFrame(List<Statement> statements, FrameType type)
        {
            _context.EnterScope();

            var frame = new ExecutionFrame
            {
                Type = type,
                Statements = statements,
                CurrentIndex = 0
            };
            _frameStack.Push(frame);
        }

        #region For Loop

        /// <summary>
        /// 压入 for 循环帧
        /// </summary>
        private void PushForFrame(ForStatement forStmt)
        {
            // 进入循环作用域
            _context.EnterScope();

            var frame = new ExecutionFrame
            {
                Type = FrameType.ForLoop,
                ForStmt = forStmt,
                Statements = new List<Statement>(), // for 循环不使用 Statements
                CurrentIndex = 0,
                ForPhase = ForLoopPhase.Initializer
            };
            _frameStack.Push(frame);
        }

        /// <summary>
        /// 执行 for 循环的单步
        /// </summary>
        private string ExecuteForLoopStep(ExecutionFrame frame)
        {
            var forStmt = frame.ForStmt;

            switch (frame.ForPhase)
            {
                case ForLoopPhase.Initializer:
                    // 执行初始化
                    if (forStmt.Initializer != null)
                    {
                        _context.CurrentLine = forStmt.Initializer.Line;
                        _context.CurrentColumn = forStmt.Initializer.Column;
                        ExecuteStatementDirect(forStmt.Initializer);
                        frame.ForPhase = ForLoopPhase.Condition;
                        return GetStatementDescription(forStmt.Initializer);
                    }
                    else
                    {
                        frame.ForPhase = ForLoopPhase.Condition;
                        return ExecuteForLoopStep(frame); // 继续下一阶段
                    }

                case ForLoopPhase.Condition:
                    // 检查循环限制
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(forStmt.Line, forStmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 评估条件
                    if (forStmt.Condition != null)
                    {
                        _context.CurrentLine = forStmt.Condition.Line;
                        _context.CurrentColumn = forStmt.Condition.Column;
                        var condition = EvaluateExpression(forStmt.Condition);
                        if (!IsTruthy(condition))
                        {
                            // 条件为假，退出循环
                            ExitForLoop(frame);
                            return $"for condition (false)";
                        }
                    }

                    frame.ForPhase = ForLoopPhase.Body;
                    return $"for condition (true)";

                case ForLoopPhase.Body:
                    // 执行循环体
                    if (forStmt.Body != null)
                    {
                        // 进入循环体作用域
                        _context.EnterScope();

                        // 获取循环体语句列表（展开 BlockStatement）
                        var bodyStatements = StatementToList(forStmt.Body);

                        if (bodyStatements.Count > 0)
                        {
                            // 创建循环体帧（使用 ForLoopBody 类型，不自动管理作用域）
                            var bodyFrame = new ExecutionFrame
                            {
                                Type = FrameType.ForLoopBody,
                                Statements = bodyStatements,
                                CurrentIndex = 0
                            };
                            _frameStack.Push(bodyFrame);
                        }

                        // 设置 for 循环帧的下一个阶段
                        frame.ForPhase = ForLoopPhase.Iterator;

                        return GetStatementDescription(forStmt.Body);
                    }
                    else
                    {
                        frame.ForPhase = ForLoopPhase.Iterator;
                        return ExecuteForLoopStep(frame);
                    }

                case ForLoopPhase.Iterator:
                    // 执行迭代器
                    if (forStmt.Iterator != null)
                    {
                        _context.CurrentLine = forStmt.Iterator.Line;
                        _context.CurrentColumn = forStmt.Iterator.Column;
                        ExecuteStatementDirect(forStmt.Iterator);

                        // 退出循环体作用域
                        _context.ExitScope();

                        frame.ForPhase = ForLoopPhase.Condition;
                        return GetStatementDescription(forStmt.Iterator);
                    }
                    else
                    {
                        // 退出循环体作用域
                        _context.ExitScope();

                        frame.ForPhase = ForLoopPhase.Condition;
                        return ExecuteForLoopStep(frame);
                    }

                default:
                    ExitForLoop(frame);
                    return null;
            }
        }

        /// <summary>
        /// 退出 for 循环
        /// </summary>
        private void ExitForLoop(ExecutionFrame frame)
        {
            // 退出循环作用域
            _context.ExitScope();

            // 弹出 for 循环帧
            if (_frameStack.Count > 0 && _frameStack.Peek() == frame)
            {
                _frameStack.Pop();
            }
        }

        #endregion

        #region While Loop

        /// <summary>
        /// 压入 while 循环帧
        /// </summary>
        private void PushWhileFrame(WhileStatement whileStmt)
        {
            var frame = new ExecutionFrame
            {
                Type = FrameType.WhileLoop,
                WhileStmt = whileStmt,
                Statements = new List<Statement>(),
                CurrentIndex = 0,
                WhilePhase = WhileLoopPhase.FirstCondition
            };
            _frameStack.Push(frame);
        }

        /// <summary>
        /// 执行 while 循环的单步
        /// </summary>
        private string ExecuteWhileLoopStep(ExecutionFrame frame)
        {
            var whileStmt = frame.WhileStmt;

            switch (frame.WhilePhase)
            {
                case WhileLoopPhase.FirstCondition:
                    // 检查循环限制
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(whileStmt.Line, whileStmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 评估条件
                    _context.CurrentLine = whileStmt.Condition.Line;
                    _context.CurrentColumn = whileStmt.Condition.Column;
                    var condition1 = EvaluateExpression(whileStmt.Condition);
                    if (!IsTruthy(condition1))
                    {
                        // 条件为假，退出循环
                        ExitWhileLoop(frame);
                        return $"while condition (false)";
                    }

                    frame.WhilePhase = WhileLoopPhase.Body;
                    return $"while condition (true)";

                case WhileLoopPhase.NextCondition:
                    // 退出上一次循环体的作用域
                    _context.ExitScope();

                    // 检查循环限制
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(whileStmt.Line, whileStmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 评估条件
                    _context.CurrentLine = whileStmt.Condition.Line;
                    _context.CurrentColumn = whileStmt.Condition.Column;
                    var condition2 = EvaluateExpression(whileStmt.Condition);
                    if (!IsTruthy(condition2))
                    {
                        // 条件为假，退出循环
                        ExitWhileLoop(frame);
                        return $"while condition (false)";
                    }

                    frame.WhilePhase = WhileLoopPhase.Body;
                    return $"while condition (true)";

                case WhileLoopPhase.Body:
                    // 执行循环体
                    if (whileStmt.Body != null)
                    {
                        // 进入循环体作用域
                        _context.EnterScope();

                        // 获取循环体语句列表（展开 BlockStatement）
                        var bodyStatements = StatementToList(whileStmt.Body);

                        if (bodyStatements.Count > 0)
                        {
                            // 创建循环体帧（使用 WhileLoopBody 类型，不自动管理作用域）
                            var bodyFrame = new ExecutionFrame
                            {
                                Type = FrameType.WhileLoopBody,
                                Statements = bodyStatements,
                                CurrentIndex = 0
                            };
                            _frameStack.Push(bodyFrame);
                        }

                        // 设置 while 循环帧的下一个阶段
                        frame.WhilePhase = WhileLoopPhase.NextCondition;

                        return GetStatementDescription(whileStmt.Body);
                    }
                    else
                    {
                        frame.WhilePhase = WhileLoopPhase.NextCondition;
                        return ExecuteWhileLoopStep(frame);
                    }

                default:
                    ExitWhileLoop(frame);
                    return null;
            }
        }

        /// <summary>
        /// 退出 while 循环
        /// </summary>
        private void ExitWhileLoop(ExecutionFrame frame)
        {
            if (_frameStack.Count > 0 && _frameStack.Peek() == frame)
            {
                _frameStack.Pop();
            }
        }

        #endregion

        #region ForEach Loop

        /// <summary>
        /// 压入 foreach 循环帧
        /// </summary>
        private void PushForEachFrame(ForEachStatement forEachStmt)
        {
            var frame = new ExecutionFrame
            {
                Type = FrameType.ForEachLoop,
                ForEachStmt = forEachStmt,
                Statements = new List<Statement>(),
                CurrentIndex = 0,
                ForEachPhase = ForEachLoopPhase.Init
            };
            _frameStack.Push(frame);
        }

        /// <summary>
        /// 执行 foreach 循环的单步
        /// </summary>
        private string ExecuteForEachLoopStep(ExecutionFrame frame)
        {
            var forEachStmt = frame.ForEachStmt;

            switch (frame.ForEachPhase)
            {
                case ForEachLoopPhase.Init:
                    // 获取可迭代对象
                    var iterable = EvaluateExpression(forEachStmt.Iterable);
                    if (iterable is IEnumerable enumerable)
                    {
                        frame.Enumerator = enumerable.GetEnumerator();
                        frame.ForEachPhase = ForEachLoopPhase.FirstCondition;
                        return $"foreach (get enumerator)";
                    }
                    else
                    {
                        throw new ScriptRuntimeException(forEachStmt.Line, forEachStmt.Column,
                            "Expression is not iterable");
                    }

                case ForEachLoopPhase.FirstCondition:
                    // 检查循环限制
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(forEachStmt.Line, forEachStmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 移动到下一个元素
                    if (frame.Enumerator.MoveNext())
                    {
                        frame.ForEachPhase = ForEachLoopPhase.Body;
                        return $"foreach (has next)";
                    }
                    else
                    {
                        // 没有更多元素，退出循环
                        ExitForEachLoop(frame);
                        return $"foreach (no more elements)";
                    }

                case ForEachLoopPhase.NextCondition:
                    // 退出上一次循环体的作用域
                    _context.ExitScope();

                    // 检查循环限制
                    if (_context.CheckLoopLimit())
                    {
                        throw new ScriptRuntimeException(forEachStmt.Line, forEachStmt.Column,
                            "Loop iteration limit exceeded");
                    }

                    // 移动到下一个元素
                    if (frame.Enumerator.MoveNext())
                    {
                        frame.ForEachPhase = ForEachLoopPhase.Body;
                        return $"foreach (has next)";
                    }
                    else
                    {
                        // 没有更多元素，退出循环
                        ExitForEachLoop(frame);
                        return $"foreach (no more elements)";
                    }

                case ForEachLoopPhase.Body:
                    // 进入新作用域
                    _context.EnterScope();

                    // 声明迭代变量
                    _context.DeclareVariable(forEachStmt.VariableName, frame.Enumerator.Current);

                    // 获取循环体语句列表（展开 BlockStatement）
                    var bodyStatements = StatementToList(forEachStmt.Body);

                    if (bodyStatements.Count > 0)
                    {
                        // 创建循环体帧（使用 ForEachLoopBody 类型，不自动管理作用域）
                        var bodyFrame = new ExecutionFrame
                        {
                            Type = FrameType.ForEachLoopBody,
                            Statements = bodyStatements,
                            CurrentIndex = 0
                        };
                        _frameStack.Push(bodyFrame);
                    }

                    // 设置 foreach 循环帧的下一个阶段
                    frame.ForEachPhase = ForEachLoopPhase.NextCondition;

                    return GetStatementDescription(forEachStmt.Body);

                default:
                    ExitForEachLoop(frame);
                    return null;
            }
        }

        /// <summary>
        /// 退出 foreach 循环
        /// </summary>
        private void ExitForEachLoop(ExecutionFrame frame)
        {
            // 释放枚举器
            (frame.Enumerator as IDisposable)?.Dispose();

            if (_frameStack.Count > 0 && _frameStack.Peek() == frame)
            {
                _frameStack.Pop();
            }
        }

        #endregion

        #region Break/Continue

        /// <summary>
        /// 处理 break 语句
        /// </summary>
        private void HandleBreak()
        {
            // 弹出帧直到找到循环帧
            while (_frameStack.Count > 0)
            {
                var frame = _frameStack.Peek();

                if (frame.Type == FrameType.ForLoop)
                {
                    ExitForLoop(frame);
                    throw new BreakException(); // 通知调用者继续执行
                }
                else if (frame.Type == FrameType.WhileLoop)
                {
                    ExitWhileLoop(frame);
                    throw new BreakException();
                }
                else if (frame.Type == FrameType.ForEachLoop)
                {
                    ExitForEachLoop(frame);
                    throw new BreakException();
                }
                else if (frame.Type == FrameType.Block || frame.Type == FrameType.IfBranch)
                {
                    // 退出作用域
                    _context.ExitScope();
                    _frameStack.Pop();
                }
                else
                {
                    _frameStack.Pop();
                }
            }

            throw new BreakException();
        }

        /// <summary>
        /// 处理 continue 语句
        /// </summary>
        private void HandleContinue()
        {
            // 弹出帧直到找到循环帧
            while (_frameStack.Count > 0)
            {
                var frame = _frameStack.Peek();

                if (frame.Type == FrameType.ForLoop)
                {
                    // 跳转到迭代器阶段
                    // 注意：需要先退出循环体作用域
                    frame.ForPhase = ForLoopPhase.Iterator;
                    throw new ContinueException(); // 通知调用者继续执行
                }
                else if (frame.Type == FrameType.WhileLoop)
                {
                    // 跳转到条件检查阶段
                    frame.WhilePhase = WhileLoopPhase.NextCondition;
                    throw new ContinueException();
                }
                else if (frame.Type == FrameType.ForEachLoop)
                {
                    // 跳转到条件检查阶段
                    frame.ForEachPhase = ForEachLoopPhase.NextCondition;
                    throw new ContinueException();
                }
                else if (frame.Type == FrameType.Block || frame.Type == FrameType.IfBranch)
                {
                    // 退出作用域
                    _context.ExitScope();
                    _frameStack.Pop();
                }
                else
                {
                    _frameStack.Pop();
                }
            }

            throw new ContinueException();
        }

        #endregion

        #region Helpers

        /// <summary>
        /// 将语句转换为语句列表（如果是 BlockStatement 则展开）
        /// </summary>
        private List<Statement> StatementToList(Statement stmt)
        {
            if (stmt is BlockStatement block)
            {
                return block.Statements;
            }
            else if (stmt != null)
            {
                return new List<Statement> { stmt };
            }
            return new List<Statement>();
        }

        /// <summary>
        /// 直接执行语句（不创建新帧）
        /// </summary>
        private void ExecuteStatementDirect(Statement stmt)
        {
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

                case UsingStatement usingStmt:
                    ExecuteUsingStatement(usingStmt);
                    break;

                default:
                    // 对于复杂语句，递归调用（在 for 初始化和迭代器中通常不会出现）
                    throw new ScriptRuntimeException(stmt.Line, stmt.Column,
                        $"Unexpected statement type in direct execution: {stmt.GetType().Name}");
            }
        }

        /// <summary>
        /// 获取当前帧的行号
        /// </summary>
        private int GetCurrentLineFromFrame(ExecutionFrame frame)
        {
            switch (frame.Type)
            {
                case FrameType.ForLoop:
                    return frame.ForStmt.Line;

                case FrameType.WhileLoop:
                    return frame.WhileStmt.Line;

                case FrameType.ForEachLoop:
                    return frame.ForEachStmt.Line;

                default:
                    if (frame.Statements != null && frame.CurrentIndex < frame.Statements.Count)
                    {
                        return frame.Statements[frame.CurrentIndex].Line;
                    }
                    return 0;
            }
        }

        /// <summary>
        /// 获取当前帧的列号
        /// </summary>
        private int GetCurrentColumnFromFrame(ExecutionFrame frame)
        {
            switch (frame.Type)
            {
                case FrameType.ForLoop:
                    return frame.ForStmt.Column;

                case FrameType.WhileLoop:
                    return frame.WhileStmt.Column;

                case FrameType.ForEachLoop:
                    return frame.ForEachStmt.Column;

                default:
                    if (frame.Statements != null && frame.CurrentIndex < frame.Statements.Count)
                    {
                        return frame.Statements[frame.CurrentIndex].Column;
                    }
                    return 0;
            }
        }

        /// <summary>
        /// 获取当前帧的语句描述
        /// </summary>
        private string GetStatementDescriptionFromFrame(ExecutionFrame frame)
        {
            switch (frame.Type)
            {
                case FrameType.ForLoop:
                    return GetForLoopDescription(frame);

                case FrameType.WhileLoop:
                    return GetWhileLoopDescription(frame);

                case FrameType.ForEachLoop:
                    return GetForEachLoopDescription(frame);

                default:
                    if (frame.Statements != null && frame.CurrentIndex < frame.Statements.Count)
                    {
                        return GetStatementDescription(frame.Statements[frame.CurrentIndex]);
                    }
                    return null;
            }
        }

        private string GetForLoopDescription(ExecutionFrame frame)
        {
            return frame.ForPhase switch
            {
                ForLoopPhase.Initializer => frame.ForStmt.Initializer != null
                    ? GetStatementDescription(frame.ForStmt.Initializer)
                    : "for (init)",
                ForLoopPhase.Condition => $"for ({frame.ForStmt.Condition})",
                ForLoopPhase.Body => GetStatementDescription(frame.ForStmt.Body),
                ForLoopPhase.Iterator => frame.ForStmt.Iterator != null
                    ? GetStatementDescription(frame.ForStmt.Iterator)
                    : "for iterator",
                _ => "for loop"
            };
        }

        private string GetWhileLoopDescription(ExecutionFrame frame)
        {
            return frame.WhilePhase switch
            {
                WhileLoopPhase.FirstCondition => $"while ({frame.WhileStmt.Condition})",
                WhileLoopPhase.NextCondition => $"while ({frame.WhileStmt.Condition})",
                WhileLoopPhase.Body => GetStatementDescription(frame.WhileStmt.Body),
                _ => "while loop"
            };
        }

        private string GetForEachLoopDescription(ExecutionFrame frame)
        {
            return frame.ForEachPhase switch
            {
                ForEachLoopPhase.Init => $"foreach (init)",
                ForEachLoopPhase.FirstCondition => $"foreach (has next)",
                ForEachLoopPhase.NextCondition => $"foreach (has next)",
                ForEachLoopPhase.Body => GetStatementDescription(frame.ForEachStmt.Body),
                _ => "foreach loop"
            };
        }

        /// <summary>
        /// 获取当前执行位置
        /// </summary>
        private (int line, int column) GetCurrentPosition(ExecutionFrame frame)
        {
            switch (frame.Type)
            {
                case FrameType.ForLoop:
                    return (frame.ForStmt.Line, frame.ForStmt.Column);

                case FrameType.WhileLoop:
                    return (frame.WhileStmt.Line, frame.WhileStmt.Column);

                case FrameType.ForEachLoop:
                    return (frame.ForEachStmt.Line, frame.ForEachStmt.Column);

                default:
                    if (frame.Statements != null && frame.CurrentIndex < frame.Statements.Count)
                    {
                        var stmt = frame.Statements[frame.CurrentIndex];
                        return (stmt.Line, stmt.Column);
                    }
                    return (0, 0);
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
