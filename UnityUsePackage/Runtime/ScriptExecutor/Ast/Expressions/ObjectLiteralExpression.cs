using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 对象字面量表达式 { key: value, key2: value2 }
	/// </summary>
	public class ObjectLiteralExpression : Expression
	{
		/// <summary>
		/// 键值对列表，保持定义顺序
		/// </summary>
		public List<(string Key, Expression Value)> Properties { get; } = new List<(string, Expression)>();

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitObjectLiteral(this);

		public override string ToString()
		{
			var props = Properties.Select(p => $"{p.Key}: {p.Value}");
			return $"Object({{{string.Join(", ", props)}}})";
		}
	}
}