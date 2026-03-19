using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UnityUse.ScriptExecutor.Ast
{
    /// <summary>
    /// 语句基类
    /// </summary>
    public abstract class Statement : AstNode
    {
        public override string ToString() => $"{GetType().Name}";
    }

    /// <summary>
    /// 程序（语句列表）
    /// </summary>
    public class Program : AstNode
    {
        public List<Statement> Statements { get; } = new List<Statement>();

        public override string ToString()
        {
            var count = Statements.Count;
            return $"Program({count} stmt{(count != 1 ? "s" : "")})";
        }

        /// <summary>
        /// 生成格式化的 AST 树形输出
        /// </summary>
        public string ToTreeString()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Program");
            foreach (var stmt in Statements)
            {
                AppendTreeLine(sb, stmt, "", true);
            }
            return sb.ToString();
        }

        private void AppendTreeLine(StringBuilder sb, Statement stmt, string indent, bool isLast)
        {
            var prefix = isLast ? "└─ " : "├─ ";
            sb.AppendLine($"{indent}{prefix}{FormatStatement(stmt)}");

            var childIndent = indent + (isLast ? "   " : "│  ");

            switch (stmt)
            {
                case BlockStatement block:
                    for (int i = 0; i < block.Statements.Count; i++)
                    {
                        AppendTreeLine(sb, block.Statements[i], childIndent, i == block.Statements.Count - 1);
                    }
                    break;

                case IfStatement ifStmt:
                    if (ifStmt.ThenBranch != null)
                    {
                        AppendTreeLine(sb, ifStmt.ThenBranch, childIndent, ifStmt.ElseBranch == null);
                    }
                    if (ifStmt.ElseBranch != null)
                    {
                        AppendTreeLine(sb, ifStmt.ElseBranch, childIndent, true);
                    }
                    break;

                case ForStatement forStmt:
                    if (forStmt.Body != null)
                    {
                        AppendTreeLine(sb, forStmt.Body, childIndent, true);
                    }
                    break;

                case ForEachStatement forEachStmt:
                    if (forEachStmt.Body != null)
                    {
                        AppendTreeLine(sb, forEachStmt.Body, childIndent, true);
                    }
                    break;

                case WhileStatement whileStmt:
                    if (whileStmt.Body != null)
                    {
                        AppendTreeLine(sb, whileStmt.Body, childIndent, true);
                    }
                    break;
            }
        }

        private string FormatStatement(Statement stmt) => stmt switch
        {
            VarDeclaration v => v.TypeName != null
                ? $"Var({v.TypeName} {v.Name} = {v.Initializer})"
                : $"Var({v.Name} = {v.Initializer})",
            ExpressionStatement e => $"Expr({e.Expression})",
            Assignment a => $"Assign({a.Target} = {a.Value})",
            IfStatement i => $"If({i.Condition})",
            ForStatement f => $"For({f.Initializer}; {f.Condition}; {f.Iterator})",
            ForEachStatement fe => $"Foreach({fe.VariableName} in {fe.Iterable})",
            WhileStatement w => $"While({w.Condition})",
            BlockStatement b => $"Block({b.Statements.Count})",
            _ => stmt.ToString()
        };
    }

    /// <summary>
    /// 变量声明语句
    /// </summary>
    public class VarDeclaration : Statement
    {
        /// <summary>
        /// 类型名（null 表示 "var"，否则为显式类型名如 "Button"、"GameObject" 等）
        /// </summary>
        public string? TypeName { get; set; }

        /// <summary>
        /// 变量名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 初始值表达式
        /// </summary>
        public Expression Initializer { get; set; }

        public override string ToString() =>
            TypeName != null ? $"Var({TypeName} {Name} = {Initializer})" : $"Var({Name} = {Initializer})";
    }

    /// <summary>
    /// 表达式语句
    /// </summary>
    public class ExpressionStatement : Statement
    {
        public Expression Expression { get; set; }

        public override string ToString() => $"Expr({Expression})";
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

        public override string ToString() => $"Assign({Target} = {Value})";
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

        public override string ToString()
        {
            var hasElse = ElseBranch != null;
            return hasElse ? $"If({Condition}) else" : $"If({Condition})";
        }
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

        public override string ToString() => $"For({Initializer}; {Condition}; {Iterator})";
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

        public override string ToString() => $"Foreach({VariableName} in {Iterable})";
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

        public override string ToString() => $"While({Condition})";
    }

    /// <summary>
    /// 代码块
    /// </summary>
    public class BlockStatement : Statement
    {
        public List<Statement> Statements { get; } = new List<Statement>();

        public override string ToString() => $"Block({Statements.Count} stmts)";
    }

    /// <summary>
    /// break 语句
    /// </summary>
    public class BreakStatement : Statement
    {
        public override string ToString() => "Break";
    }

    /// <summary>
    /// continue 语句
    /// </summary>
    public class ContinueStatement : Statement
    {
        public override string ToString() => "Continue";
    }

    /// <summary>
    /// return 语句
    /// </summary>
    public class ReturnStatement : Statement
    {
        /// <summary>
        /// 返回值表达式（可选）
        /// </summary>
        public Expression Value { get; set; }

        public override string ToString() => Value != null ? $"Return({Value})" : "Return";
    }

    /// <summary>
    /// using 语句（命名空间导入）
    /// </summary>
    public class UsingStatement : Statement
    {
        /// <summary>
        /// 命名空间名（如 UnityEngine.SceneManagement）
        /// </summary>
        public string Namespace { get; set; }

        public override string ToString() => $"Using({Namespace})";
    }
}