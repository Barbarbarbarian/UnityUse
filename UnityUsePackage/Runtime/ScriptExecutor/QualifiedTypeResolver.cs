using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 限定类型名解析器 - 将成员访问链解析为类型引用
    /// </summary>
    public static class QualifiedTypeResolver
    {
        /// <summary>
        /// 尝试将成员访问链解析为完全限定类型名
        /// 返回 (解析到的类型, 剩余的成员名)
        /// 例如: UnityEngine.SceneManagement.SceneManager.GetActiveScene -> (SceneManager, "GetActiveScene")
        /// </summary>
        public static (Type type, string remainingMember) TryResolveQualifiedType(
            MemberAccessExpression memberAccess,
            List<string> usings,
            Func<string, bool> isKnownVariable)
        {
            var parts = new List<string>();
            CollectMemberAccessParts(memberAccess, parts);

            if (parts.Count < 2)
            {
                return (null, null);
            }

            // 如果第一个部分是已知的变量或内置变量，这不是类型限定名
            var firstName = parts[0];
            if (isKnownVariable(firstName))
            {
                return (null, null);
            }

            // 尝试从最长路径开始匹配（包括最后一个成员）
            // 然后逐步缩短，直到找到类型
            for (int i = 0; i < parts.Count; i++)
            {
                var typeNameParts = parts.Skip(i).ToList();

                // 尝试完整路径作为类型（用于嵌套类型）
                var fullTypeName = string.Join(".", typeNameParts);
                var resolvedType = ReflectionHelper.ResolveType(fullTypeName, usings);
                if (resolvedType != null)
                {
                    return (resolvedType, null);
                }

                // 尝试去掉最后一个部分作为类型，最后一个部分作为成员
                if (typeNameParts.Count > 1)
                {
                    var typeName = string.Join(".", typeNameParts.Take(typeNameParts.Count - 1));
                    var memberName = typeNameParts[typeNameParts.Count - 1];
                    resolvedType = ReflectionHelper.ResolveType(typeName, usings);
                    if (resolvedType != null)
                    {
                        return (resolvedType, memberName);
                    }
                }
            }

            return (null, null);
        }

        /// <summary>
        /// 递归收集成员访问链的所有部分
        /// </summary>
        public static void CollectMemberAccessParts(MemberAccessExpression memberAccess, List<string> parts)
        {
            // 先处理目标
            if (memberAccess.Target is IdentifierExpression ident)
            {
                parts.Add(ident.Name);
            }
            else if (memberAccess.Target is MemberAccessExpression nestedAccess)
            {
                CollectMemberAccessParts(nestedAccess, parts);
            }
            else
            {
                // 无法解析的目标类型
                parts.Clear();
                return;
            }

            // 添加当前成员名
            parts.Add(memberAccess.MemberName);
        }
    }
}
