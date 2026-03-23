using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 插值字符串表达式 $"text {expr} text {expr}..."
	/// </summary>
	public class InterpolatedStringExpression : Expression
	{
		/// <summary>
		/// 字符串段列表，每个段要么是纯文本（string），要么是表达式（Expression）
		/// </summary>
		public List<object> Segments { get; } = new List<object>();

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitInterpolatedString(this);

		public override string ToString()
		{
			var parts = new List<string>();
			foreach (var segment in Segments)
			{
				if (segment is string text)
					parts.Add($"Text(\"{text}\")");
				else if (segment is Expression expr)
					parts.Add($"Expr({expr})");
			}
			return $"Interpolated({string.Join(", ", parts)})";
		}
	}
}