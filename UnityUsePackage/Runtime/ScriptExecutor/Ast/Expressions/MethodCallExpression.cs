using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 方法调用表达式
	/// </summary>
	public class MethodCallExpression : Expression
	{
		/// <summary>
		/// 目标对象表达式（null 表示静态方法或全局方法）
		/// </summary>
		public Expression Target { get; set; }

		/// <summary>
		/// 方法名
		/// </summary>
		public string MethodName { get; set; }

		/// <summary>
		/// 类型参数（泛型方法，如 GetComponent&lt;Rigidbody&gt;）
		/// </summary>
		public string TypeArgument { get; set; }

		public bool IsConditional { get; set; }

		/// <summary>
		/// 参数列表
		/// </summary>
		public List<Expression> Arguments { get; } = new List<Expression>();

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitMethodCall(this);

		public override string ToString()
		{
			var target = Target?.ToString() ?? "";
			var generic = TypeArgument != null ? $"<{TypeArgument}>" : "";
			var args = string.Join(", ", Arguments);
			var prefix = string.IsNullOrEmpty(target) ? "" : $"{target}.";
			return $"Call({prefix}{MethodName}{generic}({args}))";
		}
	}
}