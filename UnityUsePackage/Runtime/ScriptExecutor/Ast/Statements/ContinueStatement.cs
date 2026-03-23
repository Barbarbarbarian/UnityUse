using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// continue 语句
	/// </summary>
	public class ContinueStatement : Statement
	{
		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitContinue(this);

		public override string ToString() => "Continue";
	}
}