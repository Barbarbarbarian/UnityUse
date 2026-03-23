using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 自增/自减表达式 (i++, ++i, i--, --i)
	/// </summary>
	public class IncrementExpression : Expression
	{
		/// <summary>
		/// 操作数（必须是可赋值的目标）
		/// </summary>
		public Expression Operand { get; set; }

		/// <summary>
		/// 运算符类型 (PlusPlus 或 MinusMinus)
		/// </summary>
		public TokenType Operator { get; set; }

		/// <summary>
		/// 是否是前缀形式 (++i vs i++)
		/// </summary>
		public bool IsPrefix { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitIncrement(this);

		public override string ToString()
		{
			var op = Operator == TokenType.PlusPlus ? "++" : "--";
			return IsPrefix ? $"Inc({op}{Operand})" : $"Inc({Operand}{op})";
		}
	}
}