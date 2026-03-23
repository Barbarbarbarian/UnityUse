using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// break 语句
	/// </summary>
	public class BreakStatement : Statement
	{
		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitBreak(this);

		public override string ToString() => "Break";
	}
}