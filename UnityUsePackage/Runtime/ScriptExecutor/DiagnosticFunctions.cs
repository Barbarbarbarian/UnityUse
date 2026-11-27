using System;
using System.Collections.Generic;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 诊断内置函数 - 为脚本提供类型探索能力，用于排查类型解析问题。
    /// <para>
    /// 这些函数封装了反射操作，作为内置白名单函数不触发 SafetyChecker。
    /// 设计目标：把"诊断场景"与"操作场景"分开 —— 用户禁止反射主要针对操作，
    /// 但诊断场景（确认类型是否存在、获取全名）需要这些能力。
    /// </para>
    /// <para>
    /// 所有函数返回字符串/字符串列表，不返回 System.Type 对象，避免序列化风险。
    /// </para>
    /// </summary>
    internal static class DiagnosticFunctions
    {
        /// <summary>
        /// ListTypesInAssembly 的结果上限，防止输出过大触发 RESPONSE_TOO_LARGE
        /// </summary>
        private const int MaxTypeResults = 100;

        /// <summary>
        /// 按短名或全名在所有已加载的程序集中查找类型。
        /// <para>匹配优先级：完全限定名精确匹配 > 短名（Name）精确匹配（first-match-wins）</para>
        /// <para>不做参数解析，供 DiagnosticFunctions 自身和 UnityMethodInvoker 等错误消息构建复用。</para>
        /// </summary>
        /// <param name="typeName">类型短名或完全限定名</param>
        /// <returns>匹配到的 Type，未找到返回 null</returns>
        internal static Type FindTypeInAssemblies(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // 索引查询（2026-11-17 run3d ISSUE-4.2：线性全扫 miss 实测 494ms，agent 循环
            // 反复查不存在的名字时累积成"超时"表象）。语义与原单遍扫描等价：全名精确优先，
            // 短名 first-match（索引 List 保程序集扫描序）。懒触发 Preload 见封装内
            return ReflectionHelper.TryFindIndexed(typeName, out var match) ? match : null;
        }

        /// <summary>
        /// 按短名或全名跨全部已加载程序集查找类型，返回 System.Type 本体
        /// （2026-11-17 breaking：此前返回 FullName 字符串——主用例"喂 Type 参数的
        /// API 重载"不可组合，实测基准 ATP run3e 中 agent 被迫绕行）。
        /// <para>
        /// 匹配优先级：完全限定名精确匹配 > 短名（Name）精确匹配
        /// </para>
        /// <para>
        /// 与 getType 的分工：getType 是主用（先走沙箱一致的 ResolveType——感知
        /// using 指令与内置短名映射——再落到本查找兜底）；findType 只做跨程序集
        /// 宽松查找，是"域里有没有这个类型"的诊断工具（canResolveType 的姊妹）。
        /// 两者现在都返回 System.Type，选错名字的代价归零。
        /// </para>
        /// </summary>
        /// <returns>类型的 System.Type 实例，未找到返回 null（Type 的 ToString 即全名）</returns>
        public static object FindType(object[] args)
        {
            if (args == null || args.Length == 0)
            {
                throw new ScriptRuntimeException("findType requires a string argument: findType(\"TypeName\")");
            }

            if (!(args[0] is string name) || string.IsNullOrEmpty(name))
            {
                throw new ScriptRuntimeException(
                    $"findType: argument type error, expected string, got {args[0]?.GetType().Name ?? "null"}. Usage: findType(\"TypeName\")");
            }

            return FindTypeInAssemblies(name);
        }

        /// <summary>
        /// 按名字解析类型，返回真实的 System.Type 实例（2026-09 LLM-feedback 批次）。
        /// <para>查找顺序：ReflectionHelper.ResolveType（与沙箱实际解析一致，感知 using 指令
        /// 与内置短名映射）> FindTypeInAssemblies（跨全部已加载程序集按短名/全名兜底）。
        /// 未找到返回 null。</para>
        /// <para>与 findType 的分工（2026-11-17 起两者都返回 System.Type）：getType 是主用——
        /// 先走沙箱一致的 ResolveType（感知 using 与内置短名映射）再跨程序集兜底，结果可直接
        /// .GetProperty(...) / .GetField(...)——与 2026-09 "反射读已放行" 的能力分界一致
        /// （读 OK，写/任意 Invoke 仍由守卫拦截）；findType 只做跨程序集宽松查找（诊断用）。</para>
        /// </summary>
        public static object GetType(object[] args, ExecutionContext context)
        {
            if (args == null || args.Length == 0)
            {
                throw new ScriptRuntimeException("getType requires a string argument: getType(\"TypeName\")");
            }

            if (!(args[0] is string name) || string.IsNullOrEmpty(name))
            {
                throw new ScriptRuntimeException(
                    $"getType: argument type error, expected string, got {args[0]?.GetType().Name ?? "null"}. Usage: getType(\"TypeName\")");
            }

            return ReflectionHelper.ResolveType(name, context.Usings)
                ?? (object)FindTypeInAssemblies(name);
        }

        /// <summary>
        /// 检查沙箱能否解析此类型名。
        /// 直接调用 ReflectionHelper.ResolveType，与实际类型解析逻辑一致。
        /// </summary>
        /// <returns>true 表示可解析，false 表示不可解析</returns>
        public static object CanResolveType(object[] args, ExecutionContext context)
        {
            if (args == null || args.Length == 0)
            {
                throw new ScriptRuntimeException("CanResolveType requires a string argument: CanResolveType(\"TypeName\")");
            }

            if (!(args[0] is string name) || string.IsNullOrEmpty(name))
            {
                throw new ScriptRuntimeException(
                    $"CanResolveType: wrong argument type, expected string, got {args[0]?.GetType().Name ?? "null"}. Correct usage: CanResolveType(\"TypeName\").");
            }

            var type = ReflectionHelper.ResolveType(name, context.Usings);
            return type != null;
        }

        /// <summary>
        /// 诊断列表的结果预算：返回值里每个序列都受 MaxReturnedSequenceLength 约束（NU-100 后续裁决），
        /// 内置函数的默认产物必须能原样 return——否则 `return listTypesInAssembly("X")` 在默认设置下
        /// 就会报超限。给截断标记留一行；上限为 1 时预算为 0（只返回标记）。
        /// </summary>
        private static int ListBudget(ExecutionContext context) =>
            Math.Max(0, Math.Min(MaxTypeResults, context.MaxReturnedSequenceLength - 1));

        /// <summary>
        /// 列出所有已加载的程序集名称。
        /// </summary>
        /// <param name="args">args[0]: 可选，匹配模式（string，支持 * 通配，如 "Unity*"、"*Mcp*"）</param>
        /// <param name="context">执行上下文（读取返回值序列上限）</param>
        /// <returns>程序集名称列表（List&lt;string&gt;）；超出预算时截断并以一行标记收尾</returns>
        public static object ListAssemblies(object[] args, ExecutionContext context)
        {
            string pattern = null;
            if (args != null && args.Length > 0 && args[0] is string p && !string.IsNullOrEmpty(p))
            {
                pattern = p;
            }

            var matching = new List<string>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var name = assembly.GetName().Name;
                    if (pattern != null && !MatchesPattern(name, pattern)) continue;
                    matching.Add(name);
                }
                catch
                {
                    // 忽略无法访问的程序集
                }
            }

            var budget = ListBudget(context);
            if (matching.Count <= budget) return matching;

            // 已加载程序集动辄上百：截断后必须指路过滤——否则被截掉的名字再也拿不到
            var result = matching.GetRange(0, budget);
            result.Add("... (" + (matching.Count - budget) + " more assemblies not shown — hit the returned-sequence " +
                       "limit; filter with a pattern, e.g. listAssemblies(\"Unity*\") or listAssemblies(\"*Mcp*\"))");
            return result;
        }

        /// <summary>
        /// 列出指定程序集中匹配模式的所有类型（完全限定名）。
        /// </summary>
        /// <param name="args">
        /// args[0]: 程序集名称（string，如 "Assembly-CSharp"）
        /// args[1]: 可选，匹配模式（string，支持 * 通配，如 "Cast*"、"*Button"、"Module.*"）
        /// </param>
        /// <returns>匹配类型的完全限定名列表（List&lt;string&gt;），结果数不超过 ListBudget（默认 99），截断时末行是标记</returns>
        public static object ListTypesInAssembly(object[] args, ExecutionContext context)
        {
            if (args == null || args.Length == 0)
            {
                throw new ScriptRuntimeException(
                    "ListTypesInAssembly requires at least an assembly name: ListTypesInAssembly(\"Assembly-CSharp\")");
            }

            if (!(args[0] is string asmName) || string.IsNullOrEmpty(asmName))
            {
                throw new ScriptRuntimeException(
                    $"ListTypesInAssembly: wrong first argument type, expected string (assembly name), got {args[0]?.GetType().Name ?? "null"}.");
            }

            string pattern = null;
            if (args.Length > 1 && args[1] is string p && !string.IsNullOrEmpty(p))
            {
                pattern = p;
            }

            var result = new List<string>();
            var maxResults = ListBudget(context);
            var limitMarker = $"... (hit the {maxResults} result limit, use a more precise pattern to filter)";

            // 按名称查找目标程序集
            System.Reflection.Assembly targetAssembly = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (assembly.GetName().Name == asmName)
                    {
                        targetAssembly = assembly;
                        break;
                    }
                }
                catch
                {
                    // 忽略无法访问的程序集
                }
            }

            if (targetAssembly == null)
            {
                throw new ScriptRuntimeException(
                    $"ListTypesInAssembly: assembly '{asmName}' not found. Use ListAssemblies() to list available assemblies.");
            }

            try
            {
                foreach (var type in targetAssembly.GetTypes())
                {
                    if (type.FullName == null) continue;

                    // 应用模式过滤
                    if (pattern != null && !MatchesPattern(type.FullName, pattern) && !MatchesPattern(type.Name, pattern))
                    {
                        continue;
                    }

                    // 预算用完且还有匹配：以标记收尾（恰好填满预算时不加——没有东西被截掉）
                    if (result.Count >= maxResults)
                    {
                        result.Add(limitMarker);
                        break;
                    }
                    result.Add(type.FullName);
                }
            }
            catch (Exception ex) when (ex is System.Reflection.ReflectionTypeLoadException)
            {
                // 部分类型加载失败时，从异常中抢救可用的类型
                var rtlEx = ex as System.Reflection.ReflectionTypeLoadException;
                var types = rtlEx?.Types;
                if (types != null)
                {
                    foreach (var type in types)
                    {
                        if (type == null || type.FullName == null) continue;

                        if (pattern != null && !MatchesPattern(type.FullName, pattern) && !MatchesPattern(type.Name, pattern))
                        {
                            continue;
                        }

                        if (result.Count >= maxResults)
                        {
                            result.Add(limitMarker);
                            break;
                        }
                        result.Add(type.FullName);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 简单通配匹配：支持 * 匹配任意字符序列。
        /// 如 "Cast*" 匹配 "CastScreenButton"、"*Button" 匹配 "CastScreenButton"。
        /// </summary>
        private static bool MatchesPattern(string text, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return true;

            // 将 pattern 转换为等价的简单匹配逻辑
            // 仅支持 * 通配，首尾 * 各代表"前缀/后缀任意"
            if (pattern.StartsWith("*") && pattern.EndsWith("*") && pattern.Length > 1)
            {
                return text.IndexOf(pattern.Substring(1, pattern.Length - 2), StringComparison.Ordinal) >= 0;
            }
            if (pattern.StartsWith("*"))
            {
                return text.EndsWith(pattern.Substring(1), StringComparison.Ordinal);
            }
            if (pattern.EndsWith("*"))
            {
                return text.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.Ordinal);
            }
            return text == pattern;
        }
    }
}
