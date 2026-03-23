using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// as 类型转换表达式 (expr as TypeName)
	/// </summary>
	public class AsExpression : Expression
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
			=> visitor.VisitAs(this);

		public override string ToString() => $"As({Expression} as {TypeName})";
	}
}