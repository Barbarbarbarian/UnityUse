using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 表达式基类
    /// </summary>
    public abstract class Expression : AstNode
    {
        public override string ToString()
        {
            return $"{GetType().Name}";
        }
    }

    /// <summary>
    /// 字面量表达式（数字、字符串、布尔、null）
    /// </summary>
    public class LiteralExpression : Expression
    {
        public object Value { get; set; }
        public LiteralType Type { get; set; }

        public override string ToString()
        {
            return Type switch
            {
                LiteralType.String => $"Literal(\"{Value}\")",
                LiteralType.Null => "Literal(null)",
                LiteralType.Boolean => $"Literal({Value})",
                _ => $"Literal({Value})"
            };
        }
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

        public override string ToString() => $"Id({Name})";
    }

    /// <summary>
    /// 二元运算表达式
    /// </summary>
    public class BinaryExpression : Expression
    {
        public Expression Left { get; set; }
        public TokenType Operator { get; set; }
        public Expression Right { get; set; }

        public override string ToString() => $"Binary({Left} {OpToString(Operator)} {Right})";

        private static string OpToString(TokenType op) => op switch
        {
            TokenType.Plus => "+",
            TokenType.Minus => "-",
            TokenType.Asterisk => "*",
            TokenType.Slash => "/",
            TokenType.Percent => "%",
            TokenType.EqualEqual => "==",
            TokenType.BangEqual => "!=",
            TokenType.Less => "<",
            TokenType.LessEqual => "<=",
            TokenType.Greater => ">",
            TokenType.GreaterEqual => ">=",
            TokenType.AmpersandAmpersand => "&&",
            TokenType.PipePipe => "||",
            _ => op.ToString()
        };
    }

    /// <summary>
    /// 一元运算表达式
    /// </summary>
    public class UnaryExpression : Expression
    {
        public TokenType Operator { get; set; }
        public Expression Operand { get; set; }

        public override string ToString()
        {
            var op = Operator == TokenType.Minus ? "-" : "!";
            return $"Unary({op}{Operand})";
        }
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

        public override string ToString()
        {
            var op = Operator == TokenType.PlusPlus ? "++" : "--";
            return IsPrefix ? $"Inc({op}{Operand})" : $"Inc({Operand}{op})";
        }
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

        public override string ToString() => $"Member({Target}.{MemberName})";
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

        public override string ToString()
        {
            var target = Target?.ToString() ?? "";
            var generic = TypeArgument != null ? $"<{TypeArgument}>" : "";
            var args = string.Join(", ", Arguments);
            var prefix = string.IsNullOrEmpty(target) ? "" : $"{target}.";
            return $"Call({prefix}{MethodName}{generic}({args}))";
        }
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

        public override string ToString()
        {
            var args = string.Join(", ", Arguments);
            return $"New({TypeName}({args}))";
        }
    }

    /// <summary>
    /// 数组访问表达式（array[index]）
    /// </summary>
    public class IndexerExpression : Expression
    {
        public Expression Target { get; set; }
        public Expression Index { get; set; }

        public override string ToString() => $"Index({Target}[{Index}])";
    }

    /// <summary>
    /// 括号表达式
    /// </summary>
    public class ParenthesizedExpression : Expression
    {
        public Expression Expression { get; set; }

        public override string ToString() => $"Paren({Expression})";
    }

    /// <summary>
    /// 三元条件表达式 (condition ? trueExpr : falseExpr)
    /// </summary>
    public class ConditionalExpression : Expression
    {
        public Expression Condition { get; set; }
        public Expression TrueExpression { get; set; }
        public Expression FalseExpression { get; set; }

        public override string ToString() => $"Cond({Condition} ? {TrueExpression} : {FalseExpression})";
    }

    /// <summary>
    /// as 类型转换表达式 (expr as TypeName)
    /// </summary>
    public class AsExpression : Expression
    {
        /// <summary>
        /// 要转换的表达式
        /// </summary>
        public Expression Expression { get; set; }

        /// <summary>
        /// 目标类型名
        /// </summary>
        public string TypeName { get; set; }

        public override string ToString() => $"As({Expression} as {TypeName})";
    }

    /// <summary>
    /// 数组字面量表达式 [a, b, c]
    /// </summary>
    public class ArrayLiteralExpression : Expression
    {
        public List<Expression> Elements { get; } = new List<Expression>();

        public override string ToString()
        {
            var elements = string.Join(", ", Elements);
            return $"Array([{elements}])";
        }
    }

    /// <summary>
    /// 插值字符串表达式 $"text {expr} text {expr}..."
    /// </summary>
    public class InterpolatedStringExpression : Expression
    {
        /// <summary>
        /// 字符串段列表，每个段要么是纯文本（string），要么是表达式（Expression）
        /// </summary>
        public List<object> Segments { get; } = new List<object>();

        public override string ToString()
        {
            var parts = new List<string>();
            foreach (var segment in Segments)
            {
                if (segment is string text)
                    parts.Add($"Text(\"{text}\")");
                else if (segment is Expression expr)
                    parts.Add($"Expr({expr})");
            }
            return $"Interpolated({string.Join(", ", parts)})";
        }
    }

    /// <summary>
    /// 对象字面量表达式 { key: value, key2: value2 }
    /// </summary>
    public class ObjectLiteralExpression : Expression
    {
        /// <summary>
        /// 键值对列表，保持定义顺序
        /// </summary>
        public List<(string Key, Expression Value)> Properties { get; } = new List<(string, Expression)>();

        public override string ToString()
        {
            var props = Properties.Select(p => $"{p.Key}: {p.Value}");
            return $"Object({{{string.Join(", ", props)}}})";
        }
    }
}