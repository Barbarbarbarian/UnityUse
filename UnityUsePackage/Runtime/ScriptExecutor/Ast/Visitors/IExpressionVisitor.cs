namespace UnityUse.ScriptExecutor.Ast.Visitors
{
    /// <summary>
    /// 表达式访问者接口
    /// </summary>
    /// <typeparam name="TResult">访问结果类型</typeparam>
    public interface IExpressionVisitor<TResult>
    {
        TResult VisitLiteral(LiteralExpression expr);
        TResult VisitIdentifier(IdentifierExpression expr);
        TResult VisitBinary(BinaryExpression expr);
        TResult VisitUnary(UnaryExpression expr);
        TResult VisitIncrement(IncrementExpression expr);
        TResult VisitMemberAccess(MemberAccessExpression expr);
        TResult VisitMethodCall(MethodCallExpression expr);
        TResult VisitNewObject(NewObjectExpression expr);
        TResult VisitIndexer(IndexerExpression expr);
        TResult VisitParenthesized(ParenthesizedExpression expr);
        TResult VisitConditional(ConditionalExpression expr);
        TResult VisitAs(AsExpression expr);
        TResult VisitCast(CastExpression expr);
        TResult VisitArrayLiteral(ArrayLiteralExpression expr);
        TResult VisitNewArray(NewArrayExpression expr);
        TResult VisitInterpolatedString(InterpolatedStringExpression expr);
        TResult VisitObjectLiteral(ObjectLiteralExpression expr);
        TResult VisitAssignment(AssignmentExpression expr);
    }
}
