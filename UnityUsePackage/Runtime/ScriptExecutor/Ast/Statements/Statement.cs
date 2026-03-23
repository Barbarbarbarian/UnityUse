using System;
using System.Linq;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 语句基类
    /// </summary>
    public abstract class Statement : AstNode
    {
        /// <summary>
        /// 接受访问者
        /// </summary>
        public abstract TResult Accept<TResult>(IStatementVisitor<TResult> visitor);

        public override string ToString() => $"{GetType().Name}";
    }
}