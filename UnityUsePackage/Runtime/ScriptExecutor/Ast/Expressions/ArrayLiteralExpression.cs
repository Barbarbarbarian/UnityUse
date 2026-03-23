using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 数组字面量表达式 [a, b, c]
	/// </summary>
	public class ArrayLiteralExpression : Expression
	{
		public List<Expression> Elements { get; } = new List<Expression>();

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitArrayLiteral(this);

		public override string ToString()
		{
			var elements = string.Join(", ", Elements);
			return $"Array([{elements}])";
		}
	}
}