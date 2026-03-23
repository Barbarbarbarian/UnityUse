using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// if 语句
	/// </summary>
	public class IfStatement : Statement
	{
		/// <summary>
		/// 条件表达式
		/// </summary>
		public Expression Condition { get; set; }

		/// <summary>
		/// then 分支
		/// </summary>
		public Statement ThenBranch { get; set; }

		/// <summary>
		/// else 分支（可选）
		/// </summary>
		public Statement ElseBranch { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitIf(this);

		public override string ToString()
		{
			var hasElse = ElseBranch != null;
			return hasElse ? $"If({Condition}) else" : $"If({Condition})";
		}
	}
}