using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace UnityUse.ScriptExecutor
{
    public static partial class BuiltinFunctions
    {
        /// <summary>
        /// 按优先级顺序查找最佳匹配的方法
        /// </summary>
        private static MethodInfo FindBestMethod(Type type, string methodName, ref object[] args, string typeArgument, List<string> usings = null)
        {
            var argCount = args?.Length ?? 0;
            var argTypes = args?.Select(a =>
            {
                if (a is StaticMemberReference smr)
                {
                    return smr.Type;
                }

                return a?.GetType();
            }).ToArray() ?? Array.Empty<Type>();

            // params 展开尝试：独立于三层策略的纯增量预处理（strategy 3 前的唯一 params 入口）。
            // 规则：1) 恰等全长 + 末参已是目标数组 → 透传防双重打包；2) 实参 >= 固定段 → 散参打包。
            // 打包后的 args 经 strategy 3 的可转换检查仍会被再次验证——打包本身不改变匹配结果，只解锁形态。
            var rawCandidates0 = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(m => m.Name == methodName)
                .ToList();

            // 正常形式优于展开形式（C# 重载规则）：先做泛型推断，若填充后的候选能按
            // 原始实参形态直接匹配（策略 1/2 级别），则不执行 params 打包——否则
            // Join(",", list) 会被 params object[] 抢先包成单元素 ToString（静默错误）。
            var provisional = BuildProvisionalCandidates(rawCandidates0, typeArgument, usings, args, argCount, argTypes);
            bool hasDirectMatch = false;
            foreach (var m in provisional)
            {
                var ps0 = m.GetParameters();
                if (!IsParameterCountCompatible(ps0, argCount)) continue;
                bool assignable0 = true;
                for (int i = 0; i < argCount; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (ps0[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(ps0[i].ParameterType) == null) { assignable0 = false; break; }
                    }
                    else if (!ps0[i].ParameterType.IsAssignableFrom(argTypes[i])) { assignable0 = false; break; }
                }
                if (assignable0) { hasDirectMatch = true; break; }
            }

            if (!hasDirectMatch)
            foreach (var method in rawCandidates0)
            {
                var ps = method.GetParameters();
                if (ps.Length == 0 || ps[ps.Length - 1].GetCustomAttribute<ParamArrayAttribute>() == null) continue;

                var fixedCount = ps.Length - 1;
                if (argCount < fixedCount) continue;

                var paramElem = ps[fixedCount].ParameterType;
                if (argCount == ps.Length && paramElem.IsInstanceOfType(args[fixedCount]))
                    break; // 已是数组透传形态，任何候选都不再触发打包（防双重打包优先）

                var elemType = paramElem.GetElementType();
                var tail = Array.CreateInstance(elemType, argCount - fixedCount);
                var packFailed = false;
                for (int i = fixedCount; i < argCount; i++)
                {
                    try
                    {
                        tail.SetValue(ReflectionHelper.ConvertValue(args[i], elemType), i - fixedCount);
                    }
                    catch
                    {
                        // 元素不可转换（如 List/数组被当标量转 → IConvertible 异常）：放弃本次打包，
                        // 还原实参继续三层策略——正确的重载（如 Join<T>(string, IEnumerable<T>)）
                        // 可能还在后面等着（字符串用例验证暴露的根因 B）
                        packFailed = true;
                        break;
                    }
                }
                if (packFailed) continue; // 尝试下一个 params 候选（元素类型可能不同）

                args = args.Take(fixedCount).Concat(new object[] { tail }).ToArray();
                argCount = args.Length;
                argTypes = args.Select(a => a?.GetType()).ToArray();
                break; // 打包成功一次即足
            }

            // 获取所有同名方法（包括基类的静态方法）
            var rawCandidates = rawCandidates0;

            // 对泛型方法定义，先填充泛型参数再匹配（否则参数类型 T 无法匹配实参类型）
            List<MethodInfo> candidates;
            if (!string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ReflectionHelper.ResolveType(typeArgument, usings);
                candidates = new List<MethodInfo>();
                foreach (var m in rawCandidates)
                {
                    if (m.IsGenericMethodDefinition && genericType != null)
                    {
                        try
                        {
                            candidates.Add(m.MakeGenericMethod(genericType));
                        }
                        catch
                        {
                            // 泛型参数约束不满足，跳过此候选
                        }
                    }
                    else if (!m.IsGenericMethodDefinition)
                    {
                        candidates.Add(m);
                    }
                    // 泛型定义 + 显式类型解析失败：丢弃（开放式定义漏进 Invoke 只会抛模糊异常）
                }
            }
            else
            {
                // 无显式 <T>：有限泛型推断（BuildProvisionalCandidates）——推断成功的闭合
                // 形式替换开放式定义参与下方三层匹配；推断不出则保留原始候选（开放式
                // 泛型形参在赋值检查中通常不可匹配，自然淘汰）。2026-10-14（D18）前这里
                // 一直是 rawCandidates——推断候选只参与了 params 打包预检，从未真正生效。
                candidates = BuildProvisionalCandidates(rawCandidates, null, usings, args, argCount, argTypes);
            }

            // 1. 精确匹配：参数数量和类型都完全匹配
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (!IsParameterCountCompatible(parameters, argCount)) continue;

                bool exactMatch = true;
                for (int i = 0; i < argCount; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType)
                            exactMatch = false;
                    }
                    else if (parameters[i].ParameterType != argTypes[i])
                    {
                        exactMatch = false;
                    }
                }

                if (exactMatch)
                {
                    ExpandArgsWithDefaults(ref args, parameters, argCount);
                    ResolveStaticMemberReferences(ref args, parameters);
                    var resolved = ProcessGenericMethod(method, typeArgument, usings);
                    // 开放式泛型定义无法 Invoke（零参泛型在策略 1 空泛命中、参数化泛型形参
                    // 匹配失败都落不到闭合形态）——视为不匹配，落入报错路径（含泛型指路文案）
                    if (!resolved.IsGenericMethodDefinition) return resolved;
                }
            }

            // 2. 可赋值匹配：参数类型可以赋值
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (!IsParameterCountCompatible(parameters, argCount)) continue;

                bool assignable = true;
                for (int i = 0; i < argCount; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(parameters[i].ParameterType) == null)
                            assignable = false;
                    }
                    else if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i]))
                    {
                        assignable = false;
                    }
                }

                if (assignable)
                {
                    ExpandArgsWithDefaults(ref args, parameters, argCount);
                    ResolveStaticMemberReferences(ref args, parameters);
                    var resolved = ProcessGenericMethod(method, typeArgument, usings);
                    if (!resolved.IsGenericMethodDefinition) return resolved;
                }
            }

            // 3. 可转换匹配：参数类型可以转换。
            // 多个可转换候选时按数值亲和度评分取最优（2026-09 float-literal 批次）：
            // double 实参应优先 double/float 形参，而不是声明在前的 int 形参（截断）。
            MethodInfo bestConvertible = null;
            ParameterInfo[] bestParams = null;
            var bestScore = int.MaxValue;
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (!IsParameterCountCompatible(parameters, argCount)) continue;

                bool convertible = true;
                var score = 0;
                for (int i = 0; i < argCount; i++)
                {
                    if (argTypes[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType &&
                            Nullable.GetUnderlyingType(parameters[i].ParameterType) == null)
                            convertible = false;
                    }
                    else if (!IsConvertibleTo(argTypes[i], parameters[i].ParameterType))
                    {
                        convertible = false;
                    }
                    else if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i]) &&
                             IsNumericType(argTypes[i]) && IsNumericType(parameters[i].ParameterType))
                    {
                        score += ReflectionHelper.NumericConversionPenalty(parameters[i].ParameterType, argTypes[i]);
                    }
                    else
                    {
                        score += 1;
                    }
                }

                if (convertible && score < bestScore)
                {
                    bestScore = score;
                    bestConvertible = method;
                    bestParams = parameters;
                }
            }

            if (bestConvertible != null)
            {
                // 转换参数
                for (int i = 0; i < argCount; i++)
                {
                    args[i] = ReflectionHelper.ConvertValue(args[i], bestParams[i].ParameterType);
                }

                ExpandArgsWithDefaults(ref args, bestParams, argCount);
                ResolveStaticMemberReferences(ref args, bestParams);
                var resolved = ProcessGenericMethod(bestConvertible, typeArgument, usings);
                if (!resolved.IsGenericMethodDefinition) return resolved;
            }

            return null;
        }

        /// <summary>
        /// 处理泛型方法
        /// </summary>
        private static MethodInfo ProcessGenericMethod(MethodInfo method, string typeArgument, List<string> usings = null)
        {
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ReflectionHelper.ResolveType(typeArgument, usings);
                if (genericType != null)
                {
                    return method.MakeGenericMethod(genericType);
                }
            }

            return method;
        }

        /// <summary>
        /// 检查参数数量是否兼容（考虑可选参数）
        /// </summary>
        /// <summary>
        /// 构建候选集：无显式 typeArgument 时做有限泛型推断——对"恰好 1 个泛型参数 T
        /// 且某参数形为 IEnumerable&lt;T&gt;"的泛型定义，从实参运行时类型推断 T。
        /// 动机：string.Join(",", list) 不推断会被 params object[] 抢先打包成单元素 ToString
        /// （静默错误）。推断失败保留未填充候选。不做通用合一（过度设计）。
        /// 2026-10-14（D18）扩展：形参类型恰为 T 本身（PrefabUtility.GetCorrespondingObjectFromSource&lt;T&gt;(T)
        /// 等）同样从实参运行时类型推断——agent 不写显式 &lt;T&gt; 时此前直接"no overload matches"。
        /// </summary>
        private static List<MethodInfo> BuildProvisionalCandidates(List<MethodInfo> raw, string typeArgument, List<string> usings, object[] args, int argCount, Type[] argTypes)
        {
            if (!string.IsNullOrEmpty(typeArgument))
                return raw; // 显式路径由调用方处理（保持原语义）

            var result = new List<MethodInfo>(raw.Count);
            foreach (var m in raw)
            {
                if (m.IsGenericMethodDefinition)
                {
                    var inferred = TryInferSingleGenericArgument(m, args);
                    if (inferred != null)
                    {
                        try { result.Add(m.MakeGenericMethod(inferred)); continue; }
                        catch { /* 约束不满足，保留未填充候选 */ }
                    }
                }
                result.Add(m);
            }
            return result;
        }

        /// <summary>
        /// 有限泛型推断（克制版）：方法恰有 1 个泛型参数 T 时，按序尝试两类形态——
        /// 1) IEnumerable&lt;T&gt; 形参：沿实参接口链推断元素类型（string.Join 场景）；
        /// 2) 形参恰为 T 本身：取实参运行时类型（GetCorrespondingObjectFromSource&lt;T&gt;(T) 场景）。
        /// 推断不出返回 null；约束满足性由 MakeGenericMethod 验证。
        /// </summary>
#nullable enable
        private static Type? TryInferSingleGenericArgument(MethodInfo method, object[] args)
        {
            var genericArgs = method.GetGenericArguments();
            if (genericArgs.Length != 1) return null;
            var t = genericArgs[0];
            var parameters = method.GetParameters();

            for (int i = 0; i < parameters.Length && i < args.Length; i++)
            {
                var pt = parameters[i].ParameterType;
                if (!pt.IsGenericType) continue;
                if (pt.GetGenericTypeDefinition() != typeof(System.Collections.Generic.IEnumerable<>)) continue;

                var argType = args[i]?.GetType();
                if (argType == null) continue;

                // 沿接口链找 IEnumerable<X>
                if (argType.IsGenericType &&
                    argType.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IEnumerable<>))
                    return argType.GetGenericArguments()[0];
                foreach (var itf in argType.GetInterfaces())
                {
                    if (itf.IsGenericType &&
                        itf.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IEnumerable<>))
                        return itf.GetGenericArguments()[0];
                }
                // 数组也实现 IEnumerable<T>（T 为元素类型）
                if (argType.IsArray) return argType.GetElementType();

                _ = t; // T 仅用于约束说明（单参数），实参接口链即答案
            }

            // 形参恰为 T 本身：实参运行时类型即答案（null 实参推不出——保留未填充候选）
            for (int i = 0; i < parameters.Length && i < args.Length; i++)
            {
                if (parameters[i].ParameterType != t) continue;
                var argType = args[i]?.GetType();
                if (argType != null) return argType;
            }
            return null;
        }
#nullable restore

        private static bool IsParameterCountCompatible(ParameterInfo[] parameters, int argCount)
        {
            // 精确匹配
            if (parameters.Length == argCount)
                return true;

            // 提供的参数少于方法参数，检查多余参数是否都有默认值
            if (argCount < parameters.Length)
            {
                for (int i = argCount; i < parameters.Length; i++)
                {
                    if (!parameters[i].HasDefaultValue)
                        return false;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 扩展参数数组，填充默认值
        /// </summary>
        private static void ExpandArgsWithDefaults(ref object[] args, ParameterInfo[] parameters, int argCount)
        {
            if (parameters.Length > argCount)
            {
                var expandedArgs = new object[parameters.Length];
                for (int i = 0; i < argCount; i++)
                {
                    expandedArgs[i] = args[i];
                }

                for (int i = argCount; i < parameters.Length; i++)
                {
                    expandedArgs[i] = parameters[i].DefaultValue;
                }

                args = expandedArgs;
            }
        }

        /// <summary>
        /// 解析参数中的 StaticMemberReference 为实际值
        /// </summary>
        private static void ResolveStaticMemberReferences(ref object[] args, ParameterInfo[] parameters)
        {
            for (int i = 0; i < args.Length && i < parameters.Length; i++)
            {
                if (args[i] is StaticMemberReference smr)
                {
                    // 只要该静态成员（枚举常量/const/静态字段/属性）真实可解析就替换为运行时值。
                    // 解析出的枚举实例天然匹配参数类型；不再要求 smr.Type == 参数类型——
                    // 否则形如 (基类,子类) 或 using 解析得到不同 Type 实例时会漏解析，SMR 漏到 Invoke。
                    if (ReflectionHelper.TryResolveStaticMemberValue(smr, out var resolved))
                    {
                        args[i] = resolved;
                    }
                }
            }
        }

        /// <summary>
        /// 检查类型是否可转换
        /// </summary>
        private static bool IsConvertibleTo(Type sourceType, Type targetType)
        {
            if (targetType.IsAssignableFrom(sourceType))
                return true;

            // 数值类型互转
            if (IsNumericType(sourceType) && IsNumericType(targetType))
                return true;

            // 枚举转换
            if (targetType.IsEnum && (sourceType == typeof(int) || sourceType == typeof(string)))
                return true;

            // 枚举 → 底层数值（2026-09 转换批次，宽松规则）：int 参数的 API 接收枚举值
            if (sourceType.IsEnum && IsNumericType(targetType))
                return true;

            // 用户定义隐式转换（2026-09 转换批次）：LayerMask→int 等 op_Implicit，
            // 定义在源或目标类型上；隐式匹配不认 op_Explicit（那是 cast 语法的权限）
            if (ReflectionHelper.FindConversionOperator(sourceType, targetType, explicitOnly: false) != null)
                return true;

            return false;
        }

        /// <summary>
        /// 检查是否是数值类型
        /// </summary>
        private static bool IsNumericType(Type type)
        {
            return type == typeof(int) || type == typeof(long) || type == typeof(short) ||
                   type == typeof(byte) || type == typeof(float) || type == typeof(double) ||
                   type == typeof(decimal) || type == typeof(uint) || type == typeof(ulong) ||
                   type == typeof(ushort) || type == typeof(sbyte);
        }
    }
}