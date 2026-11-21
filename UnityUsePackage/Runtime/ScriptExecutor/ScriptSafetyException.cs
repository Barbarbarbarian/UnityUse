using System;

namespace UnityUse.ScriptExecutor {
	/// <summary>
	/// 安全检查异常
	/// </summary>
	internal class ScriptSafetyException : Exception
	{
		public int Line { get; }
		public int Column { get; }

		public ScriptSafetyException(int line, int column, string message)
			: base(message)
		{
			Line = line;
			Column = column;
		}
	}
}