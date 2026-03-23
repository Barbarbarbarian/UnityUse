using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// for 循环语句
	/// </summary>
	public class ForStatement : Statement
	{
		/// <summary>
		/// 初始化语句
		/// </summary>
		public Statement Initializer { get; set; }

		/// <summary>
		/// 条件表达式
		/// </summary>
		public Expression Condition { get; set; }

		/// <summary>
		/// 迭代语句（通常是赋值或表达式）
		/// </summary>
		public Statement Iterator { get; set; }

		/// <summary>
		/// 循环体
		/// </summary>
		public Statement Body { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitFor(this);

		public override string ToString() => $"For({Initializer}; {Condition}; {Iterator})";
	}
}