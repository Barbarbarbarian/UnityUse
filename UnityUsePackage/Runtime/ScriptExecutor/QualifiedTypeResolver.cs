using System;
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 限定类型名解析器 - 将成员访问链解析为类型引用
    /// </summary>
    internal static class QualifiedTypeResolver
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

            // 左向消费（2026-10-23 修复）：从根开始逐段尝试"命名空间/类型名延伸"。
            // 一旦某段无法延伸、但它是当前已解析类型的成员、且其后还有更多段——链已经
            // 离开类型名空间进入值空间（如 UnityEngine.SystemInfo.deviceUniqueIdentifier.Length
            // 的 Length 段），立即让位给求值器的逐段实例成员求值。此前这里的右侧收缩扫描
            // 会把裸短名段（Length）经唯一后缀兜底解析成类型（UnityEngine.UIElements.Length），
            // 遮蔽了前段产出值的实例成员（string.Length）——类型撞名不得压过存在的成员。
            var prefix = firstName;
            Type consumed = ReflectionHelper.ResolveType(prefix, usings); // 根本身是类型（如 Vector3.zero）
            bool fullyConsumed = consumed != null;
            for (int k = 1; k < parts.Count; k++)
            {
                var candidate = prefix + "." + parts[k];
                var extended = ReflectionHelper.ResolveType(candidate, usings);
                if (extended != null)
                {
                    consumed = extended;
                    prefix = candidate;
                    continue;
                }

                // 无法延伸为类型：根/前缀从未成为类型 → 交老扫描兜底（命名空间根链
                // 如 UnityEngine.SceneManagement.SceneManager.GetActiveScene 由它处理）
                if (consumed == null) break;
                fullyConsumed = false;

                // 单段成员余量：既有行为——静态属性/字段/枚举成员直读，或产出
                // StaticMemberReference 供方法调用（SceneManager.GetActiveScene 形态）
                if (k == parts.Count - 1)
                    return (consumed, parts[k]);

                // 成员段后还有段：值空间延续，求值器接手（本修复的核心分叉）
                if (HasStaticMember(consumed, parts[k]))
                    return (null, null);

                break; // 未知段（既非类型延伸也非成员）：保守回退老扫描，保持既有宽限行为
            }

            // 整条链都是类型名（含从可解析根的完整延伸）
            if (fullyConsumed)
                return (consumed, null);

            // 兜底扫描（2026-10-23 起：仅在左向消费未定案时到达）：从最长路径开始匹配
            // （包括最后一个成员），然后逐步缩短，直到找到类型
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
        /// 名称级静态成员探测（属性/字段/方法/枚举常量皆可）：左向消费在此只判
        /// "该段是否类型的能力面成员"，真正取值/绑定留给求值器。异常按"存在"处理——
        /// AmbiguousMatch 意味着确有同名成员，让位求值器是安全方向。
        /// </summary>
        private static bool HasStaticMember(Type type, string name)
        {
            try
            {
                return type.GetMember(name,
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.FlattenHierarchy).Length > 0;
            }
            catch (System.Reflection.AmbiguousMatchException)
            {
                return true;
            }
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
