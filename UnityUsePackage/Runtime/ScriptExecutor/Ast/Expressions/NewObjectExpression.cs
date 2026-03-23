using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 对象创建表达式（new TypeName(args)）
	/// </summary>
	public class NewObjectExpression : Expression
	{
		/// <summary>
		/// 类型名
		/// </summary>
		public string TypeName { get; set; }

		/// <summary>
		/// 参数列表
		/// </summary>
		public List<Expression> Arguments { get; } = new List<Expression>();

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitNewObject(this);

		public override string ToString()
		{
			var args = string.Join(", ", Arguments);
			return $"New({TypeName}({args}))";
		}
	}
}