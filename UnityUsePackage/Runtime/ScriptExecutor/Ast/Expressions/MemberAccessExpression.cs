using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 成员访问表达式（a.b.c）
	/// </summary>
	public class MemberAccessExpression : Expression
	{
		/// <summary>
		/// 目标对象表达式
		/// </summary>
		public Expression Target { get; set; }

		/// <summary>
		/// 成员名
		/// </summary>
		public string MemberName { get; set; }

		public bool IsConditional { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitMemberAccess(this);

		public override string ToString() => $"Member({Target}.{MemberName})";
	}
}