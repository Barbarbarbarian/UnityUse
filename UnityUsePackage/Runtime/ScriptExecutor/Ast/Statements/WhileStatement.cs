using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// while 循环语句
	/// </summary>
	public class WhileStatement : Statement
	{
		/// <summary>
		/// 条件表达式
		/// </summary>
		public Expression Condition { get; set; }

		/// <summary>
		/// 循环体
		/// </summary>
		public Statement Body { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitWhile(this);

		public override string ToString() => $"While({Condition})";
	}
}