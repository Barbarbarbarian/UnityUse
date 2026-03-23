using System;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 脚本解析异常
    /// </summary>
    public class ScriptParseException : Exception
    {
        public int Line { get; }
        public int Column { get; }

        public ScriptParseException(int line, int column, string message)
            : base($"Line {line}, Column {column}: {message}")
        {
            Line = line;
            Column = column;
        }
    }
}
