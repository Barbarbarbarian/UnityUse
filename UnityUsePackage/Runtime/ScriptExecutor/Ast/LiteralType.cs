namespace UnityUse.ScriptExecutor.Ast {
	/// <summary>
	/// 字面量类型
	/// </summary>
	public enum LiteralType
	{
		Integer,
		Float,
		String,
		Boolean,
		Null,
		/// <summary>char 字面量（ANTLR-only；legacy 解析器不支持）</summary>
		Char
	}
}