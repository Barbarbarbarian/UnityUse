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
                for (int i = fixedCount; i < argCount; i++)
                {
                    tail.SetValue(ReflectionHelper.ConvertValue(args[i], elemType), i - fixedCount);
                }
                args = args.Take(fixedCount).Concat(new object[] { tail }).ToArray();
                argCount = args.Length;
                argTypes = args.Select(a => a?.GetType()).ToArray();
                break; // 打包一次即足：同型 params 候选共享元素类型语义，重复打包只会浪费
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
                    else
                    {
                        candidates.Add(m);
                    }
                }
            }
            else
            {
                candidates = rawCandidates;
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
                    return ProcessGenericMethod(method, typeArgument, usings);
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
                    return ProcessGenericMethod(method, typeArgument, usings);
                }
            }

            // 3. 可转换匹配：参数类型可以转换
            foreach (var method in candidates)
            {
                var parameters = method.GetParameters();
                if (!IsParameterCountCompatible(parameters, argCount)) continue;

                bool convertible = true;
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
                }

                if (convertible)
                {
                    // 转换参数
                    for (int i = 0; i < argCount; i++)
                    {
                        args[i] = ReflectionHelper.ConvertValue(args[i], parameters[i].ParameterType);
                    }

                    ExpandArgsWithDefaults(ref args, parameters, argCount);
                    ResolveStaticMemberReferences(ref args, parameters);
                    return ProcessGenericMethod(method, typeArgument, usings);
                }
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