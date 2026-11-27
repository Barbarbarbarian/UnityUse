using System;
using System.Collections.Generic;
using System.Linq;

namespace UnityUse.ScriptExecutor
{
    internal static partial class ReflectionHelper
    {
        /// <summary>
        /// 解析类型名称
        ///
        /// 查找优先级（2026-10-14 核心短名表移除后的纯 using 口径）：
        /// 1. 已解析缓存（泛型实例）
        /// 2. 完全限定名（包含 "."）→ 直接从全名缓存获取或尝试 Type.GetType
        /// 3. 泛型类型 → 解析泛型定义并构造
        /// 4. 非短名命中：返回 null（由带 using 的重载做 using 组合 + 后缀兜底）
        /// </summary>
        public static Type ResolveType(string typeName)
        {
            return ResolveType(typeName, allowSuffixFallback: true);
        }

        /// <summary>
        /// 带"唯一后缀兜底"开关的核心实现。usings 版本（ResolveType(string, List&lt;string&gt;)）解析裸短名时
        /// 先用 false 走完 using 组合，再自己做兜底——保证 using 指令的优先级高于全局后缀命中。
        /// </summary>
        private static Type ResolveType(string typeName, bool allowSuffixFallback)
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

            // 短名称：全局命名空间类型（Namespace == null 的类型，如用户项目里无 namespace 的 QuitButton）。
            // 置于 using 组合之前——与 C# 规则一致：全局命名空间类型在正常查找即命中，
            // using 指令只在查找失败时被咨询（用户全局 List 类压过 System.Collections.Generic.List）
            if (_globalTypeCache.TryGetValue(typeName, out var globalType))
            {
                _resolvedTypeCache[typeName] = globalType;
                return globalType;
            }

            // 唯一后缀兜底（2026-10 asmdef 互操作批次）：裸短名在全名缓存中恰有一个
            // FullName 以 ".短名"/"+短名" 结尾的类型时直接解析——LLM 常写裸短名，
            // 此前必须 using 或完全限定名。多个命中（命名空间歧义）不解析，
            // 由错误路径列出全部候选（BuildShortNameResolutionHint）
            if (allowSuffixFallback && TryResolveShortNameByUniqueSuffix(typeName, out var suffixType))
            {
                _resolvedTypeCache[typeName] = suffixType;
                return suffixType;
            }

            // 非短名命中：返回 null（需要使用 using 或完全限定名）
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

            // 裸短名（无命名空间）：无核心映射可查，返回 null——
            // 由调用侧的 using 组合（{ns}.{base}`N）或唯一后缀兜底接手
            return null;
        }

        /// <summary>
        /// 解析泛型参数列表，如 "string, int" 或 "Dictionary<string, int>, List<int>"
        /// </summary>
        /// <summary>
        /// 泛型实参列表解析，如 "string, int" 或 "Dictionary<string, int>, List<int>"——
        /// 整串即实参区，委托顶层逗号切分。
        /// </summary>
        private static List<string> ParseGenericArguments(string argsPart)
            => SplitAtTopLevelCommas(argsPart, 0, argsPart.Length);

        /// <summary>
        /// 按"括号深度 0 的逗号"切分 [start, end) 区间，段 Trim 后跳过空段。
        /// 反射绑定（本类）与 UnityMethodInvoker 的类型名拆分曾各写一份同算法扫描器，
        /// 本方法是唯一实现。泛型语法嵌套 &lt; &gt; 内的逗号不切。
        /// </summary>
        internal static List<string> SplitAtTopLevelCommas(string s, int start, int end)
        {
            var result = new List<string>();
            var depth = 0;
            var segStart = start;

            for (int i = start; i < end; i++)
            {
                var c = s[i];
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
                    var arg = s.Substring(segStart, i - segStart).Trim();
                    if (!string.IsNullOrEmpty(arg))
                    {
                        result.Add(arg);
                    }

                    segStart = i + 1;
                }
            }

            // 添加最后一个参数
            var lastArg = s.Substring(segStart, end - segStart).Trim();
            if (!string.IsNullOrEmpty(lastArg))
            {
                result.Add(lastArg);
            }

            return result;
        }

        /// <summary>
        /// 显式类型实参表（"string, int" 形态）里第一个解析不了的名字；实参为空或全部可解析返回 null。
        /// 调用失败路径用它把"类型实参写错了"从"重载不匹配"里拆出来（NU-98 残留）：T 填不上时
        /// 泛型候选在匹配阶段就被跳过，剩余的 "no overload matches" 只会把人引向参数类型。
        /// </summary>
        internal static string FirstUnresolvedTypeArgument(string typeArgument, List<string> usings)
        {
            if (string.IsNullOrEmpty(typeArgument)) return null;
            foreach (var part in SplitAtTopLevelCommas(typeArgument, 0, typeArgument.Length))
            {
                if (ResolveType(part, usings) == null) return part;
            }
            return null;
        }

        /// <summary>
        /// 解析类型名称（带 using 支持）
        /// </summary>
        public static Type ResolveType(string typeName, List<string> usings)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // using 依赖结果的指纹缓存（using 组合/后缀兜底的命中，键含 usings 指纹）
            string usingsFingerprint = null;

            // 关键字别名映射（int→Int32 等）必须在 usings 组合之前做：
            // 此前只在内层无 using 解析里映射，外层 usings 循环拿原始 "int" 拼
            // "System.int" 必然 miss——旧核心短名表（"Int32"→System.Int32）恰好
            // 兜住了这个洞，删表后暴露（MapTypeAlias 幂等，内层再映射一次无害）
            typeName = MapTypeAlias(typeName);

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

            // 先尝试不带 using 的解析（短名暂不走唯一后缀兜底——using 组合的优先级必须更高）
            var type = ResolveType(typeName, allowSuffixFallback: false);
            if (type != null) return type;

            // using 依赖的指纹缓存命中（在无 using 快路径之后、组合尝试之前）
            usingsFingerprint = usings != null ? string.Join("|", usings) : "";
            lock (_cacheLock)
            {
                if (_usingsResolvedCache.TryGetValue((typeName, usingsFingerprint), out var cachedUsings))
                    return cachedUsings;
            }

            // 泛型类型：把 using 传入基名与实参一起解析。
            // 覆盖两条断链路径：基名是短名（List<EditorBuildSettingsScene> 中 List 靠核心映射命中），
            // 或基名已全限定但实参是短名（System.Collections.Generic.List<EditorBuildSettingsScene>）。
            if (usings != null && typeName.IndexOf('<') >= 0 &&
                TryResolveGenericType(typeName, usings, out var genericWithUsings))
            {
                CacheUsingsResolved(typeName, usingsFingerprint, genericWithUsings);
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
                        CacheUsingsResolved(typeName, usingsFingerprint, type);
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
                        CacheUsingsResolved(typeName, usingsFingerprint, type);
                        return type;
                    }
                }
            }

            // using 组合全部失败后，最后做唯一后缀兜底（与无 using 版本的收尾一致）
            if (TryResolveShortNameByUniqueSuffix(typeName, out var suffixType))
            {
                CacheUsingsResolved(typeName, usingsFingerprint, suffixType);
                return suffixType;
            }

            return null;
        }

        /// <summary>using 依赖解析结果的指纹缓存写入（见 _usingsResolvedCache 声明处注释）。</summary>
        private static void CacheUsingsResolved(string typeName, string usingsFingerprint, Type type)
        {
            lock (_cacheLock)
            {
                _usingsResolvedCache[(typeName, usingsFingerprint)] = type;
            }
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

        // ==================== 短名唯一后缀兜底与失败路径诊断（2026-10 asmdef 互操作批次） ====================
        //
        // 背景：asmdef 不能引用预定义程序集（Assembly-CSharp 系），Unity 会静默丢弃该引用，
        // 随后产生孤立的 CS0246。三层检测的运行时侧：短名解析更宽容（唯一后缀命中即解析），
        // 失败路径的报错升级（歧义候选全列 + 预定义程序集场景给出 asmdef 修复步骤）。

        /// <summary>
        /// 唯一后缀兜底：裸短名在全名缓存中恰有一个 FullName 以 ".短名"/"+短名" 结尾的类型时解析之。
        /// 多个命中（命名空间歧义）不解析——交给错误路径列出全部候选，避免静默选错。
        /// 含负缓存（扫描过且无唯一命中的短名），失败路径不会反复线性扫描十万级缓存。
        /// </summary>
        private static bool TryResolveShortNameByUniqueSuffix(string shortName, out Type type)
        {
            type = null;
            if (string.IsNullOrEmpty(shortName) ||
                shortName.IndexOf('.') >= 0 || shortName.IndexOf('<') >= 0)
            {
                return false;
            }
            if (_suffixNoUniqueMatchCache.Contains(shortName))
            {
                return false;
            }

            var dotSuffix = "." + shortName;
            var plusSuffix = "+" + shortName; // 嵌套类型（NS.Parent+Child）的边界
            foreach (var kv in _fullNameCache)
            {
                if (!kv.Key.EndsWith(dotSuffix, StringComparison.Ordinal) &&
                    !kv.Key.EndsWith(plusSuffix, StringComparison.Ordinal))
                {
                    continue;
                }
                if (type != null)
                {
                    // 第二个命中 → 歧义，不解析
                    _suffixNoUniqueMatchCache.Add(shortName);
                    return false;
                }
                type = kv.Value;
            }

            if (type == null)
            {
                _suffixNoUniqueMatchCache.Add(shortName);
                return false;
            }
            return true;
        }

        /// <summary>
        /// 诊断用：短名的全部歧义候选（解析失败路径的报错文案构建）。
        /// 索引查询（2026-11-17 与 FindTypeInAssemblies 同批）。语义锁定（ShortNameSuffix
        /// 测试实证）：与 findType 的 first-match 不同，这里匹配的是 FullName "后缀"——
        /// 裸全局类型（FullName == Name，无分隔符）不算候选；消费端按 FullName != Name 过滤。
        /// </summary>
        internal static IReadOnlyList<Type> FindTypesByShortName(string shortName)
        {
            var result = new List<Type>();
            if (string.IsNullOrEmpty(shortName) ||
                shortName.IndexOf('.') >= 0 || shortName.IndexOf('<') >= 0)
            {
                return result;
            }

            if (!_isPreloaded) PreloadAllTypes();
            if (!_shortNameIndex.TryGetValue(shortName, out var list))
                return result;
            result.AddRange(list.Where(t => !string.IsNullOrEmpty(t.FullName) && t.FullName != t.Name));
            return result;
        }

        /// <summary>
        /// 短名索引的原始视图：Name == shortName 的全部类型（含裸全局类型与嵌套类型，不按 FullName 过滤）。
        /// findType / getType 的歧义守卫用（NU-43）——"这个名字在域里对应几个类型"必须与 first-match
        /// 的取值面一致，否则裸全局类型与同名带命名空间类型并存时守卫看不见歧义。
        /// </summary>
        internal static IReadOnlyList<Type> FindAllTypesByShortName(string shortName)
        {
            if (string.IsNullOrEmpty(shortName)) return Array.Empty<Type>();
            if (!_isPreloaded) PreloadAllTypes();
            return _shortNameIndex.TryGetValue(shortName, out var list) ? (IReadOnlyList<Type>)list : Array.Empty<Type>();
        }

        /// <summary>
        /// 是否为 Unity 预定义程序集（Assembly-CSharp 系）。
        /// asmdef 不能引用它们（引用被 Unity 静默丢弃），这是孤立 CS0246 的常见根源。
        /// </summary>
        internal static bool IsPredefinedScriptAssemblyName(string assemblyName)
        {
            return string.Equals(assemblyName, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
                || string.Equals(assemblyName, "Assembly-CSharp-Editor", StringComparison.OrdinalIgnoreCase)
                || string.Equals(assemblyName, "Assembly-CSharp-firstpass", StringComparison.OrdinalIgnoreCase)
                || string.Equals(assemblyName, "Assembly-CSharp-firstpass-editor", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>类型是否位于 Unity 预定义程序集（Assembly-CSharp 系）。</summary>
        internal static bool IsPredefinedScriptAssembly(Type type)
        {
            if (type == null) return false;
            try
            {
                return IsPredefinedScriptAssemblyName(type.Assembly.GetName().Name);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>取类型的程序集简单名（失败返回 "?"）。</summary>
        internal static string AssemblyNameOf(Type type)
        {
            try
            {
                return type.Assembly.GetName().Name;
            }
            catch
            {
                return "?";
            }
        }

        /// <summary>
        /// "类型存在于预定义程序集"场景的共享说明（2026-10 asmdef 互操作批次）：
        /// UCMD 脚本层不受影响（可用全限定名访问），但用户 asmdef 代码无法引用预定义程序集——
        /// 这正是孤立 CS0246 的来源。文案遵循 现象 → 原因 → 修复步骤 风格。
        /// </summary>
        internal static string BuildPredefinedAssemblyNote(string typeName, string fullName, string assemblyName)
        {
            var asClause = !string.IsNullOrEmpty(fullName) && fullName != typeName ? $" (as '{fullName}')" : "";
            return
                $"  Note: type '{typeName}' exists in predefined assembly '{assemblyName}'{asClause}.\n" +
                $"  UCMD scripts can access it via the fully qualified name, but your asmdef-defined C# code cannot reference\n" +
                $"  predefined assemblies (Unity limitation: the reference is silently dropped, which later surfaces as CS0246 'type not found').\n" +
                $"  Fix: give that code its own asmdef and reference it, or keep the invoking logic in UCMD.";
        }

        /// <summary>
        /// ResolveType 失败路径的共享诊断：裸短名对应已加载类型却解析失败时
        /// （短名歧义 / 类型在预定义程序集 / 类型在命名空间内），返回带修复步骤的诊断文本；
        /// 无有效信息返回 null，调用方保留原有报错。
        /// UnityMethodInvoker.BuildTypeNotFoundErrorMessage 与标识符解析失败路径共用。
        /// </summary>
        internal static string BuildShortNameResolutionHint(string shortName)
        {
            if (string.IsNullOrEmpty(shortName) ||
                shortName.IndexOf('.') >= 0 || shortName.IndexOf('<') >= 0)
            {
                return null;
            }

            var candidates = FindTypesByShortName(shortName);

            // 短名歧义：列出全部候选。FindTypeInAssemblies 只返回 first-match，
            // 歧义时把单一答案写进报错会误导
            if (candidates.Count > 1)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append($"short name '{shortName}' is ambiguous: {candidates.Count} loaded types share it:");
                var shown = 0;
                foreach (var candidate in candidates)
                {
                    if (shown++ >= 5)
                    {
                        sb.Append($"\n  ... and {candidates.Count - 5} more");
                        break;
                    }
                    sb.Append($"\n  - {candidate.FullName} ({AssemblyNameOf(candidate)})");
                }

                // 同全名的不同类型（NU-65，run3k-MCP S1）：UnityEditor.SearchService.Scene 在
                // UnityEditor 与 UnityEditor.CoreModule 各有真实定义——全限定名无法区分，
                // 候选对 agent 不可区分。明示这一点并给出路（using 取命名空间内唯一候选，
                // 或经 getType 的程序集限定名拿特定那一个）
                var indistinguishable = candidates
                    .GroupBy(c => c.FullName)
                    .Where(g => g.Count() > 1)
                    .ToList();
                if (indistinguishable.Count > 0)
                {
                    sb.Append($"\n  Note: some candidates share a fully-qualified name and differ only by assembly — " +
                              "a fully-qualified name alone cannot pick between them; a 'using' directive resolves " +
                              "the name within its namespace, or use getType(\"Full.Name, AssemblyName\") for a specific one.");
                }

                // using 指路（2026-10-14 核心短名表移除）：候选全部同命名空间时直接给
                // using 建议；多命名空间时给示例 using（UnityEngine.* 优先——Button 的
                // UI/UIElements 双候选，脚本场景九成要的是前者）+ 全限定名兜底
                var namespaces = candidates
                    .Select(c => c.Namespace ?? "(global)")
                    .Distinct()
                    .ToList();
                if (namespaces.Count == 1)
                {
                    sb.Append($"\n  Fix: add 'using {namespaces[0]};' (all candidates live in this namespace), " +
                              "or use the fully qualified name of the intended type.");
                }
                else
                {
                    var exampleNs = namespaces.FirstOrDefault(n => n.StartsWith("UnityEngine.", StringComparison.Ordinal))
                                    ?? namespaces[0];
                    sb.Append($"\n  Fix: add a using directive for the intended namespace (e.g. 'using {exampleNs};'), " +
                              "or use the fully qualified name of the intended type.");
                }

                // 序列化字段直写指路（2026-11-17 run3e ISSUE-6）：歧义发生在给序列化枚举
                // 字段赋值时（FontStyle 双候选实战），PropUtils 绕开类型解析是最短路径——
                // using 建议对 UCMD 脚本头部的注入并非总是顺手。
                // 条件化（NU-65）：仅当候选含枚举类型时附加——这条指路只对"枚举值写进
                // 序列化字段"成立；Scene/Image 这类类型歧义（变量声明、GetComponent）每条
                // 报错都白带三行无关的 PropUtils 提示（run3k 实测噪声）
                if (candidates.Any(c => c.IsEnum))
                {
                    sb.Append("\n  UCMD alternative: when the ambiguity only blocks a serialized-field assignment " +
                              "(e.g. fontStyle), PropUtils.SetProperty(obj, \"m_fontStyle\", value) writes the " +
                              "serialized field directly — no type resolution involved.");
                }

                // IO 白名单指路（2026-10-13）：System.IO 不默认导入（防遮蔽用户项目的
                // Path/File 类），但候选里的 System.IO.File/Directory/Path 对脚本开放
                // （只读白名单 + 工程根沙箱）——明示全限定可用，省一轮试错
                var ioCandidates = candidates
                    .Select(c => c.FullName)
                    .Where(f => f == "System.IO.File" || f == "System.IO.Directory" || f == "System.IO.Path")
                    .ToList();
                if (ioCandidates.Count > 0)
                {
                    // 示例随首个候选走（D8①：Directory/Path 歧义此前硬编码 File 示例，复制粘贴残留）
                    var example = ioCandidates[0] switch
                    {
                        "System.IO.Directory" => "System.IO.Directory.Exists(path)",
                        "System.IO.Path" => "System.IO.Path.Combine(dir, name)",
                        _ => "System.IO.File.ReadAllText(path)"
                    };
                    sb.Append($"\n  Note: {string.Join(", ", ioCandidates)} is available to scripts fully qualified " +
                              $"(read-only whitelist, project-root sandbox) — e.g. {example}.");
                }

                var predefined = candidates.FirstOrDefault(IsPredefinedScriptAssembly);
                if (predefined != null)
                {
                    sb.Append('\n').Append(
                        BuildPredefinedAssemblyNote(shortName, predefined.FullName, AssemblyNameOf(predefined)));
                }
                return sb.ToString();
            }

            // 唯一或零候选：用 FindTypeInAssemblies 兜底探测（覆盖全名缓存构建之后才加载的程序集）
            var type = candidates.Count == 1 ? candidates[0] : DiagnosticFunctions.FindTypeInAssemblies(shortName);
            if (type == null)
            {
                return null; // 真正不存在的类型名——不制造噪音
            }

            if (IsPredefinedScriptAssembly(type))
            {
                return BuildPredefinedAssemblyNote(shortName, type.FullName, AssemblyNameOf(type));
            }

            if (type.FullName != null && type.FullName.Contains("."))
            {
                var lastDot = type.FullName.LastIndexOf('.');
                var ns = lastDot >= 0 ? type.FullName.Substring(0, lastDot) : "(global)";
                return $"type '{shortName}' exists as '{type.FullName}' but cannot be resolved by short name.\n" +
                       $"  Fix: use '{type.FullName}' directly, or add 'using {ns}' at the top of your script.";
            }

            return null;
        }
    }
}