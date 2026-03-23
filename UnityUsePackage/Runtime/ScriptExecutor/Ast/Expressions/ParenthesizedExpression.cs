using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 括号表达式
	/// </summary>
	public class ParenthesizedExpression : Expression
	{
		public Expression Expression { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitParenthesized(this);

		public override string ToString() => $"Paren({Expression})";
	}
}