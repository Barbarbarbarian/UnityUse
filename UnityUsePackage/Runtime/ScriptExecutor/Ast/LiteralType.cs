namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 字面量类型
	/// </summary>
	public enum LiteralType
	{
		Integer,
		Float,
		/// <summary>double 字面量（2026-09：无后缀小数/d/D 后缀，对齐 C# 语义）</summary>
		Double,
		String,
		Boolean,
		Null,
		/// <summary>char 字面量（ANTLR-only；legacy 解析器不支持）</summary>
		Char
	}
}