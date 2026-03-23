using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 变量声明语句
	/// </summary>
	public class VarDeclaration : Statement
	{
		/// <summary>
		/// 类型名（null 表示 "var"，否则为显式类型名如 "Button"、"GameObject" 等）
		/// </summary>
		public string? TypeName { get; set; }

		/// <summary>
		/// 变量名
		/// </summary>
		public string Name { get; set; }

		/// <summary>
		/// 初始值表达式
		/// </summary>
		public Expression Initializer { get; set; }

		public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
			=> visitor.VisitVarDeclaration(this);

		public override string ToString() =>
			TypeName != null ? $"Var({TypeName} {Name} = {Initializer})" : $"Var({Name} = {Initializer})";
	}
}