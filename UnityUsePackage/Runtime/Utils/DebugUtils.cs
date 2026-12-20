// Release Player 构建(!UNITY_EDITOR && !DEVELOPMENT_BUILD)下整个类不存在:
// 私有成员反射读写是密钥/内部状态泄露通道,IL 与元数据都不应出现在终端二进制里。
// 脚本在此构建下调用 DebugUtils.* 会从 ResolveType 收到 "type not found"(干净失败)。
// Editor 与 Development Player 正常使用(开发者调试是设计内能力)。
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityUse.ScriptExecutor;

namespace UnityUse.Runtime
{
    /// <summary>
    /// 运行时调试工具类，使用 Reflection 获取对象的内部状态（包括私有字段）。
    /// 与 PropUtils 不同，本类可用于任何 C# 对象，不限于 Unity.Object。
    /// UCMD-only（internal by design）：仅供 UCMD 脚本经隐式别名/全限定名调用，
    /// 用户程序集不可 C# 直调（防意外依赖）；脚本可达性由 ScriptAliasVisibilityTests 锁定，
    /// 勿改回 public 前先读 DesignDecisions.md 决策记录 2026-11-21。
    /// </summary>
    internal static class DebugUtils
    {
        #region 字段操作

        /// <summary>
        /// 获取对象的所有字段信息（包括私有字段）。
        /// 2026-09 起 internal：返回的 FieldInfo 对脚本半残（成员访问受限），
        /// 脚本面请用 GetFieldNames；本方法仅供 Dump/GetFieldNames 等 C# 内部使用。
        /// </summary>
        internal static List<FieldInfo> GetFields(object obj, bool includeInherited = true)
        {
            if (obj == null)
                return new List<FieldInfo>();

            var type = obj.GetType();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (includeInherited)
                flags |= BindingFlags.FlattenHierarchy;

            return new List<FieldInfo>(type.GetFields(flags));
        }

        /// <summary>
        /// 获取字段值。
        /// </summary>
        /// <param name="obj">目标对象</param>
        /// <param name="fieldName">字段名称</param>
        /// <returns>字段值，如果不存在返回 null</returns>
        public static object GetFieldValue(object obj, string fieldName)
        {
            if (obj == null || string.IsNullOrEmpty(fieldName))
                return null;

            var type = obj.GetType();
            var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (field == null)
                return null;

            return field.GetValue(obj);
        }

        /// <summary>
        /// 设置字段值（2026-09：失败显式抛错，不再静默返回 false）。
        /// 写漏斗说明：Unity 对象的序列化字段优先用 PropUtils.SetProperty（Undo+持久化）；
        /// 本方法适用于纯 C# 对象、非序列化运行时字段、Player 端。
        /// </summary>
        public static bool SetFieldValue(object obj, string fieldName, object value)
        {
            if (obj == null)
                throw new ScriptRuntimeException("DebugUtils.SetFieldValue: target object is null");
            if (string.IsNullOrEmpty(fieldName))
                throw new ScriptRuntimeException("DebugUtils.SetFieldValue: fieldName is null or empty");

            var type = obj.GetType();
            var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (field == null)
                throw new ScriptRuntimeException(
                    $"DebugUtils.SetFieldValue: field '{fieldName}' not found on type '{type.Name}'. " +
                    "Use DebugUtils.GetFieldNames(obj) to list available fields.");

            try
            {
                field.SetValue(obj, value);
            }
            catch (Exception ex)
            {
                throw new ScriptRuntimeException(
                    $"DebugUtils.SetFieldValue: failed to set '{fieldName}' on '{type.Name}': {ex.Message} " +
                    $"(field type {field.FieldType.Name}, value type {value?.GetType().Name ?? "null"})");
            }

            WarnIfSerializedFieldWrite(obj, field, fieldName);
            // NU-148：持久资产的裸写进执行窗口——Console 警告之外，execute_* 响应
            // 也披露（SaveAssets 对未标脏对象静默跳过，只看响应的 agent 无从得知）
            UnityUse.Editor.PersistentWriteTracker.RecordIfPersistent(obj);
            return true;
        }

        /// <summary>
        /// 序列化字段裸写陷阱警告（仅编辑器非播放模式——播放态内存值即真相，无回滚问题）：
        /// 裸写绕过 Undo 与脏标记管线：改动仅存于内存（未标记场景修改，不落盘，重载即丢），
        /// 可能被后续序列化/Inspector 回写覆盖；需持久化请用 PropUtils.SetProperty。
        /// </summary>
        private static void WarnIfSerializedFieldWrite(object obj, FieldInfo field, string fieldName)
        {
#if UNITY_EDITOR
            if (!(obj is UnityEngine.Object unityObj) || UnityEngine.Application.isPlaying) return;
            var isSerialized = field.IsPublic || field.IsDefined(typeof(UnityEngine.SerializeField), false);
            if (!isSerialized) return;
            UnityEngine.Debug.LogWarning(
                $"[DebugUtils] Raw write to serialized field '{fieldName}' on Unity object '{unityObj.name}': " +
                "not undoable and not marked as modified — the change lives only in memory (lost on reload unless " +
                "the scene is dirtied by another change) and can be silently overwritten by later serialization passes. " +
                "Use PropUtils.SetProperty(obj, \"fieldName\", value) for a persisted, undoable change (Editor).");
#endif
        }

        /// <summary>
        /// 检查字段是否存在。
        /// </summary>
        public static bool HasField(object obj, string fieldName)
        {
            if (obj == null || string.IsNullOrEmpty(fieldName))
                return false;

            var type = obj.GetType();
            return type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }

        #endregion

        #region 属性操作

        /// <summary>
        /// 获取对象的所有属性信息（2026-09 起 internal，脚本面请用 GetPropertyNames）。
        /// </summary>
        internal static List<PropertyInfo> GetProperties(object obj, bool includeInherited = true)
        {
            if (obj == null)
                return new List<PropertyInfo>();

            var type = obj.GetType();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (includeInherited)
                flags |= BindingFlags.FlattenHierarchy;

            return new List<PropertyInfo>(type.GetProperties(flags));
        }

        /// <summary>
        /// 获取属性值。
        /// </summary>
        public static object GetPropertyValue(object obj, string propertyName)
        {
            if (obj == null || string.IsNullOrEmpty(propertyName))
                return null;

            var type = obj.GetType();
            var property = type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (property == null || !property.CanRead)
                return null;

            try
            {
                return property.GetValue(obj);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 设置属性值（2026-09：失败显式抛错，不再静默返回 false）。
        /// </summary>
        public static bool SetPropertyValue(object obj, string propertyName, object value)
        {
            if (obj == null)
                throw new ScriptRuntimeException("DebugUtils.SetPropertyValue: target object is null");
            if (string.IsNullOrEmpty(propertyName))
                throw new ScriptRuntimeException("DebugUtils.SetPropertyValue: propertyName is null or empty");

            var type = obj.GetType();
            var property = type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (property == null)
                throw new ScriptRuntimeException(
                    $"DebugUtils.SetPropertyValue: property '{propertyName}' not found on type '{type.Name}'. " +
                    "Use DebugUtils.GetPropertyNames(obj) to list available properties.");
            if (!property.CanWrite)
                throw new ScriptRuntimeException(
                    $"DebugUtils.SetPropertyValue: property '{propertyName}' on '{type.Name}' has no setter.");

            try
            {
                property.SetValue(obj, value);
            }
            catch (Exception ex)
            {
                throw new ScriptRuntimeException(
                    $"DebugUtils.SetPropertyValue: failed to set '{propertyName}' on '{type.Name}': {ex.Message} " +
                    $"(property type {property.PropertyType.Name}, value type {value?.GetType().Name ?? "null"})");
            }

            return true;
        }

        #endregion

        #region 方法信息

        /// <summary>
        /// 获取对象的所有方法信息（2026-09 起 internal，脚本面请用 HasMethod / Dump）。
        /// </summary>
        internal static List<MethodInfo> GetMethods(object obj, bool includeInherited = true)
        {
            if (obj == null)
                return new List<MethodInfo>();

            var type = obj.GetType();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (includeInherited)
                flags |= BindingFlags.FlattenHierarchy;

            return new List<MethodInfo>(type.GetMethods(flags));
        }

        /// <summary>
        /// 检查方法是否存在。
        /// </summary>
        public static bool HasMethod(object obj, string methodName)
        {
            if (obj == null || string.IsNullOrEmpty(methodName))
                return false;

            var type = obj.GetType();
            return type.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }

        #endregion

        #region 类型信息

        /// <summary>
        /// 获取类型信息摘要。
        /// </summary>
        public static TypeSummary GetTypeSummary(object obj)
        {
            if (obj == null)
                return null;

            var type = obj.GetType();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

            return new TypeSummary
            {
                TypeName = type.Name,
                FullName = type.FullName,
                BaseType = type.BaseType?.Name,
                IsValueType = type.IsValueType,
                IsEnum = type.IsEnum,
                FieldCount = type.GetFields(flags).Length,
                PropertyCount = type.GetProperties(flags).Length,
                MethodCount = type.GetMethods(flags).Length
            };
        }

        /// <summary>
        /// 获取类型的所有字段名称。
        /// </summary>
        public static List<string> GetFieldNames(object obj)
        {
            var names = new List<string>();
            foreach (var field in GetFields(obj))
            {
                names.Add(field.Name);
            }
            return names;
        }

        /// <summary>
        /// 获取类型的所有属性名称。
        /// </summary>
        public static List<string> GetPropertyNames(object obj)
        {
            var names = new List<string>();
            foreach (var prop in GetProperties(obj))
            {
                names.Add(prop.Name);
            }
            return names;
        }

        #endregion

        #region 转储功能

        /// <summary>
        /// 将对象状态转储为格式化字符串。
        /// </summary>
        /// <param name="obj">目标对象</param>
        /// <param name="maxDepth">最大递归深度</param>
        /// <param name="includeProperties">是否包含属性</param>
        /// <returns>格式化的对象状态字符串</returns>
        public static string Dump(object obj, int maxDepth = 3, bool includeProperties = true)
        {
            if (obj == null)
                return "null";

            var sb = new StringBuilder();
            DumpInternal(obj, sb, 0, maxDepth, includeProperties, new HashSet<object>());
            return sb.ToString();
        }

        private static void DumpInternal(object obj, StringBuilder sb, int depth, int maxDepth, bool includeProperties, HashSet<object> visited)
        {
            if (obj == null)
            {
                sb.Append("null");
                return;
            }

            var type = obj.GetType();

            // 基本类型直接输出
            if (IsSimpleType(type))
            {
                sb.Append(obj is string s ? $"\"{s}\"" : obj.ToString());
                return;
            }

            // 防止循环引用
            if (visited.Contains(obj))
            {
                sb.Append($"{{circular reference:{type.Name}}}");
                return;
            }

            // 深度限制
            if (depth >= maxDepth)
            {
                sb.Append($"{{{type.Name}:...}}");
                return;
            }

            visited.Add(obj);

            sb.AppendLine($"{type.Name} {{");

            var indent = new string(' ', (depth + 1) * 2);

            // 输出字段
            foreach (var field in GetFields(obj, false))
            {
                sb.Append($"{indent}[{(IsPrivate(field) ? "private" : "public")}] {field.FieldType.Name} {field.Name} = ");
                try
                {
                    var value = field.GetValue(obj);
                    DumpInternal(value, sb, depth + 1, maxDepth, includeProperties, visited);
                }
                catch (Exception ex)
                {
                    sb.Append($"<error: {ex.Message}>");
                }
                sb.AppendLine();
            }

            // 输出属性
            if (includeProperties)
            {
                foreach (var prop in GetProperties(obj, false))
                {
                    if (prop.GetIndexParameters().Length > 0) continue; // 跳过索引器

                    sb.Append($"{indent}[property] {prop.PropertyType.Name} {prop.Name} = ");
                    try
                    {
                        if (prop.CanRead)
                        {
                            var value = prop.GetValue(obj);
                            DumpInternal(value, sb, depth + 1, maxDepth, includeProperties, visited);
                        }
                        else
                        {
                            sb.Append("<write-only>");
                        }
                    }
                    catch (Exception ex)
                    {
                        sb.Append($"<error: {ex.Message}>");
                    }
                    sb.AppendLine();
                }
            }

            sb.Append($"{new string(' ', depth * 2)}}}");
        }

        private static bool IsSimpleType(Type type)
        {
            return type.IsPrimitive ||
                   type == typeof(string) ||
                   type == typeof(decimal) ||
                   type == typeof(DateTime) ||
                   type == typeof(TimeSpan) ||
                   type == typeof(Guid);
        }

        private static bool IsPrivate(FieldInfo field)
        {
            return field.IsPrivate || field.IsFamily || field.IsAssembly;
        }

        #endregion
    }

    /// <summary>
    /// 类型信息摘要。
    /// </summary>
    internal class TypeSummary
    {
        public string TypeName { get; set; }
        public string FullName { get; set; }
        public string BaseType { get; set; }
        public bool IsValueType { get; set; }
        public bool IsEnum { get; set; }
        public int FieldCount { get; set; }
        public int PropertyCount { get; set; }
        public int MethodCount { get; set; }

        public override string ToString()
        {
            return $"{TypeName} (Base: {BaseType}, Fields: {FieldCount}, Properties: {PropertyCount}, Methods: {MethodCount})";
        }
    }
}
#endif
