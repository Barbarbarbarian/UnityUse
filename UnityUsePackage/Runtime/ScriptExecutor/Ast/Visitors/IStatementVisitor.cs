namespace UnityUse.ScriptExecutor.Ast.Visitors
{
    /// <summary>
    /// 语句访问者接口
    /// </summary>
    /// <typeparam name="TResult">访问结果类型</typeparam>
    public interface IStatementVisitor<TResult>
    {
        TResult VisitVarDeclaration(VarDeclaration stmt);
        TResult VisitExpressionStatement(ExpressionStatement stmt);
        TResult VisitAssignment(Assignment stmt);
        TResult VisitIf(IfStatement stmt);
        TResult VisitFor(ForStatement stmt);
        TResult VisitForEach(ForEachStatement stmt);
        TResult VisitWhile(WhileStatement stmt);
        TResult VisitBlock(BlockStatement stmt);
        TResult VisitBreak(BreakStatement stmt);
        TResult VisitContinue(ContinueStatement stmt);
        TResult VisitReturn(ReturnStatement stmt);
        TResult VisitFunctionDeclaration(FunctionDeclaration stmt);
        TResult VisitUsing(UsingStatement stmt);
    }
}
