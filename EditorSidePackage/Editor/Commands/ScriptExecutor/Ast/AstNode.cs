using System;

namespace UnityMcp.Editor.Commands.ScriptExecutor.Ast
{
    /// <summary>
    /// AST 节点基类
    /// </summary>
    public abstract class AstNode
    {
        /// <summary>
        /// 行号（1-based）
        /// </summary>
        public int Line { get; set; }

        /// <summary>
        /// 列号（1-based）
        /// </summary>
        public int Column { get; set; }
    }
}
