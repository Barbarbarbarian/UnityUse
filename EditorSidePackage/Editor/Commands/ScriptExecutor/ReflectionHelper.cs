using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UnityMcp.Editor.Commands.ScriptExecutor
{
    /// <summary>
    /// 反射辅助工具
    /// </summary>
    public static class ReflectionHelper
    {
        // 类型缓存
        private static readonly Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();

        // 常用命名空间
        private static readonly string[] CommonNamespaces = new[]
        {
            "UnityEngine",
            "UnityEngine.UI",
            "UnityEngine.AI",
            "TMPro",
            "UnityEditor",
            "System.Collections.Generic",
            "System"
        };

        /// <summary>
        /// 解析类型名称
        /// </summary>
        public static Type ResolveType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // 检查缓存
            if (_typeCache.TryGetValue(typeName, out var cachedType))
            {
                return cachedType;
            }

            // 尝试直接获取
            var type = Type.GetType(typeName);
            if (type != null)
            {
                _typeCache[typeName] = type;
                return type;
            }

            // 尝试常用命名空间
            foreach (var ns in CommonNamespaces)
            {
                type = Type.GetType($"{ns}.{typeName}, {ns}");
                if (type == null)
                {
                    // 尝试 Assembly-CSharp
                    type = Type.GetType($"{ns}.{typeName}");
                }
                if (type != null)
                {
                    _typeCache[typeName] = type;
                    return type;
                }
            }

            // 尝试从所有已加载的程序集查找
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    type = assembly.GetType(typeName);
                    if (type == null)
                    {
                        // 尝试短名称匹配
                        foreach (var t in assembly.GetTypes())
                        {
                            if (t.Name == typeName || t.FullName == typeName)
                            {
                                type = t;
                                break;
                            }
                        }
                    }
                    if (type != null)
                    {
                        _typeCache[typeName] = type;
                        return type;
                    }
                }
                catch
                {
                    // 忽略无法加载的程序集
                }
            }

            return null;
        }

        /// <summary>
        /// 获取属性值
        /// </summary>
        public static object GetProperty(object target, string propertyName)
        {
            if (target == null) return null;

            var type = target.GetType();

            // 尝试属性
            var property = type.GetProperty(propertyName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (property != null)
            {
                return property.GetValue(property.IsStatic ? null : target);
            }

            // 尝试字段
            var field = type.GetField(propertyName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (field != null)
            {
                return field.GetValue(field.IsStatic ? null : target);
            }

            return null;
        }

        /// <summary>
        /// 设置属性值
        /// </summary>
        public static bool SetProperty(object target, string propertyName, object value)
        {
            if (target == null) return false;

            var type = target.GetType();

            // 尝试属性
            var property = type.GetProperty(propertyName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (property != null && property.CanWrite)
            {
                try
                {
                    var convertedValue = ConvertValue(value, property.PropertyType);
                    property.SetValue(property.IsStatic ? null : target, convertedValue);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            // 尝试字段
            var field = type.GetField(propertyName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            if (field != null)
            {
                try
                {
                    var convertedValue = ConvertValue(value, field.FieldType);
                    field.SetValue(field.IsStatic ? null : target, convertedValue);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// 调用方法
        /// </summary>
        public static object InvokeMethod(object target, string methodName, object[] args, string typeArgument = null)
        {
            if (target == null) return null;

            var type = target.GetType();
            var argTypes = args != null ?
                Array.ConvertAll(args, a => a?.GetType() ?? typeof(object)) :
                Type.EmptyTypes;

            // 查找方法
            MethodInfo method = null;
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (m.Name != methodName) continue;

                var parameters = m.GetParameters();
                if (parameters.Length != argTypes.Length) continue;

                // 简单参数类型匹配
                bool match = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] == typeof(object)) continue;
                    if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i]))
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    method = m;
                    break;
                }
            }

            // 如果没找到精确匹配，尝试按参数数量匹配
            if (method == null)
            {
                foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (m.Name == methodName && m.GetParameters().Length == argTypes.Length)
                    {
                        method = m;
                        break;
                    }
                }
            }

            if (method == null)
            {
                return null;
            }

            // 处理泛型方法
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ResolveType(typeArgument);
                if (genericType != null)
                {
                    method = method.MakeGenericMethod(genericType);
                }
            }

            // 转换参数
            var parameters2 = method.GetParameters();
            var convertedArgs = new object[parameters2.Length];
            for (int i = 0; i < parameters2.Length; i++)
            {
                convertedArgs[i] = i < args?.Length ?
                    ConvertValue(args[i], parameters2[i].ParameterType) :
                    parameters2[i].HasDefaultValue ? parameters2[i].DefaultValue : null;
            }

            return method.Invoke(method.IsStatic ? null : target, convertedArgs);
        }

        /// <summary>
        /// 创建实例
        /// </summary>
        public static object CreateInstance(string typeName, object[] args)
        {
            var type = ResolveType(typeName);
            if (type == null) return null;

            // 无参构造
            if (args == null || args.Length == 0)
            {
                return Activator.CreateInstance(type);
            }

            // 查找匹配的构造函数
            foreach (var ctor in type.GetConstructors())
            {
                var parameters = ctor.GetParameters();
                if (parameters.Length != args.Length) continue;

                bool match = true;
                var convertedArgs = new object[args.Length];

                for (int i = 0; i < parameters.Length; i++)
                {
                    try
                    {
                        convertedArgs[i] = ConvertValue(args[i], parameters[i].ParameterType);
                    }
                    catch
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return ctor.Invoke(convertedArgs);
                }
            }

            // 尝试默认构造函数（忽略参数）
            try
            {
                return Activator.CreateInstance(type);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 转换值到目标类型
        /// </summary>
        public static object ConvertValue(object value, Type targetType)
        {
            if (value == null) return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

            var sourceType = value.GetType();

            if (targetType.IsAssignableFrom(sourceType))
            {
                return value;
            }

            // 特殊处理 Unity 类型
            if (targetType == typeof(Vector3))
            {
                if (value is Dictionary<string, object> dict)
                {
                    float x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0;
                    float y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0;
                    float z = dict.TryGetValue("z", out var zv) ? Convert.ToSingle(zv) : 0;
                    return new Vector3(x, y, z);
                }
            }

            if (targetType == typeof(Vector2))
            {
                if (value is Dictionary<string, object> dict)
                {
                    float x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0;
                    float y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0;
                    return new Vector2(x, y);
                }
            }

            if (targetType == typeof(Quaternion))
            {
                if (value is Dictionary<string, object> dict)
                {
                    float x = dict.TryGetValue("x", out var xv) ? Convert.ToSingle(xv) : 0;
                    float y = dict.TryGetValue("y", out var yv) ? Convert.ToSingle(yv) : 0;
                    float z = dict.TryGetValue("z", out var zv) ? Convert.ToSingle(zv) : 0;
                    float w = dict.TryGetValue("w", out var wv) ? Convert.ToSingle(wv) : 1;
                    return new Quaternion(x, y, z, w);
                }
            }

            if (targetType == typeof(Color))
            {
                if (value is Dictionary<string, object> dict)
                {
                    float r = dict.TryGetValue("r", out var rv) ? Convert.ToSingle(rv) : 1;
                    float g = dict.TryGetValue("g", out var gv) ? Convert.ToSingle(gv) : 1;
                    float b = dict.TryGetValue("b", out var bv) ? Convert.ToSingle(bv) : 1;
                    float a = dict.TryGetValue("a", out var av) ? Convert.ToSingle(av) : 1;
                    return new Color(r, g, b, a);
                }
            }

            // 基本类型转换
            return Convert.ChangeType(value, targetType);
        }

        /// <summary>
        /// 检查是否是 Unity 对象
        /// </summary>
        public static bool IsUnityObject(object obj)
        {
            return obj is UnityEngine.Object;
        }

        /// <summary>
        /// 调用实例方法
        /// </summary>
        public static object InvokeMethod(object target, string methodName, object[] args, string typeArgument = null)
        {
            if (target == null) return null;

            var type = target.GetType();
            var argTypes = args != null ?
                Array.ConvertAll(args, a => a?.GetType() ?? typeof(object)) :
                Type.EmptyTypes;

            // 查找方法
            MethodInfo method = null;
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != methodName) continue;

                var parameters = m.GetParameters();
                if (parameters.Length != argTypes.Length) continue;

                // 简单参数类型匹配
                bool match = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] == typeof(object)) continue;
                    if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i]))
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    method = m;
                    break;
                }
            }

            if (method == null) return null;

            // 处理泛型方法
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ResolveType(typeArgument);
                if (genericType != null)
                {
                    method = method.MakeGenericMethod(genericType);
                }
            }

            // 转换参数
            var parameters2 = method.GetParameters();
            var convertedArgs = new object[parameters2.Length];
            for (int i = 0; i < parameters2.Length; i++)
            {
                convertedArgs[i] = i < args?.Length ?
                    ConvertValue(args[i], parameters2[i].ParameterType) :
                    parameters2[i].HasDefaultValue ? parameters2[i].DefaultValue : null;
            }

            return method.Invoke(target, convertedArgs);
        }

        /// <summary>
        /// 创建实例
        /// </summary>
        public static object CreateInstance(string typeName, object[] args)
        {
            var type = ResolveType(typeName);
            if (type == null) return null;

            // 无参构造
            if (args == null || args.Length == 0)
            {
                return Activator.CreateInstance(type);
            }

            // 查找匹配的构造函数
            foreach (var ctor in type.GetConstructors())
            {
                var parameters = ctor.GetParameters();
                if (parameters.Length != args.Length) continue;

                bool match = true;
                var convertedArgs = new object[args.Length];

                for (int i = 0; i < parameters.Length; i++)
                {
                    try
                    {
                        convertedArgs[i] = ConvertValue(args[i], parameters[i].ParameterType);
                    }
                    catch
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return ctor.Invoke(convertedArgs);
                }
            }

            // 尝试默认构造函数（忽略参数）
            try
            {
                return Activator.CreateInstance(type);
            }
            catch
            {
                return null;
            }
        }
    }
}
