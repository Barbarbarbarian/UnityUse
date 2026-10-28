#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 可单步执行的执行器 - 使用执行栈模型支持 Step Into
    /// </summary>
    public partial class SteppableExecutor : ExecutorBase
    {
        protected override Action<Statement> ExecuteStatementForCall => stmt =>
        {
            // SteppableExecutor 的函数调用：直接执行，不做帧管理
            // 用户函数体中的语句不需要单步控制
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
                    ExecuteIfStatement(ifStmt, ExecuteStatementForCall);
                    break;
                case ForStatement forStmt:
                    ExecuteForStatement(forStmt, ExecuteStatementForCall);
                    break;
                case ForEachStatement forEachStmt:
                    ExecuteForEachStatement(forEachStmt, ExecuteStatementForCall);
                    break;
                case WhileStatement whileStmt:
                    ExecuteWhileStatement(whileStmt, ExecuteStatementForCall);
                    break;

                case DoWhileStatement doWhileStmt:
                    ExecuteDoWhileStatement(doWhileStmt, ExecuteStatementForCall);
                    break;

                case SwitchStatement switchStmt:
                    ExecuteSwitchStatement(switchStmt, ExecuteStatementForCall);
                    break;
                case BlockStatement block:
                    ExecuteBlock(block, ExecuteStatementForCall);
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
                    // 资源块整块原子执行（try 块先例）；Dispose 语义由 finally 保证
                    ExecuteUsingResourceStatement(usingRes);
                    break;
                case TryStatement tryStmt:
                    ExecuteTryStatement(tryStmt);
                    break;
                case ThrowStatement throwStmt:
                    ExecuteThrowStatement(throwStmt);
                    break;
                case MultiVarDeclaration multiDecl:
                    foreach (var decl in multiDecl.Declarations)
                        ExecuteVarDeclaration(decl);
                    break;
                case FunctionDeclaration funcDecl:
                    RegisterFunction(funcDecl);
                    break;
            }
        };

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
        private HashSet<int> _breakpoints = new();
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
            public List<Statement> Statements = null!;
            public int CurrentIndex;

            // For 循环专用
            public ForStatement ForStmt = null!;
            public ForLoopPhase ForPhase;

            // While 循环专用
            public WhileStatement WhileStmt = null!;
            public WhileLoopPhase WhilePhase;

            // ForEach 循环专用
            public ForEachStatement ForEachStmt = null!;
            public ForEachLoopPhase ForEachPhase;
            public IEnumerator Enumerator = null!;

            // If 专用
            public bool IsElseBranch;

            // 标记帧是否刚创建（需要执行第一条语句）
            public bool IsNewFrame = true;
        }

        private Program _program = null!;
        private Stack<ExecutionFrame> _frameStack = null!;
        private string[] _sourceLines = null!;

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
        public string? PendingStatementDescription
        {
            get
            {
                if (IsComplete) return null;
                var frame = _frameStack.Peek();
                return GetStatementDescriptionFromFrame(frame);
            }
        }

        // Context 属性已收编到 ExecutorBase（2026-10-19，CS0108）：原先这里是
        // public ExecutionContext Context => _context; 隐藏基类的 internal 同名属性，
        // 两份定义恒等返回同一 _context——保留一份 public 版本即可。

        /// <summary>
        /// Initialize 失败的具体原因(解析错误列表/安全违规信息);成功时为 null。
        /// debug_start 等调用方应透传它,而不是只报一句泛化错误
        /// </summary>
        public string? LastInitializeError { get; private set; }

        /// <summary>
        /// 初始化单步执行器
        /// </summary>
        public bool Initialize(string scriptContent, string? contextObjectPath = null)
        {
            LastInitializeError = null;
            try
            {
                // 1-2. ANTLR 词法/语法分析（产出与旧解析器一致的 AST）
                var (program, parseErrors) = Antlr.AntlrDriver.Parse(scriptContent);
                if (parseErrors.Count > 0)
                {
                    // 透传解析错误细节(带行号),此前一律折叠成一句泛化文案,
                    // debug_start 的调用方无从区分语法错/安全拦截/其他
                    LastInitializeError = string.Join("; ",
                        parseErrors.Take(3).Select(e => e.ToString()));
                    return false;
                }
                _program = program!;

                // 3. 安全检查
                var safetyChecker = new SafetyChecker();
                safetyChecker.Check(_program);

                // 4. 初始化执行上下文（使用基类方法，确保与 Executor 行为一致）
                InitializeContext(contextObjectPath);

                // 保存源代码行用于显示
                _sourceLines = scriptContent?.Split('\n') ?? Array.Empty<string>();
                _context.SourceLines = _sourceLines;

                // 5. 初始化执行栈
                _frameStack = new Stack<ExecutionFrame>();

                // 预扫描：注册所有函数声明（支持前向引用）
                foreach (var stmt in _program.Statements)
                {
                    if (stmt is FunctionDeclaration funcDecl)
                    {
                        RegisterFunction(funcDecl);
                    }
                }

                // 创建顶层帧（过滤掉函数声明，它们已在预扫描中注册）
                var executableStatements = _program.Statements
                    .Where(s => !(s is FunctionDeclaration)).ToList();
                if (executableStatements.Count > 0)
                {
                    var programFrame = new ExecutionFrame
                    {
                        Type = FrameType.Program,
                        Statements = executableStatements,
                        CurrentIndex = 0
                    };
                    _frameStack.Push(programFrame);
                }

                return true;
            }
            catch (Exception ex)
            {
                // ScriptSafetyException/ScriptRuntimeException 自带具体违规信息与行列号,
                // 折叠成 false 会把它们全部丢掉
                LastInitializeError = ex.Message;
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
                    // 完成后再 Step 时同样要带回返回值(如 return 逃逸经 return Step() 收尾的路径)
                    ReturnValue = _context.Result.return_value,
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
            catch (BreakException ex)
            {
                // 信号异常(IsSignal):HandleBreak 已调整帧栈,继续下一步即可。
                // 逃逸异常(原子执行区内部抛出,帧未推进):先按 break 语义路由——否则重入会
                // 无限重执行同一条语句直至栈溢出(StackOverflowException 不可捕获,编辑器进程崩溃)
                if (!ex.IsSignal)
                {
                    try { HandleBreak(); }
                    catch (BreakException) { } // HandleBreak 完成弹帧后自抛的信号
                }
                return Step();
            }
            catch (ContinueException ex)
            {
                if (!ex.IsSignal)
                {
                    try { HandleContinue(); }
                    catch (ContinueException) { }
                }
                return Step();
            }
            catch (ReturnException rex)
            {
                // return 逃逸自原子执行区:值随异常携带(槽可能被 finally 内表达式语句覆写),
                // 清空帧栈结束(对应帧路径 case ReturnStatement 的 _frameStack.Clear())
                // void return 时 Value 为 null——return_value 槽本身就以 null 表示"无返回值"
                // (ScriptResult 用 null! 初始化同一约定)
                _context.Result.return_value = rex.Value!;
                _frameStack.Clear();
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
            StepResult? result = null;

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
        /// 设置断点（替换所有断点）
        /// </summary>
        public void SetBreakpoints(List<int> lines)
        {
            _breakpoints.Clear();
            if (lines != null)
            {
                foreach (var line in lines)
                {
                    _breakpoints.Add(line);
                }
            }
        }

        /// <summary>
        /// 执行到下一个断点或完成
        /// </summary>
        public StepResult StepUntilBreakpointOrCompletion()
        {
            while (!IsComplete)
            {
                var result = Step();
                if (result.HasError) return result;
                if (result.IsComplete) return result;

                // 检查是否命中断点
                if (_breakpoints.Contains(result.CurrentLine))
                {
                    result.HitBreakpoint = true;
                    return result;
                }
            }

            return new StepResult
            {
                IsComplete = true,
                Variables = VariableSnapshot.Create(_context)
            };
        }

        /// <summary>
        /// 执行单步操作
        /// </summary>
        private string? ExecuteStep()
        {
            if (_frameStack.Count == 0)
            {
                // 步进结束 = 脚本生命周期结束：置 lambda 生命周期闩锁（同 Executor.Execute 的 finally）
                _context.IsExecutionComplete = true;
                return null;
            }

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
        private string? ExecuteNormalStep(ExecutionFrame frame)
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
                    Statement? branch = isTrue ? ifStmt.ThenBranch : ifStmt.ElseBranch;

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

                case DoWhileStatement doWhileStmt:
                    // do-while 整块原子执行（while 有步进帧，do-while 没有——首迭代"先体后
                    // 条件"与帧机的条件前置检查不合；要单步观察体，改写成 while 形式）
                    ExecuteDoWhileStatement(doWhileStmt, ExecuteStatementForCall);
                    AdvanceFrame(currentFrame);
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
                case UsingResourceStatement usingRes:
                    ExecuteUsingResourceStatement(usingRes);
                    AdvanceFrame(currentFrame);
                    break;

                case SwitchStatement switchStmt:
                    // switch 整块原子执行（与 try 同策略）；要单步观察 case 体去掉 switch 结构再单步
                    ExecuteSwitchStatement(switchStmt, ExecuteStatementForCall);
                    AdvanceFrame(currentFrame);
                    break;

                case TryStatement tryStmt:
                    // try-catch-finally 整块原子执行（内部不单步/不断点）：异常路由与步进帧栈模型
                    // 不合——真实 catch 语义由 ExecuteTryStatement 提供，要观察内部过程去掉 try 再单步。
                    ExecuteTryStatement(tryStmt);
                    AdvanceFrame(currentFrame);
                    break;

                case ThrowStatement throwStmt:
                    // throw 在当前帧执行；抛出的异常由 Step() 顶层 catch 收帧并终止/上抛
                    ExecuteThrowStatement(throwStmt);
                    AdvanceFrame(currentFrame);
                    break;

                case MultiVarDeclaration multiDecl:
                    // 多变量声明逐个执行（无额外作用域）；单步粒度上视为一条语句
                    foreach (var decl in multiDecl.Declarations)
                        ExecuteVarDeclaration(decl);
                    AdvanceFrame(currentFrame);
                    break;

                case FunctionDeclaration funcDecl:
                    // 帧路径缺此分支时语句被静默跳过且帧不推进——下次 Step 仍停在同一语句，步进死循环
                    RegisterFunction(funcDecl);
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
    }
}
