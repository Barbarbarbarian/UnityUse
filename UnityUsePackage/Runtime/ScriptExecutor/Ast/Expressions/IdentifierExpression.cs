using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 标识符表达式（变量名或类型引用）。
	/// 当 <see cref="TypeArgument"/> 非空时，表示泛型类型引用（如 DBTableBase&lt;NumericData&gt;）。
	/// </summary>
	public class IdentifierExpression : Expression
	{
		public string Name { get; set; }

		/// <summary>
		/// 泛型类型参数（如 NumericData），非空时表示这是一个泛型类型引用而非普通变量名。
		/// </summary>
		public string TypeArgument { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitIdentifier(this);

		public override string ToString() =>
			TypeArgument != null ? $"Id({Name}<{TypeArgument}>)" : $"Id({Name})";
	}
}