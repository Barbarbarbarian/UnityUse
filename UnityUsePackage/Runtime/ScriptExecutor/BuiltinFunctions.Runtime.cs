using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    public static partial class BuiltinFunctions
    {
        private static object InvokeGameObjectStaticMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Find":
                    if (args.Length > 0 && args[0] is string name)
                    {
                        return GameObject.Find(name);
                    }
                    return null;

                case "CreatePrimitive":
                    if (args.Length > 0)
                    {
                        var primitiveType = ConvertToPrimitiveType(args[0]);
                        return GameObject.CreatePrimitive(primitiveType);
                    }
                    return null;

                case "FindGameObjectWithTag":
                    if (args.Length > 0 && args[0] is string tag)
                    {
                        return GameObject.FindGameObjectWithTag(tag);
                    }
                    return null;

                case "FindGameObjectsWithTag":
                    if (args.Length > 0 && args[0] is string tag2)
                    {
                        return GameObject.FindGameObjectsWithTag(tag2);
                    }
                    return null;
            }

            return MethodNotHandled;
        }

        private static object InvokeObjectStaticMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Destroy":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
#if UNITY_EDITOR
                        // 编辑器模式：使用 Undo.DestroyObjectImmediate 以支持撤销
                        if (!Application.isPlaying)
                        {
                            UnityEditor.Undo.DestroyObjectImmediate(obj);
                        }
                        else
#endif
                        {
                            UnityEngine.Object.Destroy(obj);
                        }
                    }
                    return null;

                case "DestroyImmediate":
                    if (args.Length > 0 && args[0] is UnityEngine.Object objImmediate)
                    {
#if UNITY_EDITOR
                        if (!Application.isPlaying)
                        {
                            // 编辑器非播放模式：使用 Undo 版本支持撤销
                            UnityEditor.Undo.DestroyObjectImmediate(objImmediate);
                        }
                        else
#endif
                        {
                            // 运行时：使用标准 DestroyImmediate
                            UnityEngine.Object.DestroyImmediate(objImmediate);
                        }
                    }
                    return null;

                case "Instantiate":
                    if (args.Length > 0 && args[0] is UnityEngine.Object original)
                    {
                        return UnityEngine.Object.Instantiate(original);
                    }
                    return null;

                case "FindObjectsOfType":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type == null)
                            throw new ScriptRuntimeException($"Type not found: {typeArgument}. Try adding 'using <namespace>;' or use the fully qualified type name.");

                        // 使用 GetMethods 并筛选带 bool 参数的版本，避免 "Ambiguous match found"
                        var method = typeof(UnityEngine.Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .FirstOrDefault(m => m.Name == "FindObjectsOfType" && m.IsGenericMethodDefinition &&
                                                 m.GetParameters().Length == 1 &&
                                                 m.GetParameters()[0].ParameterType == typeof(bool));
                        if (method != null)
                        {
                            var genericMethod = method.MakeGenericMethod(type);
                            return genericMethod.Invoke(null, new object[] { false });
                        }
                    }
                    return null;

                case "FindObjectOfType":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type == null)
                            throw new ScriptRuntimeException($"Type not found: {typeArgument}. Try adding 'using <namespace>;' or use the fully qualified type name.");

                        // 使用 GetMethods 并筛选带 bool 参数的版本，避免 "Ambiguous match found"
                        var method = typeof(UnityEngine.Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .FirstOrDefault(m => m.Name == "FindObjectOfType" && m.IsGenericMethodDefinition &&
                                                 m.GetParameters().Length == 1 &&
                                                 m.GetParameters()[0].ParameterType == typeof(bool));
                        if (method != null)
                        {
                            var genericMethod = method.MakeGenericMethod(type);
                            return genericMethod.Invoke(null, new object[] { false });
                        }
                    }
                    return null;
            }

            return MethodNotHandled;
        }

        private static PrimitiveType ConvertToPrimitiveType(object value)
        {
            if (value is PrimitiveType pt) return pt;
            if (value is int intVal) return (PrimitiveType)intVal;
            if (value is string strVal && Enum.TryParse<PrimitiveType>(strVal, out var result))
            {
                return result;
            }
            return PrimitiveType.Cube;
        }

       
    }
}