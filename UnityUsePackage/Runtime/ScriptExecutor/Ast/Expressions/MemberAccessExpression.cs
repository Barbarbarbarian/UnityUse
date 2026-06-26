using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 成员访问表达式（a.b.c）。
	/// 当 <see cref="TypeArgument"/> 非空时，表示带命名空间的泛型类型引用
	/// （如 System.Collections.Generic.Comparer&lt;string&gt;）。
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

		/// <summary>
		/// 泛型类型参数（如 string），非空时表示这是一个泛型类型引用。
		/// 此时 Target.MemberName 构成完整的点分类型名。
		/// </summary>
		public string TypeArgument { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitMemberAccess(this);

		public override string ToString() =>
			TypeArgument != null ? $"Member({Target}.{MemberName}<{TypeArgument}>)" : $"Member({Target}.{MemberName})";
	}
}