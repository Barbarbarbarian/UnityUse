using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 赋值语句
	/// </summary>
	public class Assignment : Statement
	{
		/// <summary>
		/// 目标表达式（如 member.access）
		/// </summary>
		public Expression Target { get; set; }

		/// <summary>
		/// 值表达式
		/// </summary>
		public Expression Value { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitAssignment(this);

		public override string ToString() => $"Assign({Target} = {Value})";
	}
}