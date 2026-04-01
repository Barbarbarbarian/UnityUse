using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityUse.ScriptExecutor.Builtins;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 内置函数和变量注册
    /// </summary>
    public static partial class BuiltinFunctions
    {
        /// <summary>
        /// 标记对象，用于区分"方法未处理"和"方法返回 null"
        /// </summary>
        internal static readonly object MethodNotHandled = new object();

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
        /// 生成当前所有变量的 dump 字符串（用于错误诊断）
        /// </summary>
        public static string GenerateVariableDump(ExecutionContext context)
        {
            var output = new System.Text.StringBuilder();
            output.AppendLine("=== Variables ===");

            // 收集所有作用域的用户变量
            var allVars = new Dictionary<string, string>();
            var scopes = context.ScopeStack.ToArray();
            for (int i = 0; i < scopes.Length; i++)
            {
                foreach (var kvp in scopes[i].Variables)
                {
                    if (!allVars.ContainsKey(kvp.Key))
                    {
                        allVars[kvp.Key] = FormatValue(kvp.Value);
                    }
                }
            }

            if (allVars.Count > 0)
            {
                foreach (var kvp in allVars)
                {
                    try
                    {
                        output.AppendLine($"  {kvp.Key} = {kvp.Value}");
                    }
                    catch (Exception ex)
                    {
                        output.AppendLine($"  {kvp.Key} = <format error: {ex.Message}>");
                    }
                }
            }
            else
            {
                output.AppendLine("  (no user variables)");
            }

            return output.ToString().TrimEnd();
        }

        /// <summary>
        /// 输出当前所有变量的值
        /// </summary>
        private static object DumpVariables(ExecutionContext context)
        {
            var dump = GenerateVariableDump(context);

            var output = new System.Text.StringBuilder(dump);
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

            // 已销毁的 Unity 对象（C# 对象非 null，但 Unity 侧已销毁）
            if (value is UnityEngine.Object unityObj && unityObj == null)
                return $"({value.GetType().Name} destroyed)";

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

            return MethodNotHandled;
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

            return InvokeStaticMethod(type, methodName, args, typeArgument);
        }
        
         /// <summary>
        /// 处理静态类型方法调用（接受已解析的 Type，避免重复解析）
        /// </summary>
        public static object InvokeStaticMethod(Type type, string methodName, object[] args, string typeArgument)
        {
            if (type == null)
            {
                throw new ScriptRuntimeException($"Type is null");
            }

            var typeName = type.Name;

            // 特殊处理常用 Unity API（优化路径）
            object result;
            switch (typeName)
            {
                case "GameObject":
                    result = InvokeGameObjectStaticMethod(methodName, args, typeArgument);
                    break;

                case "Object":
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
                throw new ScriptRuntimeException($"Method not found: {type.FullName}.{methodName}({argCount} args)");
            }

            return method.Invoke(null, args);
        }
    }
}
