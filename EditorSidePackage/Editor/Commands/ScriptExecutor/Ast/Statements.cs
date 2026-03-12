using System;
using System.Collections.Generic;

namespace UnityMcp.Editor.Commands.ScriptExecutor.Ast
{
    /// <summary>
    /// 语句基类
    /// </summary>
    public abstract class Statement : AstNode { }

    /// <summary>
    /// 程序（语句列表）
    /// </summary>
    public class Program : AstNode
    {
        public List<Statement> Statements { get; } = new List<Statement>();
    }

    /// <summary>
    /// 变量声明语句
    /// </summary>
    public class VarDeclaration : Statement
    {
        /// <summary>
        /// 变量名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 初始值表达式
        /// </summary>
        public Expression Initializer { get; set; }
    }

    /// <summary>
    /// 表达式语句
    /// </summary>
    public class ExpressionStatement : Statement
    {
        public Expression Expression { get; set; }
    }

    /// <summary>
    /// 赋值语句
    /// </summary>
    public class Assignment : Statement
    {
        /// <summary>
        /// 目标表达式（如 member.access）
        /// </summary>
        public Expression Target { get; set; }

        /// <summary>
        /// 值表达式
        /// </summary>
        public Expression Value { get; set; }
    }

    /// <summary>
    /// if 语句
    /// </summary>
    public class IfStatement : Statement
    {
        /// <summary>
        /// 条件表达式
        /// </summary>
        public Expression Condition { get; set; }

        /// <summary>
        /// then 分支
        /// </summary>
        public Statement ThenBranch { get; set; }

        /// <summary>
        /// else 分支（可选）
        /// </summary>
        public Statement ElseBranch { get; set; }
    }

    /// <summary>
    /// for 循环语句
    /// </summary>
    public class ForStatement : Statement
    {
        /// <summary>
        /// 初始化语句
        /// </summary>
        public Statement Initializer { get; set; }

        /// <summary>
        /// 条件表达式
        /// </summary>
        public Expression Condition { get; set; }

        /// <summary>
        /// 迭代语句（通常是赋值或表达式）
        /// </summary>
        public Statement Iterator { get; set; }

        /// <summary>
        /// 循环体
        /// </summary>
        public Statement Body { get; set; }
    }

    /// <summary>
    /// foreach 循环语句
    /// </summary>
    public class ForEachStatement : Statement
    {
        /// <summary>
        /// 迭代变量名
        /// </summary>
        public string VariableName { get; set; }

        /// <summary>
        /// 可迭代表达式
        /// </summary>
        public Expression Iterable { get; set; }

        /// <summary>
        /// 循环体
        /// </summary>
        public Statement Body { get; set; }
    }

    /// <summary>
    /// while 循环语句
    /// </summary>
    public class WhileStatement : Statement
    {
        /// <summary>
        /// 条件表达式
        /// </summary>
        public Expression Condition { get; set; }

        /// <summary>
        /// 循环体
        /// </summary>
        public Statement Body { get; set; }
    }

    /// <summary>
    /// 代码块
    /// </summary>
    public class BlockStatement : Statement
    {
        public List<Statement> Statements { get; } = new List<Statement>();
    }
}
