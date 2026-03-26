namespace UnityUse.ScriptExecutor.Ast.Visitors
{
    /// <summary>
    /// 表达式访问者抽象基类
    /// <para>
    /// 提供所有 Visit 方法的默认实现（返回 default(TResult)），
    /// 子类只需重写需要的方法。
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">访问结果类型</typeparam>
    public abstract class ExpressionVisitorBase<TResult> : IExpressionVisitor<TResult>
    {
        public virtual TResult VisitLiteral(LiteralExpression expr) => default;
        public virtual TResult VisitIdentifier(IdentifierExpression expr) => default;
        public virtual TResult VisitBinary(BinaryExpression expr) => default;
        public virtual TResult VisitUnary(UnaryExpression expr) => default;
        public virtual TResult VisitIncrement(IncrementExpression expr) => default;
        public virtual TResult VisitMemberAccess(MemberAccessExpression expr) => default;
        public virtual TResult VisitMethodCall(MethodCallExpression expr) => default;
        public virtual TResult VisitNewObject(NewObjectExpression expr) => default;
        public virtual TResult VisitIndexer(IndexerExpression expr) => default;
        public virtual TResult VisitParenthesized(ParenthesizedExpression expr) => default;
        public virtual TResult VisitConditional(ConditionalExpression expr) => default;
        public virtual TResult VisitAs(AsExpression expr) => default;
        public virtual TResult VisitCast(CastExpression expr) => default;
        public virtual TResult VisitArrayLiteral(ArrayLiteralExpression expr) => default;
        public virtual TResult VisitNewArray(NewArrayExpression expr) => default;
        public virtual TResult VisitInterpolatedString(InterpolatedStringExpression expr) => default;
        public virtual TResult VisitObjectLiteral(ObjectLiteralExpression expr) => default;
        public virtual TResult VisitAssignment(AssignmentExpression expr) => default;
    }
}
