using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 字面量表达式（数字、字符串、布尔、null）
	/// </summary>
	public class LiteralExpression : Expression
	{
		public object Value { get; set; }
		public LiteralType Type { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitLiteral(this);

		public override string ToString()
		{
			return Type switch
			{
				LiteralType.String => $"Literal(\"{Value}\")",
				LiteralType.Null => "Literal(null)",
				LiteralType.Boolean => $"Literal({Value})",
				_ => $"Literal({Value})"
			};
		}
	}
}