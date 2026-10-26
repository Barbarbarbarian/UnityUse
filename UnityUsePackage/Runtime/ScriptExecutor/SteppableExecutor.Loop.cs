using System;
using System.Collections;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    public partial class SteppableExecutor
    {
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
                    // 获取可迭代对象——与主执行器共用 ResolveForEachEnumerator（2026-10 审计收敛：
                    // 此处曾有自己的副本，消息泛化、null 报错不同、且不支持鸭子 GetEnumerator）
                    frame.Enumerator = ResolveForEachEnumerator(forEachStmt, EvaluateExpression(forEachStmt.Iterable));
                    frame.ForEachPhase = ForEachLoopPhase.FirstCondition;
                    return $"foreach (get enumerator)";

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

                    var loopItem = frame.Enumerator.Current;
                    ValidateForEachItem(forEachStmt, loopItem, ResolveForEachItemType(forEachStmt));

                    // 声明迭代变量（类型标注逐项校验，与主执行器同一判定）。
                    // var 形态按元素运行时类型逐轮重绑定（2026-10 var 语义收紧，与
                    // 主执行器同款；显式标注槽位保持无类型）
                    if (loopItem != null)
                        _context.DeclareVariable(forEachStmt.VariableName, loopItem, loopItem.GetType(),
                            VariableBindingKind.Initializer);
                    else
                        _context.DeclareVariable(forEachStmt.VariableName, loopItem);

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
                    throw new BreakException { IsSignal = true }; // 通知调用者继续执行
                }
                else if (frame.Type == FrameType.WhileLoop)
                {
                    ExitWhileLoop(frame);
                    throw new BreakException { IsSignal = true };
                }
                else if (frame.Type == FrameType.ForEachLoop)
                {
                    ExitForEachLoop(frame);
                    throw new BreakException { IsSignal = true };
                }
                else if (frame.Type == FrameType.Block || frame.Type == FrameType.IfBranch)
                {
                    // 退出作用域
                    _context.ExitScope();
                    _frameStack.Pop();
                }
                else if (frame.Type == FrameType.WhileLoopBody || frame.Type == FrameType.ForEachLoopBody)
                {
                    // 循环体帧不自动管理作用域（由循环帧的 NextCondition 阶段退）——
                    // break 穿出时不经该阶段，这里补退，否则每次 break 泄漏一层作用域
                    _context.ExitScope();
                    _frameStack.Pop();
                }
                else
                {
                    _frameStack.Pop();
                }
            }

            throw new BreakException { IsSignal = true };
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
                    throw new ContinueException { IsSignal = true }; // 通知调用者继续执行
                }
                else if (frame.Type == FrameType.WhileLoop)
                {
                    // 跳转到条件检查阶段
                    frame.WhilePhase = WhileLoopPhase.NextCondition;
                    throw new ContinueException { IsSignal = true };
                }
                else if (frame.Type == FrameType.ForEachLoop)
                {
                    // 跳转到条件检查阶段
                    frame.ForEachPhase = ForEachLoopPhase.NextCondition;
                    throw new ContinueException { IsSignal = true };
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

            throw new ContinueException { IsSignal = true };
        }

        #endregion
    }
}