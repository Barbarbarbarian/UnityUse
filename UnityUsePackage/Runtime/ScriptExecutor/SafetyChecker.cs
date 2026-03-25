using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Reflection;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 安全检查器 - 检查 AST 中的危险操作
    /// </summary>
    public class SafetyChecker
    {
        // 禁止的类型（完整名称）
        private static readonly HashSet<string> ForbiddenTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            // 文件操作
            "System.IO.File",
            "System.IO.Directory",
            "System.IO.FileStream",
            "System.IO.StreamReader",
            "System.IO.StreamWriter",
            "System.IO.BinaryReader",
            "System.IO.BinaryWriter",
            // 网络操作
            "System.Net.WebClient",
            "System.Net.Http.HttpClient",
            "System.Net.Sockets.Socket",
            "System.Net.Sockets.TcpClient",
            "System.Net.Sockets.UdpClient",
            // 进程操作
            "System.Diagnostics.Process",
            "System.Diagnostics.ProcessStartInfo",
            // 反射
            "System.Reflection.Assembly",
            "System.Reflection.MethodInfo",
            "System.Reflection.TypeInfo",
            // 不安全
            "System.IntPtr",
            "System.UIntPtr",
        };

        // 禁止的方法（不含目标类型，仅方法名）
        private static readonly HashSet<string> ForbiddenMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            // 反射
            "Invoke",
            "InvokeMember",
            "GetMethod",
            "GetProperty",
            "GetField",
            "GetConstructor",
            // 危险 Unity API
            "ExecuteMenuItem",
            "OpenFile",
            "SaveFile",
            "SaveFilePanel",
            "OpenFilePanel",
            "OpenFolderPanel",
            // 资源操作
            "Resources.UnloadUnusedAssets",
        };

        // 禁止的方法前缀（用于目标类型匹配）
        private static readonly HashSet<string> ForbiddenMethodPrefixes = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.IO.",
            "System.Net.",
            "System.Diagnostics.",
            "System.Reflection.",
        };

        // 允许的类型白名单（这些类型的方法不受禁止列表限制）
        private static readonly HashSet<string> AllowedTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "PropUtils",
            "EditorUtils",
        };

        /// <summary>
        /// 检查 AST 的安全性
        /// </summary>
        public void Check(Program program)
        {
            foreach (var stmt in program.Statements)
            {
                CheckStatement(stmt);
            }
        }

        private void CheckStatement(Statement stmt)
        {
            switch (stmt)
            {
                case VarDeclaration varDecl:
                    if (varDecl.Initializer != null)
                        CheckExpression(varDecl.Initializer);
                    break;

                case Assignment assignment:
                    CheckExpression(assignment.Target);
                    CheckExpression(assignment.Value);
                    break;

                case ExpressionStatement exprStmt:
                    CheckExpression(exprStmt.Expression);
                    break;

                case IfStatement ifStmt:
                    CheckExpression(ifStmt.Condition);
                    CheckStatement(ifStmt.ThenBranch);
                    if (ifStmt.ElseBranch != null)
                        CheckStatement(ifStmt.ElseBranch);
                    break;

                case ForStatement forStmt:
                    if (forStmt.Initializer != null)
                        CheckStatement(forStmt.Initializer);
                    if (forStmt.Condition != null)
                        CheckExpression(forStmt.Condition);
                    if (forStmt.Iterator != null)
                        CheckStatement(forStmt.Iterator);
                    CheckStatement(forStmt.Body);
                    break;

                case ForEachStatement forEachStmt:
                    CheckExpression(forEachStmt.Iterable);
                    CheckStatement(forEachStmt.Body);
                    break;

                case BlockStatement block:
                    foreach (var s in block.Statements)
                        CheckStatement(s);
                    break;
            }
        }

        private void CheckExpression(Expression expr)
        {
            switch (expr)
            {
                case LiteralExpression _:
                    // 字面量安全
                    break;

                case IdentifierExpression ident:
                    CheckIdentifier(ident.Name, expr.Line, expr.Column);
                    break;

                case BinaryExpression binary:
                    CheckExpression(binary.Left);
                    CheckExpression(binary.Right);
                    break;

                case UnaryExpression unary:
                    CheckExpression(unary.Operand);
                    break;

                case MemberAccessExpression memberAccess:
                    CheckExpression(memberAccess.Target);
                    break;

                case MethodCallExpression methodCall:
                    CheckMethodCall(methodCall);
                    break;

                case NewObjectExpression newObj:
                    CheckNewObject(newObj);
                    break;

                case IndexerExpression indexer:
                    CheckExpression(indexer.Target);
                    CheckExpression(indexer.Index);
                    break;

                case ParenthesizedExpression paren:
                    CheckExpression(paren.Expression);
                    break;

                case AsExpression asExpr:
                    CheckExpression(asExpr.Expression);
                    break;

                case CastExpression castExpr:
                    CheckExpression(castExpr.Expression);
                    CheckCastTarget(castExpr);
                    break;
            }
        }

        private void CheckIdentifier(string name, int line, int column)
        {
            // 检查是否尝试访问禁止的类型
            if (ForbiddenTypes.Contains(name))
            {
                throw new ScriptSafetyException(line, column,
                    $"Access to type '{name}' is not allowed");
            }
        }

        private void CheckMethodCall(MethodCallExpression methodCall)
        {
            var methodName = methodCall.MethodName;

            // 检查目标是否在白名单中（支持嵌套的 Member 表达式，如 UnityUse.Editor.PropUtils）
            bool isAllowedTarget = IsAllowedTarget(methodCall.Target);

            // 检查方法名是否在禁止列表中（白名单类型跳过此检查）
            if (!isAllowedTarget && ForbiddenMethods.Contains(methodName))
            {
                throw new ScriptSafetyException(methodCall.Line, methodCall.Column,
                    $"Method '{methodName}' is not allowed");
            }

            // 检查目标
            if (methodCall.Target != null)
            {
                CheckExpression(methodCall.Target);

                // 检查是否是禁止类型上的方法调用（白名单类型跳过此检查）
                if (!isAllowedTarget)
                {
                    var fullTypeName = GetFullTypeName(methodCall.Target);
                    if (fullTypeName != null && ForbiddenTypes.Contains(fullTypeName))
                    {
                        throw new ScriptSafetyException(methodCall.Line, methodCall.Column,
                            $"Cannot call method on type '{fullTypeName}'");
                    }
                }
            }

            // 检查参数
            foreach (var arg in methodCall.Arguments)
            {
                CheckExpression(arg);
            }
        }

        /// <summary>
        /// 检查目标是否在白名单中（支持嵌套的 Member 表达式）
        /// </summary>
        private bool IsAllowedTarget(Expression? target)
        {
            if (target == null) return false;

            // 获取完整类型名称的最后一部分（如 UnityUse.Editor.PropUtils -> PropUtils）
            var shortName = GetShortTypeName(target);
            if (shortName != null && AllowedTypes.Contains(shortName))
            {
                return true;
            }

            // 也检查完整名称
            var fullTypeName = GetFullTypeName(target);
            if (fullTypeName != null && AllowedTypes.Contains(fullTypeName))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// 获取类型的短名称（最后一部分）
        /// </summary>
        private string? GetShortTypeName(Expression expr)
        {
            switch (expr)
            {
                case IdentifierExpression ident:
                    return ident.Name;
                case MemberAccessExpression member:
                    return member.MemberName;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 获取完整的类型名称（如 UnityUse.Editor.PropUtils）
        /// </summary>
        private string? GetFullTypeName(Expression expr)
        {
            switch (expr)
            {
                case IdentifierExpression ident:
                    return ident.Name;
                case MemberAccessExpression member:
                    var parentName = GetFullTypeName(member.Target);
                    if (parentName != null)
                        return $"{parentName}.{member.MemberName}";
                    return member.MemberName;
                default:
                    return null;
            }
        }

        private void CheckNewObject(NewObjectExpression newObj)
        {
            var typeName = newObj.TypeName;

            // 检查类型是否在禁止列表中
            if (ForbiddenTypes.Contains(typeName))
            {
                throw new ScriptSafetyException(newObj.Line, newObj.Column,
                    $"Cannot create instance of type '{typeName}'");
            }

            // 检查参数
            foreach (var arg in newObj.Arguments)
            {
                CheckExpression(arg);
            }
        }

        private void CheckCastTarget(CastExpression castExpr)
        {
            var typeName = castExpr.TypeName;

            // 检查是否尝试转换为禁止的类型
            if (ForbiddenTypes.Contains(typeName))
            {
                throw new ScriptSafetyException(castExpr.Line, castExpr.Column,
                    $"Cannot cast to type '{typeName}'");
            }
        }
    }
}
