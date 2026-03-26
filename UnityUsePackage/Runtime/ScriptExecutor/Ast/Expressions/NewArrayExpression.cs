using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 数组创建表达式 (new Type[size] 或 new Type[size] { ... })
    /// <para>
    /// 支持：
    /// - new int[5] - 固定大小数组
    /// - new GameObject[count] - 变量大小数组
    /// - new int[3] { 1, 2, 3 } - 带初始化器的大小数组
    /// </para>
    /// </summary>
    public class NewArrayExpression : Expression
    {
        /// <summary>
        /// 元素类型名（如 "int", "GameObject", "UnityEngine.Vector3"）
        /// </summary>
        public string ElementTypeName { get; set; }

        /// <summary>
        /// 数组大小表达式（可以是常量、变量或表达式）
        /// </summary>
        public Expression SizeExpression { get; set; }

        /// <summary>
        /// 可选的初始化器列表
        /// </summary>
        public List<Expression> Initializers { get; } = new List<Expression>();

        public override TResult Accept<TResult>(IExpressionVisitor<TResult> visitor)
            => visitor.VisitNewArray(this);

        public override string ToString()
        {
            var size = SizeExpression?.ToString() ?? "?";
            if (Initializers.Count > 0)
            {
                var inits = string.Join(", ", Initializers);
                return $"NewArray({ElementTypeName}[{size}] {{ {inits} }})";
            }
            return $"NewArray({ElementTypeName}[{size}])";
        }
    }
}
