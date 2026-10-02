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
            if (TryResolveGenericType(typeName, null, out var genericType))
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

                // 嵌套类的 FullName 用 + 分隔（如 NS.Parent+Child），而用户写的是 . 分隔
                // 尝试把最后一个 . 替换为 + 再查
                var lastDot = typeName.LastIndexOf('.');
                if (lastDot > 0)
                {
                    var nestedName = typeName.Substring(0, lastDot) + "+" + typeName.Substring(lastDot + 1);
                    if (_fullNameCache.TryGetValue(nestedName, out var nestedType))
                    {
                        _fullNameCache[typeName] = nestedType;  // 缓存 . 形式加速下次查找
                        return nestedType;
                    }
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
        private static bool TryResolveGenericType(string typeName, List<string> usings, out Type genericType)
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

            // 如果没找到且 using 可用，用 using 命名空间组合重试
            // 注意：baseTypeName 可能含 .（如 GenericDummy.Container，嵌套类），
            // 这种情况下也要尝试 using 组合，因为完整 FullName 含命名空间前缀
            if (baseType == null && usings != null)
            {
                foreach (var ns in usings)
                {
                    baseType = ResolveGenericTypeDefinition($"{ns}.{baseTypeName}", typeArgs.Count);
                    if (baseType != null) break;
                }
            }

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
                    var argType = ResolveType(arg.Trim(), usings);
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

                // 嵌套类的 FullName 用 + 分隔（如 NS.Parent+Child`1），而用户写的是 . 分隔
                // 尝试把最后一个 . 替换为 + 再查
                var lastDot = fullName.LastIndexOf('.');
                if (lastDot > 0)
                {
                    var nestedName = fullName.Substring(0, lastDot) + "+" + fullName.Substring(lastDot + 1);
                    if (_fullNameCache.TryGetValue(nestedName, out var nestedType))
                    {
                        return nestedType;
                    }

                    var nestedByType = Type.GetType(nestedName);
                    if (nestedByType != null) return nestedByType;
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

            // 数组后缀（T[] / T[][]，可与泛型组合 List<int>[]）：剥离后缀解基名再 MakeArrayType。
            // 2026-08 类型保真批次——is/as 类型名与数组/泛型变量声明依赖此路径。
            if (typeName.EndsWith("[]", StringComparison.Ordinal))
            {
                var rank = 0;
                var baseName = typeName;
                while (baseName.EndsWith("[]", StringComparison.Ordinal))
                {
                    baseName = baseName.Substring(0, baseName.Length - 2);
                    rank++;
                }
                var elem = ResolveType(baseName, usings);
                if (elem == null) return null;
                var arrayType = elem;
                for (int i = 0; i < rank; i++) arrayType = arrayType.MakeArrayType();
                return arrayType;
            }

            // 先尝试不带 using 的解析
            var type = ResolveType(typeName);
            if (type != null) return type;

            // 泛型类型：把 using 传入基名与实参一起解析。
            // 覆盖两条断链路径：基名是短名（List<EditorBuildSettingsScene> 中 List 靠核心映射命中），
            // 或基名已全限定但实参是短名（System.Collections.Generic.List<EditorBuildSettingsScene>）。
            if (usings != null && typeName.IndexOf('<') >= 0 &&
                TryResolveGenericType(typeName, usings, out var genericWithUsings))
            {
                _resolvedTypeCache[typeName] = genericWithUsings;
                return genericWithUsings;
            }

            // UCMD 隐式类型别名（允许不加命名空间直接使用）
            if (!typeName.Contains("."))
            {
                var implicitType = ResolveImplicitTypeAlias(typeName);
                if (implicitType != null) return implicitType;
            }

            // 如果不是完全限定名，尝试用 using 命名空间组合
            // 含 . 的嵌套类名（如 GenericDummy.ConcreteBound）也需要 using 前缀
            if (usings != null)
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

            // 对含泛型参数的类型名（如 GenericDummy.Container<string>），
            // 提取尖括号前的 baseName 做 using 组合
            if (usings != null && typeName.Contains("<"))
            {
                var ltIdx = typeName.IndexOf('<');
                var baseName = typeName.Substring(0, ltIdx);
                var genericPart = typeName.Substring(ltIdx); // 含 <...>

                // 嵌套类名含 .（如 GenericDummy.Container），也需要 using 前缀
                foreach (var ns in usings)
                {
                    var fullName = $"{ns}.{baseName}{genericPart}";
                    type = ResolveType(fullName);
                    if (type != null)
                    {
                        _resolvedTypeCache[typeName] = type;
                        return type;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 解析泛型类型引用（如 DBTableBase<NumericData>、List<int>），返回构造后的泛型类型。
        /// baseTypeName 可能含命名空间（如 Sqlite.Base.DBTableBase），typeArgName 可能是 using 短名。
        /// 解析失败时抛 ScriptRuntimeException（不静默返回 null）。
        /// </summary>
        /// <param name="baseTypeName">泛型类型基名（可能含命名空间）</param>
        /// <param name="typeArgName">泛型实参名（短名或全名）</param>
        /// <param name="usings">脚本声明的 using 命名空间列表</param>
        /// <returns>构造后的泛型类型（如 List<string>）</returns>
        /// <exception cref="ScriptRuntimeException">泛型定义或任一实参无法解析时抛出</exception>
        public static Type ResolveGenericType(string baseTypeName, string typeArgName, List<string> usings)
        {
            // 解析泛型类型定义（可能含命名空间）
            Type genericDef = null;

            // 先尝试直接用 ResolveType（处理 using 组合 + 全局兜底）
            genericDef = ResolveType(baseTypeName, usings);
            if (genericDef == null)
                genericDef = ResolveType(baseTypeName);

            // 如果 ResolveType 解析到的是已构造的泛型类型（如 List<string>），取其定义
            if (genericDef != null && genericDef.IsGenericType && !genericDef.IsGenericTypeDefinition)
            {
                genericDef = genericDef.GetGenericTypeDefinition();
            }

            // 如果 ResolveType 没找到泛型定义，用 ResolveGenericTypeDefinition 尝试
            // （它处理 `1 后缀拼接 + 核心类型映射）
            if (genericDef == null || !genericDef.IsGenericTypeDefinition)
            {
                // 计算泛型参数个数（支持多参数，如 Dictionary<TKey,TValue>）
                // typeArgName 里可能有逗号（如 "string, int"）
                int argCount = typeArgName.Split(',').Length;

                // 用 using 命名空间组合出全名再尝试
                // 嵌套类名含 .（如 GenericDummy.Container），也需要 using 前缀
                if (usings != null)
                {
                    foreach (var ns in usings)
                    {
                        var fullBaseName = $"{ns}.{baseTypeName}";
                        genericDef = ResolveGenericTypeDefinition(fullBaseName, argCount);
                        if (genericDef != null && genericDef.IsGenericTypeDefinition)
                            break;
                    }
                }

                // 仍没找到，用原始 baseTypeName 尝试
                if (genericDef == null || !genericDef.IsGenericTypeDefinition)
                {
                    genericDef = ResolveGenericTypeDefinition(baseTypeName, argCount);
                }
            }

            if (genericDef == null || !genericDef.IsGenericTypeDefinition)
            {
                throw new ScriptRuntimeException(
                    $"Cannot resolve generic type definition: '{baseTypeName}<{typeArgName}>'. " +
                    $"Type '{baseTypeName}' not found or is not a generic type definition. " +
                    $"Tip: use findType(\"{baseTypeName}\") to search assemblies, or use the fully qualified name.");
            }

            // 解析泛型实参（可能多个，用逗号分隔）
            var argNames = typeArgName.Split(',');
            var argTypes = new Type[argNames.Length];
            for (int i = 0; i < argNames.Length; i++)
            {
                var argName = argNames[i].Trim();
                // 优先用 usings 版本（支持短名）
                var argType = ResolveType(argName, usings) ?? ResolveType(argName);
                if (argType == null)
                {
                    throw new ScriptRuntimeException(
                        $"Cannot resolve generic type argument: '{argName}' in '{baseTypeName}<{typeArgName}>'. " +
                        $"Type '{argName}' not found in any loaded assembly. " +
                        $"Tip: use findType(\"{argName}\") to search, or add a using directive / use the fully qualified name.");
                }
                argTypes[i] = argType;
            }

            return genericDef.MakeGenericType(argTypes);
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
                "TmpUtils" => ResolveType("UnityUse.Runtime.TmpUtils"),
                _ => null
            };
        }
    }
}