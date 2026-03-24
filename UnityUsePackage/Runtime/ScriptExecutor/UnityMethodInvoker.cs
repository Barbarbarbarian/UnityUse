using System;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// Unity 方法调用器 - 处理 GameObject 和 Component 的常用方法
    /// </summary>
    public static class UnityMethodInvoker
    {
        /// <summary>
        /// 支持从参数中提取类型的方法名集合
        /// </summary>
        private static readonly string[] TypeFromParameterMethods = new[]
        {
            "GetComponent", "GetComponents",
            "GetComponentInChildren", "GetComponentsInChildren",
            "GetComponentInParent", "GetComponentsInParent",
            "AddComponent"
        };

        /// <summary>
        /// 调用 GameObject 方法
        /// </summary>
        public static object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument, ExecutionContext context)
        {
            // 尝试从参数中提取类型（支持 LLM 生成的非标准语法）
            Type resolvedType = null;
            object[] remainingArgs = args;

            if (string.IsNullOrEmpty(typeArgument) && IsTypeFromParameterMethod(methodName) && args.Length > 0)
            {
                (resolvedType, remainingArgs) = TryExtractTypeFromArgument(args, context);
            }
            else if (!string.IsNullOrEmpty(typeArgument))
            {
                resolvedType = ReflectionHelper.ResolveType(typeArgument, context.Usings);
            }

            switch (methodName)
            {
                case "SetActive":
                    if (args.Length > 0 && args[0] is bool active)
                    {
                        go.SetActive(active);
                    }
                    return null;

                case "AddComponent":
                    if (resolvedType != null && typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        if (context.CheckObjectCreateLimit())
                        {
                            throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                        }
#if UNITY_EDITOR
                        // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                        if (!Application.isPlaying)
                        {
                            return UnityEditor.Undo.AddComponent(go, resolvedType);
                        }
#endif
                        return go.AddComponent(resolvedType);
                    }
                    return null;

                case "GetComponent":
                    if (resolvedType != null)
                    {
                        return go.GetComponent(resolvedType);
                    }
                    return null;

                case "GetComponents":
                    if (resolvedType != null)
                    {
                        return go.GetComponents(resolvedType);
                    }
                    return null;

                case "GetComponentInChildren":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return go.GetComponentInChildren(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return go.GetComponentsInChildren(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentInParent":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return go.GetComponentInParent(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentsInParent":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return go.GetComponentsInParent(resolvedType, includeInactive);
                    }
                    return null;

                case "Find":
                    if (args.Length > 0 && args[0] is string name)
                    {
                        return go.transform.Find(name)?.gameObject;
                    }
                    return null;

                case "SendMessage":
                    if (args.Length > 0)
                    {
                        go.SendMessage(args[0]?.ToString(), args.Length > 1 ? args[1] : null);
                    }
                    return null;
            }

            // 通用反射
            return ReflectionHelper.InvokeMethod(go, methodName, args, typeArgument);
        }

        /// <summary>
        /// 调用 Component 方法
        /// </summary>
        public static object InvokeComponentMethod(Component comp, string methodName, object[] args, string typeArgument, ExecutionContext context)
        {
            // 尝试从参数中提取类型（支持 LLM 生成的非标准语法）
            Type resolvedType = null;
            object[] remainingArgs = args;

            if (string.IsNullOrEmpty(typeArgument) && IsTypeFromParameterMethod(methodName) && args.Length > 0)
            {
                (resolvedType, remainingArgs) = TryExtractTypeFromArgument(args, context);
            }
            else if (!string.IsNullOrEmpty(typeArgument))
            {
                resolvedType = ReflectionHelper.ResolveType(typeArgument, context.Usings);
            }

            switch (methodName)
            {
                case "GetComponent":
                    if (resolvedType != null)
                    {
                        return comp.GetComponent(resolvedType);
                    }
                    return null;

                case "AddComponent":
                    if (resolvedType != null && typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        if (context.CheckObjectCreateLimit())
                        {
                            throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                        }
#if UNITY_EDITOR
                        // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                        if (!Application.isPlaying)
                        {
                            return UnityEditor.Undo.AddComponent(comp.gameObject, resolvedType);
                        }
#endif
                        return comp.gameObject.AddComponent(resolvedType);
                    }
                    return null;

                case "GetComponents":
                    if (resolvedType != null)
                    {
                        return comp.GetComponents(resolvedType);
                    }
                    return null;

                case "GetComponentInChildren":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return comp.GetComponentInChildren(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return comp.GetComponentsInChildren(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentInParent":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return comp.GetComponentInParent(resolvedType, includeInactive);
                    }
                    return null;

                case "GetComponentsInParent":
                    if (resolvedType != null)
                    {
                        var includeInactive = remainingArgs.Length > 0 && remainingArgs[0] is bool b && b;
                        return comp.GetComponentsInParent(resolvedType, includeInactive);
                    }
                    return null;
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument);
        }

        #region Type Extraction Helpers

        /// <summary>
        /// 检查方法名是否支持从参数中提取类型
        /// </summary>
        private static bool IsTypeFromParameterMethod(string methodName)
        {
            foreach (var name in TypeFromParameterMethods)
            {
                if (name == methodName) return true;
            }
            return false;
        }

        /// <summary>
        /// 尝试从第一个参数中提取类型
        /// <para>
        /// 支持两种 LLM 常见的非标准语法：
        /// 1. GetComponent("My.Namespace.Class") - 字符串作为类型名
        /// 2. GetComponent(My.Namespace.Class) - 类型标识符作为参数
        /// </para>
        /// </summary>
        /// <returns>
        /// Item1: 解析到的类型（如果成功），否则为 null
        /// Item2: 剩余的参数数组（移除类型参数后）
        /// </returns>
        private static (Type type, object[] remainingArgs) TryExtractTypeFromArgument(object[] args, ExecutionContext context)
        {
            if (args == null || args.Length == 0)
            {
                return (null, args);
            }

            var firstArg = args[0];
            Type resolvedType = null;

            // 情况 1: 参数是 TypeReference（类型标识符，如 GetComponent(Rigidbody)）
            if (firstArg is TypeReference typeRef)
            {
                resolvedType = typeRef.Type;
            }
            // 情况 2: 参数是字符串（类型名，如 GetComponent("Rigidbody")）
            else if (firstArg is string typeName)
            {
                resolvedType = ReflectionHelper.ResolveType(typeName, context.Usings);
            }

            if (resolvedType != null)
            {
                // 移除第一个参数（类型参数）
                var remainingArgs = new object[args.Length - 1];
                if (args.Length > 1)
                {
                    Array.Copy(args, 1, remainingArgs, 0, args.Length - 1);
                }
                return (resolvedType, remainingArgs);
            }

            return (null, args);
        }

        #endregion
    }
}
