using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 代码块
	/// </summary>
	public class BlockStatement : Statement
	{
		public List<Statement> Statements { get; } = new List<Statement>();

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitBlock(this);

		public override string ToString() => $"Block({Statements.Count} stmts)";
	}
}