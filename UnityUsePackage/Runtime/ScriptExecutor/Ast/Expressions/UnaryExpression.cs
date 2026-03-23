using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 一元运算表达式
	/// </summary>
	public class UnaryExpression : Expression
	{
		public TokenType Operator { get; set; }
		public Expression Operand { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitUnary(this);

		public override string ToString()
		{
			var op = Operator == TokenType.Minus ? "-" : "!";
			return $"Unary({op}{Operand})";
		}
	}
}