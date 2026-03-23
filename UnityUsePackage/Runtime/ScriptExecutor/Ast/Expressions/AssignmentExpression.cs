using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 赋值表达式
    /// <para>支持链式赋值：a = b = 1</para>
    /// </summary>
    public class AssignmentExpression : Expression
    {
        /// <summary>
        /// 目标表达式（标识符、成员访问或索引器）
        /// </summary>
        public Expression Target { get; set; }

        /// <summary>
        /// 值表达式
        /// </summary>
        public Expression Value { get; set; }

        public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
            => visitor.VisitAssignment(this);

        public override string ToString() => $"Assign({Target} = {Value})";
    }
}
