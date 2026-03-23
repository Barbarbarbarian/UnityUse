using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// return 语句
	/// </summary>
	public class ReturnStatement : Statement
	{
		/// <summary>
		/// 返回值表达式（可选）
		/// </summary>
		public Expression Value { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitReturn(this);

		public override string ToString() => Value != null ? $"Return({Value})" : "Return";
	}
}