using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace UnityUse.Runtime
{
    /// <summary>
    /// 运行时调试工具类，使用 Reflection 获取对象的内部状态（包括私有字段）。
    /// 与 PropUtils 不同，本类可用于任何 C# 对象，不限于 Unity.Object。
    /// </summary>
    public static class DebugUtils
    {
        #region 字段操作

        /// <summary>
        /// 获取对象的所有字段信息（包括私有字段）。
        /// </summary>
        /// <param name="obj">目标对象</param>
        /// <param name="includeInherited">是否包含继承的字段</param>
        /// <returns>字段信息列表</returns>
        public static List<FieldInfo> GetFields(object obj, bool includeInherited = true)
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
        /// 设置字段值（谨慎使用）。
        /// </summary>
        /// <param name="obj">目标对象</param>
        /// <param name="fieldName">字段名称</param>
        /// <param name="value">新值</param>
        /// <returns>是否设置成功</returns>
        public static bool SetFieldValue(object obj, string fieldName, object value)
        {
            if (obj == null || string.IsNullOrEmpty(fieldName))
                return false;

            var type = obj.GetType();
            var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (field == null)
                return false;

            try
            {
                field.SetValue(obj, value);
                return true;
            }
            catch
            {
                return false;
            }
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
        /// 获取对象的所有属性信息。
        /// </summary>
        public static List<PropertyInfo> GetProperties(object obj, bool includeInherited = true)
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
        /// 设置属性值。
        /// </summary>
        public static bool SetPropertyValue(object obj, string propertyName, object value)
        {
            if (obj == null || string.IsNullOrEmpty(propertyName))
                return false;

            var type = obj.GetType();
            var property = type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (property == null || !property.CanWrite)
                return false;

            try
            {
                property.SetValue(obj, value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region 方法信息

        /// <summary>
        /// 获取对象的所有方法信息。
        /// </summary>
        public static List<MethodInfo> GetMethods(object obj, bool includeInherited = true)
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
                sb.Append($"{{循环引用:{type.Name}}}");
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
                    sb.Append($"<错误: {ex.Message}>");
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
                            sb.Append("<只写>");
                        }
                    }
                    catch (Exception ex)
                    {
                        sb.Append($"<错误: {ex.Message}>");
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
    public class TypeSummary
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
