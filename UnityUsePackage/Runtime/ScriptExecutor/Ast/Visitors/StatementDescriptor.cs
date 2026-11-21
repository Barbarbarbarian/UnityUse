#nullable enable
using System.Linq;

namespace UnityUse.ScriptExecutor.Ast.Visitors
{
    /// <summary>
    /// 语句描述器
    /// <para>
    /// 将语句转换为简短的描述文本，用于调试和日志输出。
    /// 实现为单例模式，通过 <see cref="Describe"/> 方法使用。
    /// </para>
    /// </summary>
    internal class StatementDescriptor : IStatementVisitor<string>
    {
        /// <summary>
        /// 单例实例
        /// </summary>
        public static readonly StatementDescriptor Instance = new();

        private StatementDescriptor() { }

        /// <summary>
        /// 描述语句
        /// </summary>
        /// <param name="stmt">要描述的语句</param>
        /// <returns>语句的简短描述</returns>
        public static string Describe(Statement stmt) => stmt.Accept(Instance);

        public string VisitVarDeclaration(VarDeclaration stmt)
            => $"var {stmt.Name} = ...";

        public string VisitExpressionStatement(ExpressionStatement stmt)
            => "expression";

        public string VisitAssignment(Assignment stmt)
            => "assignment";

        public string VisitIf(IfStatement stmt)
            => $"if ({stmt.Condition})";

        public string VisitFor(ForStatement stmt)
            => "for loop";

        public string VisitForEach(ForEachStatement stmt)
            => stmt.TypeName != null
                ? $"foreach ({stmt.TypeName} {stmt.VariableName})"
                : $"foreach ({stmt.VariableName})";

        public string VisitWhile(WhileStatement stmt)
            => $"while ({stmt.Condition})";

        public string VisitBlock(BlockStatement stmt)
            => $"block ({stmt.Statements.Count} statements)";

        public string VisitDoWhile(DoWhileStatement stmt)
            => $"do-while ({stmt.Condition})";

        public string VisitSwitch(SwitchStatement stmt)
            => $"switch ({stmt.Value}) — {stmt.Sections.Count} section(s)";

        public string VisitTry(TryStatement stmt)
            => stmt.CatchClauses.Count > 0
                ? $"try-catch ({stmt.CatchClauses.Count} clause(s){(stmt.FinallyBlock != null ? ", finally" : "")})"
                : (stmt.FinallyBlock != null ? "try-finally" : "try");

        public string VisitThrow(ThrowStatement stmt)
            => stmt.Value != null ? "throw <expr>" : "throw";

        public string VisitMultiVarDeclaration(MultiVarDeclaration stmt)
            => $"var {string.Join(", ", stmt.Declarations.Select(d => d.Name))}";

        public string VisitBreak(BreakStatement stmt)
            => "break";

        public string VisitContinue(ContinueStatement stmt)
            => "continue";

        public string VisitReturn(ReturnStatement stmt)
            => stmt.Value != null ? "return ..." : "return";

        public string VisitFunctionDeclaration(FunctionDeclaration stmt)
        {
            var paramStr = string.Join(", ", stmt.Parameters.Select(p =>
                p.TypeName != null ? $"{p.TypeName} {p.Name}" : p.Name));
            return $"function {stmt.Name}({paramStr})";
        }

        public string VisitUsing(UsingStatement stmt)
            => $"using {stmt.Namespace}";

        public string VisitUsingResource(UsingResourceStatement stmt)
            => stmt.VariableDeclaration != null ? $"using ({stmt.VariableDeclaration})" : $"using ({stmt.Resource})";
    }
}
