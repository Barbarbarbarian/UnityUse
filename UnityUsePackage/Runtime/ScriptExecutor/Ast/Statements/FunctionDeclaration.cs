using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast.Visitors;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 函数参数
    /// </summary>
    public class FunctionParameter
    {
        /// <summary>
        /// 参数名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 参数类型名（null 表示无类型标注）
        /// </summary>
        public string TypeName { get; set; }
    }

    /// <summary>
    /// 函数声明语句
    /// </summary>
    public class FunctionDeclaration : Statement
    {
        /// <summary>
        /// 返回类型名（"void"、"function" 或自定义类型名，装饰性）
        /// </summary>
        public string ReturnTypeName { get; set; }

        /// <summary>
        /// 函数名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 参数列表
        /// </summary>
        public List<FunctionParameter> Parameters { get; set; } = new List<FunctionParameter>();

        /// <summary>
        /// 函数体
        /// </summary>
        public BlockStatement Body { get; set; }

        public override TResult Accept<TResult>(IStatementVisitor<TResult> visitor)
            => visitor.VisitFunctionDeclaration(this);
    }
}
