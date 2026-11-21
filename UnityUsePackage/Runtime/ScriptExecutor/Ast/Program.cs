using System.Collections.Generic;
using System.Text;

namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 程序（语句列表）
	/// </summary>
	internal class Program : AstNode
	{
		public List<Statement> Statements { get; } = new List<Statement>();

		/// <summary>
		/// 编译期降级备注(如 try-catch 降级、throw 丢弃)。由 AntlrAstBuilder 填充,
		/// 消费方(execute_script)并入 llm_hints——只进 Unity 控制台时,只看结果的
		/// agent 会误以为自己的 catch 生效了
		/// </summary>
		public List<string> CompilerNotes { get; } = new List<string>();

		public override string ToString()
		{
			var count = Statements.Count;
			return $"Program({count} stmt{(count != 1 ? "s" : "")})";
		}

		/// <summary>
		/// 生成格式化的 AST 树形输出
		/// </summary>
		public string ToTreeString()
		{
			var sb = new StringBuilder();
			sb.AppendLine("Program");
			foreach (var stmt in Statements)
			{
				AppendTreeLine(sb, stmt, "", true);
			}
			return sb.ToString();
		}

		private void AppendTreeLine(StringBuilder sb, Statement stmt, string indent, bool isLast)
		{
			var prefix = isLast ? "└─ " : "├─ ";
			// 纯字符串拼接(不走插值 handler):CA1305 对插值 AppendLine 按当前区域格式化,
			// 显示路径里的数字在 fr/de 区域会出逗号小数
			sb.AppendLine(indent + prefix + FormatStatement(stmt));

			var childIndent = indent + (isLast ? "   " : "│  ");

			switch (stmt)
			{
				case BlockStatement block:
					for (int i = 0; i < block.Statements.Count; i++)
					{
						AppendTreeLine(sb, block.Statements[i], childIndent, i == block.Statements.Count - 1);
					}
					break;

				case IfStatement ifStmt:
					if (ifStmt.ThenBranch != null)
					{
						AppendTreeLine(sb, ifStmt.ThenBranch, childIndent, ifStmt.ElseBranch == null);
					}
					if (ifStmt.ElseBranch != null)
					{
						AppendTreeLine(sb, ifStmt.ElseBranch, childIndent, true);
					}
					break;

				case ForStatement forStmt:
					if (forStmt.Body != null)
					{
						AppendTreeLine(sb, forStmt.Body, childIndent, true);
					}
					break;

				case ForEachStatement forEachStmt:
					if (forEachStmt.Body != null)
					{
						AppendTreeLine(sb, forEachStmt.Body, childIndent, true);
					}
					break;

				case WhileStatement whileStmt:
					if (whileStmt.Body != null)
					{
						AppendTreeLine(sb, whileStmt.Body, childIndent, true);
					}
					break;
			}
		}

		private string FormatStatement(Statement stmt) => stmt switch
		{
			VarDeclaration v => v.TypeName != null
				? $"Var({v.TypeName} {v.Name} = {v.Initializer})"
				: $"Var({v.Name} = {v.Initializer})",
			ExpressionStatement e => $"Expr({e.Expression})",
			Assignment a => $"Assign({a.Target} = {a.Value})",
			IfStatement i => $"If({i.Condition})",
			ForStatement f => $"For({f.Initializer}; {f.Condition}; {f.Iterator})",
			ForEachStatement fe => $"Foreach({fe.VariableName} in {fe.Iterable})",
			WhileStatement w => $"While({w.Condition})",
			BlockStatement b => $"Block({b.Statements.Count})",
			_ => stmt.ToString()
		};
	}
}