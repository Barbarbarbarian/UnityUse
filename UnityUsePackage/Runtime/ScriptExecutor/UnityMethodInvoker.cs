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
        /// 调用 GameObject 方法
        /// </summary>
        public static object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument, ExecutionContext context)
        {
            switch (methodName)
            {
                case "SetActive":
                    if (args.Length > 0 && args[0] is bool active)
                    {
                        go.SetActive(active);
                    }
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(Component).IsAssignableFrom(type))
                        {
                            if (context.CheckObjectCreateLimit())
                            {
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                            }
#if UNITY_EDITOR
                            // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                            if (!Application.isPlaying)
                            {
                                return UnityEditor.Undo.AddComponent(go, type);
                            }
#endif
                            return go.AddComponent(type);
                        }
                    }
                    return null;

                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return go.GetComponent(type);
                        }
                    }
                    return null;

                case "GetComponents":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return go.GetComponents(type);
                        }
                    }
                    return null;

                case "GetComponentInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentsInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentInParent(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return go.GetComponentsInParent(type, includeInactive);
                        }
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
            switch (methodName)
            {
                case "GetComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return comp.GetComponent(type);
                        }
                    }
                    return null;

                case "AddComponent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null && typeof(Component).IsAssignableFrom(type))
                        {
                            if (context.CheckObjectCreateLimit())
                            {
                                throw new ScriptRuntimeException(0, 0, "Object creation limit exceeded");
                            }
#if UNITY_EDITOR
                            // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                            if (!Application.isPlaying)
                            {
                                return UnityEditor.Undo.AddComponent(comp.gameObject, type);
                            }
#endif
                            return comp.gameObject.AddComponent(type);
                        }
                    }
                    return null;

                case "GetComponents":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            return comp.GetComponents(type);
                        }
                    }
                    return null;

                case "GetComponentInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInChildren":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentsInChildren(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentInParent(type, includeInactive);
                        }
                    }
                    return null;

                case "GetComponentsInParent":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
                            var includeInactive = args.Length > 0 && args[0] is bool b && b;
                            return comp.GetComponentsInParent(type, includeInactive);
                        }
                    }
                    return null;
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument);
        }
    }
}
