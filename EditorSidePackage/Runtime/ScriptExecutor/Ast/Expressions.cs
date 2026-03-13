using System;
using System.Collections.Generic;

namespace UnityMcp.ScriptExecutor.Ast
{
    /// <summary>
    /// 表达式基类
    /// </summary>
    public abstract class Expression : AstNode { }

    /// <summary>
    /// 字面量表达式（数字、字符串、布尔、null）
    /// </summary>
    public class LiteralExpression : Expression
    {
        public object Value { get; set; }
        public LiteralType Type { get; set; }
    }

    /// <summary>
    /// 字面量类型
    /// </summary>
    public enum LiteralType
    {
        Integer,
        Float,
        String,
        Boolean,
        Null
    }

    /// <summary>
    /// 标识符表达式（变量名）
    /// </summary>
    public class IdentifierExpression : Expression
    {
        public string Name { get; set; }
    }

    /// <summary>
    /// 二元运算表达式
    /// </summary>
    public class BinaryExpression : Expression
    {
        public Expression Left { get; set; }
        public TokenType Operator { get; set; }
        public Expression Right { get; set; }
    }

    /// <summary>
    /// 一元运算表达式
    /// </summary>
    public class UnaryExpression : Expression
    {
        public TokenType Operator { get; set; }
        public Expression Operand { get; set; }
    }

    /// <summary>
    /// 自增/自减表达式 (i++, ++i, i--, --i)
    /// </summary>
    public class IncrementExpression : Expression
    {
        /// <summary>
        /// 操作数（必须是可赋值的目标）
        /// </summary>
        public Expression Operand { get; set; }

        /// <summary>
        /// 运算符类型 (PlusPlus 或 MinusMinus)
        /// </summary>
        public TokenType Operator { get; set; }

        /// <summary>
        /// 是否是前缀形式 (++i vs i++)
        /// </summary>
        public bool IsPrefix { get; set; }
    }

    /// <summary>
    /// 成员访问表达式（a.b.c）
    /// </summary>
    public class MemberAccessExpression : Expression
    {
        /// <summary>
        /// 目标对象表达式
        /// </summary>
        public Expression Target { get; set; }

        /// <summary>
        /// 成员名
        /// </summary>
        public string MemberName { get; set; }
    }

    /// <summary>
    /// 方法调用表达式
    /// </summary>
    public class MethodCallExpression : Expression
    {
        /// <summary>
        /// 目标对象表达式（null 表示静态方法或全局方法）
        /// </summary>
        public Expression Target { get; set; }

        /// <summary>
        /// 方法名
        /// </summary>
        public string MethodName { get; set; }

        /// <summary>
        /// 类型参数（泛型方法，如 GetComponent&lt;Rigidbody&gt;）
        /// </summary>
        public string TypeArgument { get; set; }

        /// <summary>
        /// 参数列表
        /// </summary>
        public List<Expression> Arguments { get; } = new List<Expression>();
    }

    /// <summary>
    /// 对象创建表达式（new TypeName(args)）
    /// </summary>
    public class NewObjectExpression : Expression
    {
        /// <summary>
        /// 类型名
        /// </summary>
        public string TypeName { get; set; }

        /// <summary>
        /// 参数列表
        /// </summary>
        public List<Expression> Arguments { get; } = new List<Expression>();
    }

    /// <summary>
    /// 数组访问表达式（array[index]）
    /// </summary>
    public class IndexerExpression : Expression
    {
        public Expression Target { get; set; }
        public Expression Index { get; set; }
    }

    /// <summary>
    /// 括号表达式
    /// </summary>
    public class ParenthesizedExpression : Expression
    {
        public Expression Expression { get; set; }
    }

    /// <summary>
    /// 三元条件表达式 (condition ? trueExpr : falseExpr)
    /// </summary>
    public class ConditionalExpression : Expression
    {
        public Expression Condition { get; set; }
        public Expression TrueExpression { get; set; }
        public Expression FalseExpression { get; set; }
    }

    /// <summary>
    /// 数组字面量表达式 [a, b, c]
    /// </summary>
    public class ArrayLiteralExpression : Expression
    {
        public List<Expression> Elements { get; } = new List<Expression>();
    }
}
