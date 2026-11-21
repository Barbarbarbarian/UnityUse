using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor
{
    internal partial class SteppableExecutor
    {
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
            return StatementDescriptor.Describe(stmt);
        }

        #endregion
    }
}