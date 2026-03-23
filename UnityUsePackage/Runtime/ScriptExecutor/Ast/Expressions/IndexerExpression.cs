using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 数组访问表达式（array[index]）
	/// </summary>
	public class IndexerExpression : Expression
	{
		public Expression Target { get; set; }
		public Expression Index { get; set; }

		public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
			=> visitor.VisitIndexer(this);

		public override string ToString() => $"Index({Target}[{Index}])";
	}
}