using System;
using System.Text;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 表达式基类
    /// </summary>
    public abstract class Expression : AstNode
    {
        /// <summary>
        /// 接受访问者
        /// </summary>
        public abstract TResult Accept<TResult>(IExpressionVisitor<TResult> visitor);

        public override string ToString()
        {
            return $"{GetType().Name}";
        }
    }
}