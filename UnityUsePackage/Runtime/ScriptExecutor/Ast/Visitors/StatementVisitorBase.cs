namespace UnityUse.ScriptExecutor.Ast.Visitors
{
    /// <summary>
    /// 语句访问者抽象基类
    /// <para>
    /// 提供所有 Visit 方法的默认实现（返回 default(TResult)），
    /// 子类只需重写需要的方法。
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">访问结果类型</typeparam>
    public abstract class StatementVisitorBase<TResult> : IStatementVisitor<TResult>
    {
        public virtual TResult VisitVarDeclaration(VarDeclaration stmt) => default;
        public virtual TResult VisitExpressionStatement(ExpressionStatement stmt) => default;
        public virtual TResult VisitAssignment(Assignment stmt) => default;
        public virtual TResult VisitIf(IfStatement stmt) => default;
        public virtual TResult VisitFor(ForStatement stmt) => default;
        public virtual TResult VisitForEach(ForEachStatement stmt) => default;
        public virtual TResult VisitWhile(WhileStatement stmt) => default;
        public virtual TResult VisitBlock(BlockStatement stmt) => default;
        public virtual TResult VisitBreak(BreakStatement stmt) => default;
        public virtual TResult VisitContinue(ContinueStatement stmt) => default;
        public virtual TResult VisitReturn(ReturnStatement stmt) => default;
        public virtual TResult VisitUsing(UsingStatement stmt) => default;
    }
}
