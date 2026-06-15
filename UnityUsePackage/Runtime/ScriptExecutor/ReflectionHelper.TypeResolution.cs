using System;
using System.Collections.Generic;

namespace UnityUse.ScriptExecutor
{
    public static partial class ReflectionHelper
    {
        /// <summary>
        /// 解析类型名称
        ///
        /// 查找优先级：
        /// 1. 已解析缓存（泛型实例）
        /// 2. 完全限定名（包含 "."）→ 直接从全名缓存获取或尝试 Type.GetType
        /// 3. 核心短名称 → 从 CoreTypeNames 获取完全限定名
        /// 4. 泛型类型 → 解析泛型定义并构造
        /// 5. 非核心短名称 → 返回 null（需要使用 using 或完全限定名）
        /// </summary>
        public static Type ResolveType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // C# 关键字别名映射（int -> Int32 等）
            typeName = MapTypeAlias(typeName);

            // 检查已解析缓存（泛型实例如 List<string> 会缓存到这里）
            if (_resolvedTypeCache.TryGetValue(typeName, out var cachedType))
            {
                return cachedType;
            }

            // 处理泛型类型（优先检查，因为可能包含命名空间）
            // 如 "List<string>" 或 "System.Collections.Generic.List<string>"
            if (TryResolveGenericType(typeName, out var genericType))
            {
                _resolvedTypeCache[typeName] = genericType;
                return genericType;
            }

            // 完全限定名：直接从全名缓存获取
            if (typeName.Contains("."))
            {
                if (_fullNameCache.TryGetValue(typeName, out var fullNameType))
                {
                    return fullNameType;
                }

                // 尝试 Type.GetType（处理带程序集名称的情况）
                var type = Type.GetType(typeName);
                if (type != null)
                {
                    _fullNameCache[typeName] = type;
                    return type;
                }

                return null;
            }

            // 短名称：检查核心类型映射
            if (CoreTypeNames.TryGetFullName(typeName, out var fullName))
            {
                // 从全名缓存或 Type.GetType 获取
                if (_fullNameCache.TryGetValue(fullName, out var coreType))
                {
                    return coreType;
                }

                var type = Type.GetType(fullName);
                if (type != null)
                {
                    _fullNameCache[fullName] = type;
                    return type;
                }
            }

            // 兜底：全局命名空间类型（Namespace == null 的类型，如用户项目里无 namespace 的 QuitButton）
            // 放在 CoreTypeNames 之后，确保核心类型短名优先级，避免与核心类型冲突
            if (_globalTypeCache.TryGetValue(typeName, out var globalType))
            {
                _resolvedTypeCache[typeName] = globalType;
                return globalType;
            }

            // 非核心短名称：返回 null（需要使用 using 或完全限定名）
            return null;
        }

        /// <summary>
        /// 尝试解析泛型类型，如 "List<string>" 或 "Dictionary<string, int>"
        /// </summary>
        private static bool TryResolveGenericType(string typeName, out Type genericType)
        {
            genericType = null;

            // 检查是否是泛型语法：TypeName<Arg1, Arg2, ...>
            var ltIndex = typeName.IndexOf('<');
            var gtIndex = typeName.LastIndexOf('>');
            if (ltIndex < 0 || gtIndex < 0 || gtIndex <= ltIndex)
            {
                return false;
            }

            // 提取基础类型名和类型参数
            var baseTypeName = typeName.Substring(0, ltIndex);
            var typeArgsPart = typeName.Substring(ltIndex + 1, gtIndex - ltIndex - 1);

            // 解析类型参数（支持嵌套泛型）
            var typeArgs = ParseGenericArguments(typeArgsPart);
            if (typeArgs == null || typeArgs.Count == 0)
            {
                return false;
            }

            // 解析基础泛型类型定义（如 List`1）
            // 优先在 System.Collections.Generic 命名空间中查找
            var baseType = ResolveGenericTypeDefinition(baseTypeName, typeArgs.Count);
            if (baseType == null)
            {
                return false;
            }

            // 如果基础类型是泛型定义，构造具体泛型类型
            if (baseType.IsGenericTypeDefinition)
            {
                // 解析所有类型参数
                var resolvedTypeArgs = new List<Type>();
                foreach (var arg in typeArgs)
                {
                    var argType = ResolveType(arg.Trim());
                    if (argType == null)
                    {
                        return false;
                    }

                    resolvedTypeArgs.Add(argType);
                }

                genericType = baseType.MakeGenericType(resolvedTypeArgs.ToArray());
                return true;
            }

            return false;
        }

        /// <summary>
        /// 解析泛型类型定义
        ///
        /// 使用核心短名缓存查找泛型类型定义，确保常用泛型类型（如 List、Dictionary）
        /// 总是解析到正确的命名空间，不受第三方插件类型污染。
        /// </summary>
        private static Type ResolveGenericTypeDefinition(string baseTypeName, int typeArgCount)
        {
            // 如果已经包含命名空间，直接解析
            if (baseTypeName.Contains("."))
            {
                // 检查是否已经包含泛型后缀
                var fullName = baseTypeName.Contains("`")
                    ? baseTypeName
                    : $"{baseTypeName}`{typeArgCount}";

                if (_fullNameCache.TryGetValue(fullName, out var cachedType))
                {
                    return cachedType;
                }

                return Type.GetType(fullName);
            }

            // 检查核心类型映射
            if (CoreTypeNames.TryGetFullName(baseTypeName, out var coreFullName))
            {
                // coreFullName 可能已经包含泛型后缀（如 List`1），也可能不包含
                string genericDefName;
                if (coreFullName.Contains("`"))
                {
                    // 已包含泛型后缀，直接使用
                    genericDefName = coreFullName;
                }
                else
                {
                    // 不包含泛型后缀，添加
                    genericDefName = $"{coreFullName}`{typeArgCount}";
                }

                if (_fullNameCache.TryGetValue(genericDefName, out var cachedType))
                {
                    return cachedType;
                }

                var type = Type.GetType(genericDefName);
                if (type != null && type.IsGenericTypeDefinition)
                {
                    _fullNameCache[genericDefName] = type;
                    return type;
                }
            }

            // 非核心类型：返回 null（需要使用完全限定名）
            return null;
        }

        /// <summary>
        /// 解析泛型参数列表，如 "string, int" 或 "Dictionary<string, int>, List<int>"
        /// </summary>
        private static List<string> ParseGenericArguments(string argsPart)
        {
            var result = new List<string>();
            var depth = 0;
            var start = 0;

            for (int i = 0; i < argsPart.Length; i++)
            {
                var c = argsPart[i];
                if (c == '<')
                {
                    depth++;
                }
                else if (c == '>')
                {
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    var arg = argsPart.Substring(start, i - start).Trim();
                    if (!string.IsNullOrEmpty(arg))
                    {
                        result.Add(arg);
                    }

                    start = i + 1;
                }
            }

            // 添加最后一个参数
            var lastArg = argsPart.Substring(start).Trim();
            if (!string.IsNullOrEmpty(lastArg))
            {
                result.Add(lastArg);
            }

            return result;
        }

        /// <summary>
        /// 解析类型名称（带 using 支持）
        /// </summary>
        public static Type ResolveType(string typeName, List<string> usings)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // 先尝试不带 using 的解析
            var type = ResolveType(typeName);
            if (type != null) return type;

            // UCMD 隐式类型别名（允许不加命名空间直接使用）
            if (!typeName.Contains("."))
            {
                var implicitType = ResolveImplicitTypeAlias(typeName);
                if (implicitType != null) return implicitType;
            }

            // 如果不是完全限定名，尝试用 using 命名空间组合
            if (usings != null && !typeName.Contains("."))
            {
                foreach (var ns in usings)
                {
                    var fullName = $"{ns}.{typeName}";
                    type = ResolveType(fullName);
                    if (type != null)
                    {
                        // 缓存已解析的类型（包括 using 解析的结果）
                        _resolvedTypeCache[typeName] = type;
                        return type;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 解析 UCMD 隐式类型别名（允许不加命名空间直接使用）
        /// </summary>
        private static Type ResolveImplicitTypeAlias(string typeName)
        {
            // 隐式类型别名映射
            return typeName switch
            {
                "PropUtils" => ResolveType("UnityUse.Editor.PropUtils"),
                "DebugUtils" => ResolveType("UnityUse.Runtime.DebugUtils"),
                _ => null
            };
        }
    }
}