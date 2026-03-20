using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 内置函数和变量注册
    /// </summary>
    public static class BuiltinFunctions
    {
        /// <summary>
        /// 标记对象，用于区分"方法未处理"和"方法返回 null"
        /// </summary>
        private static readonly object MethodNotHandled = new object();
        /// <summary>
        /// 注册所有预定义变量
        /// </summary>
        public static void RegisterVariables(ExecutionContext context)
        {
#if UNITY_EDITOR
            // 编辑器模式：获取当前选中物体
            var selectedObject = UnityEditor.Selection.activeGameObject;
            context.BuiltinVariables["Selection"] = new SelectionWrapper();
#else
            // 运行时模式：无选中物体
            GameObject selectedObject = null;
#endif

            // 预定义变量
            context.BuiltinVariables["transform"] = selectedObject?.transform;
            context.BuiltinVariables["gameObject"] = selectedObject;
            context.BuiltinVariables["Time"] = new TimeWrapper();
            context.BuiltinVariables["Debug"] = new DebugWrapper(context);
            context.BuiltinVariables["Input"] = new InputWrapper();
            context.BuiltinVariables["Physics"] = new PhysicsWrapper();

            // 常用静态值
            context.BuiltinVariables["Vector3"] = new Vector3Wrapper();
            context.BuiltinVariables["Vector2"] = new Vector2Wrapper();
            context.BuiltinVariables["Quaternion"] = new QuaternionWrapper();
            context.BuiltinVariables["Color"] = new ColorWrapper();

            // Unity 类型枚举
            context.BuiltinVariables["PrimitiveType"] = new PrimitiveTypeWrapper();
        }

        /// <summary>
        /// 调用全局方法
        /// </summary>
        public static object InvokeGlobalMethod(ExecutionContext context, string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "print":
                case "log":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add(args[0]?.ToString() ?? "null");
                    }
                    return null;

                case "warn":
                case "logWarning":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add($"[Warning] {args[0]}");
                    }
                    return null;

                case "error":
                case "logError":
                    if (args.Length > 0)
                    {
                        context.Result.output.Add($"[Error] {args[0]}");
                    }
                    return null;

                case "dump":
                    return DumpVariables(context);
            }

            return null;
        }

        /// <summary>
        /// 输出当前所有变量的值
        /// </summary>
        private static object DumpVariables(ExecutionContext context)
        {
            var output = new System.Text.StringBuilder();
            output.AppendLine("=== Variables ===");

            // 输出用户变量
            if (context.Variables.Count > 0)
            {
                foreach (var kvp in context.Variables)
                {
                    var valueStr = FormatValue(kvp.Value);
                    output.AppendLine($"  {kvp.Key} = {valueStr}");
                }
            }
            else
            {
                output.AppendLine("  (no user variables)");
            }

            output.AppendLine("");
            output.AppendLine("=== Built-in Variables ===");

            // 输出内置变量
            if (context.BuiltinVariables.Count > 0)
            {
                foreach (var kvp in context.BuiltinVariables)
                {
                    var valueStr = FormatValue(kvp.Value);
                    output.AppendLine($"  {kvp.Key} = {valueStr}");
                }
            }

            context.Result.output.Add(output.ToString().TrimEnd());
            return null;
        }

        /// <summary>
        /// 格式化变量值用于显示
        /// </summary>
        private static string FormatValue(object value)
        {
            if (value == null) return "null";

            var type = value.GetType();

            // Unity 类型特殊处理
            if (value is Vector3 v3)
                return $"Vector3({v3.x:F2}, {v3.y:F2}, {v3.z:F2})";
            if (value is Vector2 v2)
                return $"Vector2({v2.x:F2}, {v2.y:F2})";
            if (value is Quaternion q)
                return $"Quaternion({q.x:F2}, {q.y:F2}, {q.z:F2}, {q.w:F2})";
            if (value is Color c)
                return $"Color({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})";
            if (value is GameObject go)
                return $"GameObject(\"{go.name}\")";
            if (value is Component comp)
                return $"{comp.GetType().Name}(\"{comp.gameObject.name}\")";
            if (value is UnityEngine.Object obj)
                return $"{obj.GetType().Name}(\"{obj.name}\")";

            // 数组
            if (value is IList list)
            {
                var items = new List<string>();
                int count = Math.Min(list.Count, 5);
                for (int i = 0; i < count; i++)
                {
                    items.Add(FormatValue(list[i]));
                }
                var suffix = list.Count > 5 ? ", ..." : "";
                return $"[{string.Join(", ", items)}{suffix}] ({list.Count} items)";
            }

            // 字符串
            if (value is string s)
                return $"\"{s}\"";

            // 数值
            if (value is float f)
                return f.ToString("F2");
            if (value is double d)
                return d.ToString("F2");

            // 其他类型
            return value.ToString();
        }

        /// <summary>
        /// 处理静态类型方法调用（如 GameObject.Find）
        /// </summary>
        public static object InvokeStaticMethod(string typeName, string methodName, object[] args, string typeArgument)
        {
            var type = ReflectionHelper.ResolveType(typeName);
            if (type == null)
            {
                throw new ScriptRuntimeException($"Type not found: {typeName}");
            }

            // 特殊处理常用 Unity API（优化路径）
            object result;
            switch (typeName)
            {
                case "GameObject":
                    result = InvokeGameObjectStaticMethod(methodName, args, typeArgument);
                    break;

                case "Object":
                case "UnityEngine.Object":
                    result = InvokeObjectStaticMethod(methodName, args, typeArgument);
                    break;

#if UNITY_EDITOR
                case "AssetDatabase":
                    result = InvokeAssetDatabaseMethod(methodName, args, typeArgument);
                    break;

                case "PrefabUtility":
                    result = InvokePrefabUtilityMethod(methodName, args, typeArgument);
                    break;

                case "EditorApplication":
                    result = InvokeEditorApplicationMethod(methodName, args);
                    break;

                case "EditorUtility":
                    result = InvokeEditorUtilityMethod(methodName, args);
                    break;

                case "Selection":
                    result = InvokeSelectionMethod(methodName, args);
                    break;
#endif
                default:
                    result = MethodNotHandled;
                    break;
            }

            // 特殊处理成功则直接返回
            if (result != MethodNotHandled)
            {
                return result;
            }

            // 通用反射调用（作为 fallback）
            var method = FindBestMethod(type, methodName, ref args, typeArgument);
            if (method == null)
            {
                var argCount = args?.Length ?? 0;
                throw new ScriptRuntimeException($"Method not found: {typeName}.{methodName}({argCount} args)");
            }

            return method.Invoke(null, args);
        }

        /// <summary>
        /// 按优先级顺序查找最佳匹配的方法
        /// </summary>
        private static MethodInfo FindBestMethod(Type type, string methodName, ref object[] args, string typeArgument)
        {
            var argCount = args?.Length ?? 0;
            var argTypes = args?.Select(a => {
	            if (a is StaticMemberReference smr) {
		            return smr.Type;
	            }
	            return a?.GetType();
            }).ToArray() ?? Array.Empty<Type>();

            // 获取所有同名方法（包括基类的静态方法）
            var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(m => m.Name == methodName)
                .ToList();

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
                    return ProcessGenericMethod(method, typeArgument);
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
                    return ProcessGenericMethod(method, typeArgument);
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
                    return ProcessGenericMethod(method, typeArgument);
                }
            }

            return null;
        }

        /// <summary>
        /// 处理泛型方法
        /// </summary>
        private static MethodInfo ProcessGenericMethod(MethodInfo method, string typeArgument)
        {
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ReflectionHelper.ResolveType(typeArgument);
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
                    var targetType = parameters[i].ParameterType;
                    // 如果 StaticMemberReference 的类型与目标类型匹配（如枚举）
                    if (smr.Type == targetType || (targetType.IsEnum && smr.Type == targetType))
                    {
                        // 获取静态字段或属性的值
                        var field = targetType.GetField(smr.MemberName, BindingFlags.Public | BindingFlags.Static);
                        if (field != null)
                        {
                            args[i] = field.GetValue(null);
                            continue;
                        }
                        var prop = targetType.GetProperty(smr.MemberName, BindingFlags.Public | BindingFlags.Static);
                        if (prop != null)
                        {
                            args[i] = prop.GetValue(null);
                        }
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
                        if (type != null)
                        {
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
                    }
                    return null;

                case "FindObjectOfType":
                    if (!string.IsNullOrEmpty(typeArgument))
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument);
                        if (type != null)
                        {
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

#if UNITY_EDITOR
        /// <summary>
        /// 处理 AssetDatabase 静态方法
        /// </summary>
        private static object InvokeAssetDatabaseMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "Refresh":
                    if (args.Length == 0)
                    {
                        UnityEditor.AssetDatabase.Refresh();
                        return null;
                    }
                    if (args.Length == 1 && args[0] is int importAssetOptions)
                    {
                        UnityEditor.AssetDatabase.Refresh((UnityEditor.ImportAssetOptions)importAssetOptions);
                        return null;
                    }
                    return null;

                case "LoadAssetAtPath":
                    if (args.Length >= 1 && args[0] is string path)
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument) ?? typeof(UnityEngine.Object);
                        return UnityEditor.AssetDatabase.LoadAssetAtPath(path, type);
                    }
                    return null;

                case "LoadMainAssetAtPath":
                    if (args.Length > 0 && args[0] is string mainPath)
                    {
                        return UnityEditor.AssetDatabase.LoadMainAssetAtPath(mainPath);
                    }
                    return null;

                case "LoadAllAssetsAtPath":
                    if (args.Length > 0 && args[0] is string allPath)
                    {
                        return UnityEditor.AssetDatabase.LoadAllAssetsAtPath(allPath);
                    }
                    return null;

                case "CreateAsset":
                    if (args.Length >= 2 && args[0] is UnityEngine.Object asset && args[1] is string assetPath)
                    {
                        UnityEditor.AssetDatabase.CreateAsset(asset, assetPath);
                        return null;
                    }
                    return null;

                case "DeleteAsset":
                    if (args.Length > 0 && args[0] is string deletePath)
                    {
                        return UnityEditor.AssetDatabase.DeleteAsset(deletePath);
                    }
                    return false;

                case "AssetPathToGUID":
                    if (args.Length > 0 && args[0] is string guidPath)
                    {
                        return UnityEditor.AssetDatabase.AssetPathToGUID(guidPath);
                    }
                    return null;

                case "GUIDToAssetPath":
                    if (args.Length > 0 && args[0] is string guid)
                    {
                        return UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                    }
                    return null;

                case "GetAssetPath":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
                        return UnityEditor.AssetDatabase.GetAssetPath(obj);
                    }
                    return null;

                case "FindAssets":
                    if (args.Length >= 1 && args[0] is string filter)
                    {
                        if (args.Length >= 2 && args[1] is string[] searchFolders)
                        {
                            return UnityEditor.AssetDatabase.FindAssets(filter, searchFolders);
                        }
                        return UnityEditor.AssetDatabase.FindAssets(filter);
                    }
                    return null;

                case "SaveAssets":
                    UnityEditor.AssetDatabase.SaveAssets();
                    return null;

                case "ImportAsset":
                    if (args.Length >= 1 && args[0] is string importPath)
                    {
                        var options = args.Length >= 2 && args[1] is int opt
                            ? (UnityEditor.ImportAssetOptions)opt
                            : UnityEditor.ImportAssetOptions.Default;
                        UnityEditor.AssetDatabase.ImportAsset(importPath, options);
                    }
                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 PrefabUtility 静态方法
        /// </summary>
        private static object InvokePrefabUtilityMethod(string methodName, object[] args, string typeArgument)
        {
            switch (methodName)
            {
                case "InstantiatePrefab":
                    if (args.Length >= 1 && args[0] is UnityEngine.Object prefab)
                    {
                        return UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
                    }
                    return null;

                case "SaveAsPrefabAsset":
                    if (args.Length >= 1 && args[0] is GameObject saveGo && args[1] is string savePath)
                    {
                        return UnityEditor.PrefabUtility.SaveAsPrefabAsset(saveGo, savePath);
                    }
                    return null;

                case "SavePrefabAsset":
                    if (args.Length > 0 && args[0] is GameObject assetGo)
                    {
                        return UnityEditor.PrefabUtility.SavePrefabAsset(assetGo);
                    }
                    return null;

                case "ApplyPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject instanceGo)
                    {
                        UnityEditor.PrefabUtility.ApplyPrefabInstance(
                            instanceGo, UnityEditor.InteractionMode.UserAction);
                    }
                    return null;

                case "RevertPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject revertGo)
                    {
                        UnityEditor.PrefabUtility.RevertPrefabInstance(
                            revertGo, UnityEditor.InteractionMode.UserAction);
                    }
                    return null;

                case "GetPrefabAssetType":
                    if (args.Length > 0 && args[0] is UnityEngine.Object obj)
                    {
                        return UnityEditor.PrefabUtility.GetPrefabAssetType(obj).ToString();
                    }
                    return null;

                case "GetPrefabInstanceStatus":
                    if (args.Length > 0 && args[0] is UnityEngine.Object statusObj)
                    {
                        return UnityEditor.PrefabUtility.GetPrefabInstanceStatus(statusObj).ToString();
                    }
                    return null;

                case "GetCorrespondingObjectFromSource":
                    if (args.Length > 0)
                    {
                        var type = ReflectionHelper.ResolveType(typeArgument) ?? typeof(UnityEngine.Object);
                        var method = typeof(UnityEditor.PrefabUtility)
                            .GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .FirstOrDefault(m => m.Name == methodName && m.IsGenericMethodDefinition);
                        if (method != null)
                        {
                            return method.MakeGenericMethod(type).Invoke(null, args);
                        }
                    }
                    return null;

                case "GetOutermostPrefabInstanceRoot":
                    if (args.Length > 0 && args[0] is GameObject rootGo)
                    {
                        return UnityEditor.PrefabUtility.GetOutermostPrefabInstanceRoot(rootGo);
                    }
                    return null;

                case "IsPartOfPrefabInstance":
                    if (args.Length > 0 && args[0] is GameObject checkGo)
                    {
                        return UnityEditor.PrefabUtility.IsPartOfPrefabInstance(checkGo);
                    }
                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 EditorApplication 静态方法
        /// </summary>
        private static object InvokeEditorApplicationMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "LockReloadAssemblies":
                    UnityEditor.EditorApplication.LockReloadAssemblies();
                    return null;

                case "UnlockReloadAssemblies":
                    UnityEditor.EditorApplication.UnlockReloadAssemblies();
                    return null;

                case "QueuePlayerLoopUpdate":
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    return null;

                case "Beep":
                    UnityEditor.EditorApplication.Beep();
                    return null;

                case "Exit":
                    if (args.Length > 0 && args[0] is int exitCode)
                    {
                        UnityEditor.EditorApplication.Exit(exitCode);
                    }
                    return null;

                case "isPlaying":
                    return UnityEditor.EditorApplication.isPlaying;

                case "isPaused":
                    return UnityEditor.EditorApplication.isPaused;

                case "timeSinceStartup":
                    return UnityEditor.EditorApplication.timeSinceStartup;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 EditorUtility 静态方法
        /// </summary>
        private static object InvokeEditorUtilityMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "SetDirty":
                    if (args.Length > 0 && args[0] is UnityEngine.Object dirtyObj)
                    {
                        UnityEditor.EditorUtility.SetDirty(dirtyObj);
                    }
                    return null;

                case "IsDirty":
                    if (args.Length > 0 && args[0] is int instanceId)
                    {
                        return UnityEditor.EditorUtility.IsDirty(instanceId);
                    }
                    return false;

                case "SaveFilePanel":
                    if (args.Length >= 3 && args[0] is string title && args[1] is string directory &&
                        args[2] is string defaultName && args[3] is string extension)
                    {
                        return UnityEditor.EditorUtility.SaveFilePanel(title, directory, defaultName, extension);
                    }
                    return null;

                case "OpenFilePanel":
                    if (args.Length >= 3 && args[0] is string openTitle && args[1] is string openDirectory &&
                        args[2] is string openExtension)
                    {
                        return UnityEditor.EditorUtility.OpenFilePanel(openTitle, openDirectory, openExtension);
                    }
                    return null;

                case "OpenFolderPanel":
                    if (args.Length >= 2 && args[0] is string folderTitle && args[1] is string folderDirectory)
                    {
                        return UnityEditor.EditorUtility.OpenFolderPanel(folderTitle, folderDirectory, "");
                    }
                    return null;

                case "DisplayDialog":
                    if (args.Length >= 3 && args[0] is string dialogTitle && args[1] is string message &&
                        args[2] is string ok)
                    {
                        string cancel = args.Length >= 4 ? args[3] as string : "";
                        return UnityEditor.EditorUtility.DisplayDialog(dialogTitle, message, ok, cancel);
                    }
                    return false;

                case "FocusProjectWindow":
                    UnityEditor.EditorUtility.FocusProjectWindow();
                    return null;

                case "SetSelectedRenderState":
                    if (args.Length >= 2 && args[0] is Renderer renderer)
                    {
                        var renderState = args[1] is int stateInt
                            ? (UnityEditor.EditorSelectedRenderState)stateInt
                            : UnityEditor.EditorSelectedRenderState.Wireframe;
                        UnityEditor.EditorUtility.SetSelectedRenderState(renderer, renderState);
                    }
                    return null;
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理 Selection 静态方法
        /// </summary>
        private static object InvokeSelectionMethod(string methodName, object[] args)
        {
            switch (methodName)
            {
                case "get_activeGameObject":
                    return UnityEditor.Selection.activeGameObject;

                case "set_activeGameObject":
                    if (args.Length > 0)
                    {
                        UnityEditor.Selection.activeGameObject = args[0] as GameObject;
                    }
                    return null;

                case "get_activeObject":
                    return UnityEditor.Selection.activeObject;

                case "get_gameObjects":
                    return UnityEditor.Selection.gameObjects;

                case "get_objects":
                    return UnityEditor.Selection.objects;

                case "get_activeTransform":
                    return UnityEditor.Selection.activeTransform;

                case "get_selectionChanged":
                    // 返回事件，但不允许直接设置
                    return null;
            }

            return MethodNotHandled;
        }
#endif
    }

    #region Wrapper Classes

#if UNITY_EDITOR
    /// <summary>
    /// Selection 包装器（仅编辑器模式）
    /// </summary>
    public class SelectionWrapper
    {
        public GameObject activeGameObject => UnityEditor.Selection.activeGameObject;
        public GameObject[] gameObjects => UnityEditor.Selection.gameObjects;
        public UnityEngine.Object activeObject => UnityEditor.Selection.activeObject;

        public void SetActive(GameObject go)
        {
            UnityEditor.Selection.activeGameObject = go;
        }
    }
#endif

    /// <summary>
    /// Time 包装器
    /// </summary>
    public class TimeWrapper
    {
        public float time => UnityEngine.Time.time;
        public float deltaTime => UnityEngine.Time.deltaTime;
        public float fixedDeltaTime => UnityEngine.Time.fixedDeltaTime;
        public int frameCount => UnityEngine.Time.frameCount;
        public float timeScale
        {
            get => UnityEngine.Time.timeScale;
            set => UnityEngine.Time.timeScale = value;
        }
    }

    /// <summary>
    /// Debug 包装器
    /// </summary>
    public class DebugWrapper
    {
        private readonly ExecutionContext _context;

        public DebugWrapper(ExecutionContext context)
        {
            _context = context;
        }

        public void Log(object message)
        {
            _context.Result.output.Add(message?.ToString() ?? "null");
            UnityEngine.Debug.Log(message);
        }

        public void LogWarning(object message)
        {
            _context.Result.output.Add($"[Warning] {message}");
            UnityEngine.Debug.LogWarning(message);
        }

        public void LogError(object message)
        {
            _context.Result.output.Add($"[Error] {message}");
            UnityEngine.Debug.LogError(message);
        }
    }

    /// <summary>
    /// Input 包装器（只读）
    /// </summary>
    public class InputWrapper
    {
        public Vector3 mousePosition => UnityEngine.Input.mousePosition;
        public bool anyKey => UnityEngine.Input.anyKey;
        public bool anyKeyDown => UnityEngine.Input.anyKeyDown;

        public bool GetKey(string name) => UnityEngine.Input.GetKey(name);
        public bool GetKeyDown(string name) => UnityEngine.Input.GetKeyDown(name);
        public bool GetKeyUp(string name) => UnityEngine.Input.GetKeyUp(name);
        public bool GetMouseButton(int button) => UnityEngine.Input.GetMouseButton(button);
    }

    /// <summary>
    /// Physics 包装器
    /// </summary>
    public class PhysicsWrapper
    {
        public float gravity
        {
            get => UnityEngine.Physics.gravity.y;
            set => UnityEngine.Physics.gravity = new Vector3(0, value, 0);
        }

        // 常用方法可以在这里添加
    }

    /// <summary>
    /// Vector3 包装器（提供静态属性）
    /// </summary>
    public class Vector3Wrapper
    {
        public Vector3 zero => Vector3.zero;
        public Vector3 one => Vector3.one;
        public Vector3 up => Vector3.up;
        public Vector3 down => Vector3.down;
        public Vector3 left => Vector3.left;
        public Vector3 right => Vector3.right;
        public Vector3 forward => Vector3.forward;
        public Vector3 back => Vector3.back;

        public float Distance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);
        public Vector3 Lerp(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, t);
        public Vector3 Normalize(Vector3 v) => Vector3.Normalize(v);
    }

    /// <summary>
    /// Vector2 包装器
    /// </summary>
    public class Vector2Wrapper
    {
        public Vector2 zero => Vector2.zero;
        public Vector2 one => Vector2.one;
        public Vector2 up => Vector2.up;
        public Vector2 down => Vector2.down;
        public Vector2 left => Vector2.left;
        public Vector2 right => Vector2.right;

        public float Distance(Vector2 a, Vector2 b) => Vector2.Distance(a, b);
    }

    /// <summary>
    /// Quaternion 包装器
    /// </summary>
    public class QuaternionWrapper
    {
        public Quaternion identity => Quaternion.identity;

        public Quaternion Euler(float x, float y, float z) => Quaternion.Euler(x, y, z);
        public Quaternion Euler(Vector3 euler) => Quaternion.Euler(euler);
        public Quaternion LookRotation(Vector3 forward) => Quaternion.LookRotation(forward);
        public Quaternion LookRotation(Vector3 forward, Vector3 up) => Quaternion.LookRotation(forward, up);
        public Quaternion Slerp(Quaternion a, Quaternion b, float t) => Quaternion.Slerp(a, b, t);
    }

    /// <summary>
    /// Color 包装器
    /// </summary>
    public class ColorWrapper
    {
        public Color white => Color.white;
        public Color black => Color.black;
        public Color red => Color.red;
        public Color green => Color.green;
        public Color blue => Color.blue;
        public Color yellow => Color.yellow;
        public Color cyan => Color.cyan;
        public Color magenta => Color.magenta;
        public Color gray => Color.gray;
        public Color clear => Color.clear;
    }

    /// <summary>
    /// PrimitiveType 包装器
    /// </summary>
    public class PrimitiveTypeWrapper
    {
        public int Sphere => (int)PrimitiveType.Sphere;
        public int Cube => (int)PrimitiveType.Cube;
        public int Plane => (int)PrimitiveType.Plane;
        public int Cylinder => (int)PrimitiveType.Cylinder;
        public int Capsule => (int)PrimitiveType.Capsule;
    }

    #endregion
}
