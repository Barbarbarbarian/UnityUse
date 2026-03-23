using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 标识符表达式（变量名）
	/// </summary>
	public class IdentifierExpression : Expression
	{
		public string Name { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitIdentifier(this);

		public override string ToString() => $"Id({Name})";
	}
}