using System;

namespace UnityUse.ScriptExecutor {
	/// <summary>
	/// 脚本运行时异常
	/// </summary>
	internal class ScriptRuntimeException : Exception
	{
		public int Line { get; }
		public int Column { get; }

		public ScriptRuntimeException(int line, int column, string message)
			: base(message)
		{
			Line = line;
			Column = column;
		}

		public ScriptRuntimeException(string message)
			: base(message)
		{
			Line = -1;
			Column = -1;
		}
	}
}