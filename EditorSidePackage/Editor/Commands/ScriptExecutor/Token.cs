using System;

namespace UnityMcp.Editor.Commands.ScriptExecutor
{
    /// <summary>
    /// 词法单元
    /// </summary>
    public readonly struct Token
    {
        /// <summary>
        /// Token 类型
        /// </summary>
        public TokenType Type { get; }

        /// <summary>
        /// Token 文本值
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// 行号（1-based）
        /// </summary>
        public int Line { get; }

        /// <summary>
        /// 列号（1-based）
        /// </summary>
        public int Column { get; }

        public Token(TokenType type, string value, int line, int column)
        {
            Type = type;
            Value = value;
            Line = line;
            Column = column;
        }

        public override string ToString()
        {
            return $"[{Line}:{Column}] {Type}: '{Value}'";
        }
    }
}
