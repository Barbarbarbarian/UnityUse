using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 三元条件表达式 (condition ? trueExpr : falseExpr)
	/// </summary>
	public class ConditionalExpression : Expression
	{
		public Expression Condition { get; set; }
		public Expression TrueExpression { get; set; }
		public Expression FalseExpression { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitConditional(this);

		public override string ToString() => $"Cond({Condition} ? {TrueExpression} : {FalseExpression})";
	}
}