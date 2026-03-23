using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 表达式语句
	/// </summary>
	public class ExpressionStatement : Statement
	{
		public Expression Expression { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitExpressionStatement(this);

		public override string ToString() => $"Expr({Expression})";
	}
}