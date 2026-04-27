using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 二元运算表达式
	/// </summary>
	public class BinaryExpression : Expression
	{
		public Expression Left { get; set; }
		public TokenType Operator { get; set; }
		public Expression Right { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitBinary(this);

		public override string ToString() => $"Binary({Left} {OpToString(Operator)} {Right})";

		private static string OpToString(TokenType op) => op switch
		{
			TokenType.Plus => "+",
			TokenType.Minus => "-",
			TokenType.Asterisk => "*",
			TokenType.Slash => "/",
			TokenType.Percent => "%",
			TokenType.EqualEqual => "==",
			TokenType.BangEqual => "!=",
			TokenType.Less => "<",
			TokenType.LessEqual => "<=",
			TokenType.Greater => ">",
			TokenType.GreaterEqual => ">=",
			TokenType.AmpersandAmpersand => "&&",
			TokenType.PipePipe => "||",
			TokenType.QuestionQuestion => "??",
			_ => op.ToString()
		};
	}
}