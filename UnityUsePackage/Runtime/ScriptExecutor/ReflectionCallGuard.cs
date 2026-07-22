#nullable enable
using System;
using System.Collections.Generic;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 反射调用守卫：识别脚本中的反射意图（Type.GetField/GetProperty/GetMethod 等
    /// 以及 System.Reflection.* 类型上的任意方法），抛出带有 PropUtils/DebugUtils
    /// 替代方案指引的错误，而不是让脚本死在误导性的 NullReferenceException 上。
    /// GetType() 本身以及 Type 的基本只读属性（Name/FullName 等）不受影响。
    /// </summary>
    internal static class ReflectionCallGuard
    {
        /// <summary>System.Type 上属于反射 API 的方法名（其余如 IsAssignableFrom 等放行）。</summary>
        private static readonly HashSet<string> TypeReflectionMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "GetField", "GetFields",
            "GetProperty", "GetProperties",
            "GetMethod", "GetMethods",
            "GetMember", "GetMembers",
            "GetConstructor", "GetConstructors",
            "GetEvent", "GetEvents",
            "GetNestedType", "GetNestedTypes",
            "GetInterface", "GetInterfaces",
            "GetCustomAttribute", "GetCustomAttributes",
            "InvokeMember",
        };

        /// <summary>判断 target.methodName 是否属于反射调用。</summary>
        public static bool IsReflectionCall(object? target, string methodName)
        {
            if (target == null) return false;

            // FieldInfo/PropertyInfo/MethodInfo 等实例（运行时类型命名空间为 System.Reflection）
            var runtimeTypeName = target.GetType().Namespace;
            if (runtimeTypeName != null &&
                runtimeTypeName.StartsWith("System.Reflection", StringComparison.Ordinal))
            {
                return true;
            }

            // Type 实例上的反射 API（GetField/GetMethod/...）
            if (target is Type && TypeReflectionMethods.Contains(methodName))
            {
                return true;
            }

            return false;
        }

        /// <summary>统一的引导文案（含可直接照抄的替代写法）。</summary>
        public static string BuildMessage(string methodName)
        {
            return $"Reflection is not supported in UCMD ('{methodName}'). " +
                   "To access private/serialized fields, use: " +
                   "PropUtils.GetProperty(obj, \"fieldName\"), PropUtils.SetProperty(obj, \"fieldName\", value) " +
                   "(Editor, supports Undo and [SerializeField] private fields), " +
                   "or DebugUtils.PrintFields(obj) for read-only inspection.";
        }

        /// <summary>若是反射调用则抛出带指引的异常，否则什么都不做。</summary>
        public static void ThrowIfReflectionCall(object? target, string methodName, int line, int column)
        {
            if (IsReflectionCall(target, methodName))
            {
                throw new ScriptRuntimeException(line, column, BuildMessage(methodName));
            }
        }
    }
}
