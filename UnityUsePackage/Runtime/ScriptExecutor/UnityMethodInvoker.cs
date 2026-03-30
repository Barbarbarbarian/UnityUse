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
        public static object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument, ExecutionContext context, int line, int column)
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
                    if (args.Length == 0)
                    {
                        throw new ScriptRuntimeException(line, column,
                            "SetActive: 缺少参数。需要传入一个 bool 值，如 SetActive(true) 或 SetActive(false)。");
                    }
                    if (!(args[0] is bool active))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"SetActive: 参数类型错误，期望 bool，实际为 {args[0]?.GetType().Name ?? "null"}。正确用法：SetActive(true) 或 SetActive(false)。");
                    }
                    go.SetActive(active);
                    return null;

                case "AddComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("AddComponent", typeArgument, args));
                    }
                    if (!typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: 类型 '{resolvedType.FullName}' 不是 Component 的子类，无法添加到 GameObject。");
                    }
                    if (context.CheckObjectCreateLimit())
                    {
                        throw new ScriptRuntimeException(line, column, "Object creation limit exceeded");
                    }
#if UNITY_EDITOR
                    // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                    if (!Application.isPlaying)
                    {
                        var addedComp = UnityEditor.Undo.AddComponent(go, resolvedType);
                        if (addedComp == null)
                        {
                            throw new ScriptRuntimeException(line, column,
                                $"AddComponent: 添加组件 '{resolvedType.FullName}' 失败，返回值为 null。可能原因：组件需要其他依赖、或类型是抽象类/接口。");
                        }
                        return addedComp;
                    }
#endif
                    var result = go.AddComponent(resolvedType);
                    if (result == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: 添加组件 '{resolvedType.FullName}' 失败，返回值为 null。可能原因：组件需要其他依赖、或类型是抽象类/接口。");
                    }
                    return result;

                case "GetComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponent", typeArgument, args));
                    }
                    return go.GetComponent(resolvedType);

                case "GetComponents":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponents", typeArgument, args));
                    }
                    return go.GetComponents(resolvedType);

                case "GetComponentInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInChildren", typeArgument, args));
                    }
                    var includeInactive1 = remainingArgs.Length > 0 && remainingArgs[0] is bool b1 && b1;
                    return go.GetComponentInChildren(resolvedType, includeInactive1);

                case "GetComponentsInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInChildren", typeArgument, args));
                    }
                    var includeInactive2 = remainingArgs.Length > 0 && remainingArgs[0] is bool b2 && b2;
                    return go.GetComponentsInChildren(resolvedType, includeInactive2);

                case "GetComponentInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInParent", typeArgument, args));
                    }
                    var includeInactive3 = remainingArgs.Length > 0 && remainingArgs[0] is bool b3 && b3;
                    return go.GetComponentInParent(resolvedType, includeInactive3);

                case "GetComponentsInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInParent", typeArgument, args));
                    }
                    var includeInactive4 = remainingArgs.Length > 0 && remainingArgs[0] is bool b4 && b4;
                    return go.GetComponentsInParent(resolvedType, includeInactive4);

                case "Find":
                    if (args.Length == 0)
                    {
                        throw new ScriptRuntimeException(line, column,
                            "Find: 缺少参数。需要传入一个字符串作为路径，如 Find(\"ChildName\") 或 Find(\"Parent/Child\")。");
                    }
                    if (!(args[0] is string name))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"Find: 参数类型错误，期望 string，实际为 {args[0]?.GetType().Name ?? "null"}。正确用法：Find(\"ChildName\")。");
                    }
                    return go.transform.Find(name)?.gameObject;

                case "SendMessage":
                    if (args.Length == 0)
                    {
                        throw new ScriptRuntimeException(line, column,
                            "SendMessage: 缺少参数。需要传入一个字符串作为消息名称，如 SendMessage(\"OnCustomEvent\")。");
                    }
                    go.SendMessage(args[0]?.ToString(), args.Length > 1 ? args[1] : null);
                    return null;
            }

            // 通用反射
            return ReflectionHelper.InvokeMethod(go, methodName, args, typeArgument, context.Usings);
        }

        /// <summary>
        /// 调用 Component 方法
        /// </summary>
        public static object InvokeComponentMethod(Component comp, string methodName, object[] args, string typeArgument, ExecutionContext context, int line, int column)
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
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponent", typeArgument, args));
                    }
                    return comp.GetComponent(resolvedType);

                case "AddComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("AddComponent", typeArgument, args));
                    }
                    if (!typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: 类型 '{resolvedType.FullName}' 不是 Component 的子类，无法添加到 GameObject。");
                    }
                    if (context.CheckObjectCreateLimit())
                    {
                        throw new ScriptRuntimeException(line, column, "Object creation limit exceeded");
                    }
#if UNITY_EDITOR
                    // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                    if (!Application.isPlaying)
                    {
                        var addedComp = UnityEditor.Undo.AddComponent(comp.gameObject, resolvedType);
                        if (addedComp == null)
                        {
                            throw new ScriptRuntimeException(line, column,
                                $"AddComponent: 添加组件 '{resolvedType.FullName}' 失败，返回值为 null。可能原因：组件需要其他依赖、或类型是抽象类/接口。");
                        }
                        return addedComp;
                    }
#endif
                    var result = comp.gameObject.AddComponent(resolvedType);
                    if (result == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: 添加组件 '{resolvedType.FullName}' 失败，返回值为 null。可能原因：组件需要其他依赖、或类型是抽象类/接口。");
                    }
                    return result;

                case "GetComponents":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponents", typeArgument, args));
                    }
                    return comp.GetComponents(resolvedType);

                case "GetComponentInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInChildren", typeArgument, args));
                    }
                    var includeInactive1 = remainingArgs.Length > 0 && remainingArgs[0] is bool b1 && b1;
                    return comp.GetComponentInChildren(resolvedType, includeInactive1);

                case "GetComponentsInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInChildren", typeArgument, args));
                    }
                    var includeInactive2 = remainingArgs.Length > 0 && remainingArgs[0] is bool b2 && b2;
                    return comp.GetComponentsInChildren(resolvedType, includeInactive2);

                case "GetComponentInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInParent", typeArgument, args));
                    }
                    var includeInactive3 = remainingArgs.Length > 0 && remainingArgs[0] is bool b3 && b3;
                    return comp.GetComponentInParent(resolvedType, includeInactive3);

                case "GetComponentsInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInParent", typeArgument, args));
                    }
                    var includeInactive4 = remainingArgs.Length > 0 && remainingArgs[0] is bool b4 && b4;
                    return comp.GetComponentsInParent(resolvedType, includeInactive4);
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument, context.Usings);
        }

        #region Type Extraction Helpers

        /// <summary>
        /// 构建类型未找到的错误消息
        /// </summary>
        private static string BuildTypeNotFoundErrorMessage(string methodName, string typeArgument, object[] args)
        {
            // 尝试从参数中提取类型名
            string typeName = typeArgument;
            if (string.IsNullOrEmpty(typeName) && args != null && args.Length > 0)
            {
                if (args[0] is string s)
                {
                    typeName = s;
                }
                else if (args[0] is TypeReference typeRef)
                {
                    typeName = typeRef.Type?.Name ?? typeRef.Type?.FullName ?? "unknown";
                }
            }

            if (string.IsNullOrEmpty(typeName))
            {
                return $"{methodName}: 未指定类型参数。请使用泛型语法（如 {methodName}<Rigidbody>()）或字符串参数（如 {methodName}(\"Rigidbody\")）。";
            }

            return $"{methodName}: 无法解析类型 '{typeName}'。请使用类型的完全限定名（如 'My.Namespace.Class'）或泛型语法（如 {methodName}<Rigidbody>()）。";
        }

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
