using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// C 风格强制类型转换表达式 ((Type)expression)
    /// <para>
    /// 与 as 类型转换的区别：
    /// - as 在转换失败时返回 null
    /// - (Type) 在转换失败时抛出异常
    /// </para>
    /// </summary>
    public class CastExpression : Expression
    {
        /// <summary>
        /// 要转换的表达式
        /// </summary>
        public Expression Expression { get; set; }

        /// <summary>
        /// 目标类型名
        /// </summary>
        public string TypeName { get; set; }

        public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
            => visitor.VisitCast(this);

        public override string ToString() => $"Cast(({TypeName}){Expression})";
    }
}
