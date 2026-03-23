using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// foreach 循环语句
	/// </summary>
	public class ForEachStatement : Statement
	{
		/// <summary>
		/// 迭代变量名
		/// </summary>
		public string VariableName { get; set; }

		/// <summary>
		/// 可迭代表达式
		/// </summary>
		public Expression Iterable { get; set; }

		/// <summary>
		/// 循环体
		/// </summary>
		public Statement Body { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitForEach(this);

		public override string ToString() => $"Foreach({VariableName} in {Iterable})";
	}
}