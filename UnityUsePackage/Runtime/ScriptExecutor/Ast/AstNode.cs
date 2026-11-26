using System;

namespace UnityUse.ScriptExecutor.Ast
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

        /// <summary>
        /// 调试/日志用的节点名：运行时类型名（如 "BinaryExpression"）。原先 Expression 与
        /// Statement 各覆写一份相同实现，上提到公共基类。
        /// </summary>
        public override string ToString() => GetType().Name;
    }
}
