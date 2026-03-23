using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// using 语句（命名空间导入）
	/// </summary>
	public class UsingStatement : Statement
	{
		/// <summary>
		/// 命名空间名（如 UnityEngine.SceneManagement）
		/// </summary>
		public string Namespace { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitUsing(this);

		public override string ToString() => $"Using({Namespace})";
	}
}