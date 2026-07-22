using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    public static partial class ReflectionHelper
    {
        /// <summary>
        /// 获取属性值
        /// </summary>
        public static object GetProperty(object target, string propertyName)
        {
            if (target == null) throw new ScriptRuntimeException("Cannot get property from null target");

            // 数组的 Length/LongLength/Rank 属性需要特殊处理
            if (target is Array array)
            {
                switch (propertyName)
                {
                    case "Length":
                        return array.Length;
                    case "LongLength":
                        return array.LongLength;
                    case "Rank":
                        return array.Rank;
                }
            }

            // ICollection (包括 List<T>) 的 Count 属性，同时支持 Length 作为别名
            if (target is ICollection collection)
            {
                switch (propertyName)
                {
                    case "Count":
                        return collection.Count;
                    case "Length":
                        return collection.Count; // Length 作为 Count 的别名
                }
            }

            // IDictionary (包括 Dictionary<string, object>) 支持点号访问键
            // 使得 obj.key 等价于 obj["key"]，兼容 C# 匿名对象访问语法
            if (target is IDictionary dict && dict.Contains(propertyName))
            {
                return dict[propertyName];
            }

            var type = target.GetType();
            var cacheKey = (type, propertyName);

            // 尝试从缓存获取属性
            PropertyInfo property = null;
            lock (_cacheLock)
            {
                _propertyCache.TryGetValue(cacheKey, out property);
            }

            // 缓存未命中，使用反射查找
            if (property == null)
            {
                property = GetPropertyUnambiguous(type, propertyName, MemberBindingFlags);
                if (property != null)
                {
                    lock (_cacheLock)
                    {
                        _propertyCache[cacheKey] = property;
                    }
                }
            }

            if (property != null)
            {
                var getMethod = property.GetGetMethod(true);
                return property.GetValue(getMethod?.IsStatic == true ? null : target);
            }

            // 尝试从缓存获取字段
            FieldInfo field = null;
            lock (_cacheLock)
            {
                _fieldCache.TryGetValue(cacheKey, out field);
            }

            // 缓存未命中，使用反射查找
            if (field == null)
            {
                field = type.GetField(propertyName, MemberBindingFlags);
                if (field != null)
                {
                    lock (_cacheLock)
                    {
                        _fieldCache[cacheKey] = field;
                    }
                }
            }

            if (field != null)
            {
                return field.GetValue(field.IsStatic ? null : target);
            }

            return MemberNotFound;
        }

        /// <summary>
        /// 消歧义的公开静态属性查找（供执行器使用）。
        /// 搜索 Public | NonPublic | Static，避免泛型类继承链中的 AmbiguousMatchException。
        /// </summary>
        public static PropertyInfo GetPropertyUnambiguousPublic(Type type, string name)
        {
            return GetPropertyUnambiguous(type, name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        }

        /// <summary>
        /// 获取类型的静态成员（属性/字段）。用于泛型类型的静态成员访问，如 EqualityComparer&lt;string&gt;.Default。
        /// 失败时抛 ScriptRuntimeException（不静默返回）。
        /// </summary>
        public static object GetStaticMember(Type type, string memberName, int line, int column)
        {
            // 静态属性（消歧义，避免 AmbiguousMatchException）
            var prop = GetPropertyUnambiguous(type, memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (prop != null)
            {
                var getMethod = prop.GetGetMethod(true);
                return prop.GetValue(getMethod?.IsStatic == true ? null : null);
            }

            // 静态字段
            var field = type.GetField(memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field != null)
            {
                return field.GetValue(null);
            }

            throw new ScriptRuntimeException(line, column,
                $"Static member '{memberName}' not found on type '{type.FullName}'.");
        }

        /// <summary>
        /// 消歧义的属性查找。Type.GetProperty 在继承链中存在同名属性时会抛
        /// AmbiguousMatchException，此方法手动遍历，优先返回派生程度最高的声明。
        /// </summary>
        private static PropertyInfo GetPropertyUnambiguous(Type type, string name, BindingFlags bindingFlags)
        {
            try
            {
                // 先尝试直接查找（大多数情况下无歧义，性能最优）
                return type.GetProperty(name, bindingFlags);
            }
            catch (AmbiguousMatchException)
            {
                // 歧义场景：手动遍历，取第一个匹配（GetProperties 按派生→基类顺序返回）
                foreach (var prop in type.GetProperties(bindingFlags))
                {
                    if (prop.Name == name)
                        return prop;
                }
                return null;
            }
        }

        /// <summary>
        /// 设置属性值
        /// </summary>
        public static bool SetProperty(object target, string propertyName, object value)
        {
            if (target == null) return false;

            // IDictionary (包括 Dictionary<string, object>) 支持点号访问设置键值
            if (target is IDictionary dict)
            {
                dict[propertyName] = value;
                return true;
            }

            var type = target.GetType();
            var cacheKey = (type, propertyName);

            // 尝试从缓存获取属性
            PropertyInfo property = null;
            lock (_cacheLock)
            {
                _propertyCache.TryGetValue(cacheKey, out property);
            }

            // 缓存未命中，使用反射查找
            if (property == null)
            {
                property = GetPropertyUnambiguous(type, propertyName, MemberBindingFlags);
                if (property != null)
                {
                    lock (_cacheLock)
                    {
                        _propertyCache[cacheKey] = property;
                    }
                }
            }

            if (property != null && property.CanWrite)
            {
                try
                {
                    var convertedValue = ConvertValue(value, property.PropertyType);
                    var setMethod = property.GetSetMethod(true);
                    property.SetValue(setMethod?.IsStatic == true ? null : target, convertedValue);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            // 尝试从缓存获取字段
            FieldInfo field = null;
            lock (_cacheLock)
            {
                _fieldCache.TryGetValue(cacheKey, out field);
            }

            // 缓存未命中，使用反射查找
            if (field == null)
            {
                field = type.GetField(propertyName, MemberBindingFlags);
                if (field != null)
                {
                    lock (_cacheLock)
                    {
                        _fieldCache[cacheKey] = field;
                    }
                }
            }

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
        public static object InvokeMethod(object target, string methodName, object[] args, string typeArgument = null,
            List<string> usings = null)
        {
            if (target == null) throw new ScriptRuntimeException("Cannot invoke method on null target");

            // 反射调用兜底守卫（GameObject/Component 特判路径也会到达这里）
            if (ReflectionCallGuard.IsReflectionCall(target, methodName))
                throw new ScriptRuntimeException(ReflectionCallGuard.BuildMessage(methodName));

            var type = target.GetType();
            var argCount = args?.Length ?? 0;
            var argTypes = args != null
                ? Array.ConvertAll(args, a => a?.GetType() ?? typeof(object))
                : Type.EmptyTypes;
            var cacheKey = (type, methodName, argCount);

            // 尝试从缓存获取方法
            MethodInfo method = null;
            lock (_cacheLock)
            {
                _methodCache.TryGetValue(cacheKey, out method);
            }

            // 缓存命中时验证参数类型兼容性（处理同参数数量不同类型的重载）
            if (method != null)
            {
                var parameters = method.GetParameters();
                bool compatible = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (argTypes[i] != typeof(object) && !parameters[i].ParameterType.IsAssignableFrom(argTypes[i]))
                    {
                        compatible = false;
                        break;
                    }
                }

                if (!compatible)
                {
                    method = null;
                }
            }

            // 缓存未命中或参数类型不匹配
            if (method == null)
            {

                // 查找方法
                foreach (var m in type.GetMethods(MemberBindingFlags))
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
                    foreach (var m in type.GetMethods(MemberBindingFlags))
                    {
                        if (m.Name == methodName && m.GetParameters().Length == argCount)
                        {
                            method = m;
                            break;
                        }
                    }
                }

                // 缓存找到的方法
                if (method != null)
                {
                    lock (_cacheLock)
                    {
                        _methodCache[cacheKey] = method;
                    }
                }
            }

            if (method == null)
            {
                // 尝试扩展方法
                method = FindExtensionMethod(type, methodName, argCount, usings);

                if (method == null)
                {
                    throw new ScriptRuntimeException($"Method not found: {type.Name}.{methodName}({argCount} args)");
                }

                // 扩展方法：处理泛型
                if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
                {
                    var genericType = ResolveType(typeArgument, usings);
                    if (genericType == null)
                    {
                        throw new ScriptRuntimeException(
                            $"Cannot resolve generic type argument '{typeArgument}' for method '{methodName}'. " +
                            $"Tip: use findType(\"{typeArgument}\") to search, or add a using directive / use the fully qualified name.");
                    }
                    method = method.MakeGenericMethod(genericType);
                }

                // 扩展方法：第一个参数是 this target，需要将 target 插入到参数数组首位
                var extParams = method.GetParameters();
                var extArgs = new object[extParams.Length];
                extArgs[0] = ConvertValue(target, extParams[0].ParameterType);
                for (int i = 1; i < extParams.Length; i++)
                {
                    extArgs[i] = i - 1 < args?.Length ? ConvertValue(args[i - 1], extParams[i].ParameterType) :
                        extParams[i].HasDefaultValue ? extParams[i].DefaultValue : null;
                }

                return method.Invoke(null, extArgs);
            }

            // 处理泛型方法
            if (method.IsGenericMethodDefinition && !string.IsNullOrEmpty(typeArgument))
            {
                var genericType = ResolveType(typeArgument, usings);
                if (genericType == null)
                {
                    throw new ScriptRuntimeException(
                        $"Cannot resolve generic type argument '{typeArgument}' for method '{type.Name}.{methodName}'. " +
                        $"Tip: use findType(\"{typeArgument}\") to search, or add a using directive / use the fully qualified name.");
                }
                method = method.MakeGenericMethod(genericType);
            }

            // 转换参数
            var methodParams = method.GetParameters();
            var convertedArgs = new object[methodParams.Length];
            for (int i = 0; i < methodParams.Length; i++)
            {
                convertedArgs[i] = i < args?.Length ? ConvertValue(args[i], methodParams[i].ParameterType) :
                    methodParams[i].HasDefaultValue ? methodParams[i].DefaultValue : null;
            }

            return method.Invoke(method.IsStatic ? null : target, convertedArgs);
        }

        /// <summary>
        /// 在 using 命名空间中搜索扩展方法
        /// 支持泛型扩展方法的类型推断（如 LINQ 的 Where、Select 等）
        /// </summary>
        private static MethodInfo FindExtensionMethod(Type targetType, string methodName, int argCount,
            List<string> usings)
        {
            if (usings == null || usings.Count == 0) return null;

            var cacheKey = (targetType, methodName, argCount);
            lock (_cacheLock)
            {
                if (_extensionMethodCache.TryGetValue(cacheKey, out var cached))
                    return cached;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var type in assembly.GetTypes())
                    {
                        // 跳过非静态类
                        if (!type.IsSealed || type.IsGenericType || !type.IsAbstract) continue;

                        // 检查类是否在 using 的命名空间中
                        if (type.Namespace == null) continue;
                        bool inUsings = false;
                        foreach (var ns in usings)
                        {
                            if (type.Namespace == ns || type.Namespace.StartsWith(ns + "."))
                            {
                                inUsings = true;
                                break;
                            }
                        }

                        if (!inUsings) continue;

                        // 搜索扩展方法
                        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        {
                            if (method.Name != methodName) continue;

                            // 检查 ExtensionAttribute
                            var isExtension = false;
                            foreach (var attr in method.GetCustomAttributesData())
                            {
                                if (attr.AttributeType.FullName == "System.Runtime.CompilerServices.ExtensionAttribute")
                                {
                                    isExtension = true;
                                    break;
                                }
                            }

                            if (!isExtension) continue;

                            var parameters = method.GetParameters();
                            // 第一个参数是 this target，后续参数才是调用者传入的 args
                            if (parameters.Length != argCount + 1) continue;

                            var thisParamType = parameters[0].ParameterType;

                            // 非泛型方法：直接检查类型兼容性
                            if (!method.IsGenericMethodDefinition)
                            {
                                if (!thisParamType.IsAssignableFrom(targetType)) continue;

                                lock (_cacheLock)
                                {
                                    _extensionMethodCache[cacheKey] = method;
                                }

                                return method;
                            }

                            // 泛型方法：尝试从 targetType 推断泛型参数
                            var constructed = TryMakeGenericMethod(method, thisParamType, targetType);
                            if (constructed == null) continue;

                            lock (_cacheLock)
                            {
                                _extensionMethodCache[cacheKey] = constructed;
                            }

                            return constructed;
                        }
                    }
                }
                catch
                {
                    // 忽略无法加载的程序集
                }
            }

            // 缓存未找到的结果（使用 null 标记避免重复扫描）
            lock (_cacheLock)
            {
                _extensionMethodCache[cacheKey] = null;
            }

            return null;
        }

        /// <summary>
        /// 尝试从目标类型推断泛型扩展方法的类型参数，并构造具体泛型方法。
        /// 例如 Enumerable.Any&lt;T&gt;(this IEnumerable&lt;T&gt;) + List&lt;object&gt; → Any&lt;object&gt;
        /// </summary>
        private static MethodInfo TryMakeGenericMethod(MethodInfo genericMethod, Type thisParamType, Type targetType)
        {
            var genericArgs = genericMethod.GetGenericArguments();
            var inferred = new Type[genericArgs.Length];

            if (!InferGenericArgs(thisParamType, targetType, genericArgs, inferred))
                return null;

            // 确保所有泛型参数都被推断出来
            foreach (var t in inferred)
            {
                if (t == null) return null;
            }

            try
            {
                return genericMethod.MakeGenericMethod(inferred);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 递归推断泛型参数。
        /// 将 openType（可能包含泛型参数占位符）与 concreteType 匹配，
        /// 将匹配到的具体类型填入 inferred 数组。
        /// </summary>
        private static bool InferGenericArgs(Type openType, Type concreteType, Type[] genericArgs, Type[] inferred)
        {
            // openType 本身就是泛型参数 → 推断
            if (openType.IsGenericParameter)
            {
                int idx = Array.IndexOf(genericArgs, openType);
                if (idx < 0) return false;

                if (!openType.GetGenericParameterConstraints().All(c => c.IsAssignableFrom(concreteType)))
                    return false;

                if (inferred[idx] == null)
                {
                    inferred[idx] = concreteType;
                    return true;
                }

                // 已推断过，需要兼容
                return inferred[idx].IsAssignableFrom(concreteType);
            }

            // 非 generic：直接检查赋值兼容性
            if (!openType.IsGenericType)
            {
                return openType.IsAssignableFrom(concreteType);
            }

            // openType 是泛型类型（如 IEnumerable<T>）：检查 concreteType 是否实现了它
            var openGenericDef = openType.GetGenericTypeDefinition();

            // 在 concreteType 的继承链中查找匹配的泛型接口/基类
            Type matchingConcrete = null;

            if (concreteType.IsGenericType && concreteType.GetGenericTypeDefinition() == openGenericDef)
            {
                matchingConcrete = concreteType;
            }

            if (matchingConcrete == null)
            {
                // 检查接口
                foreach (var iface in concreteType.GetInterfaces())
                {
                    if (iface.IsGenericType && iface.GetGenericTypeDefinition() == openGenericDef)
                    {
                        matchingConcrete = iface;
                        break;
                    }
                }
            }

            if (matchingConcrete == null)
            {
                // 检查基类链
                var baseType = concreteType.BaseType;
                while (baseType != null)
                {
                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == openGenericDef)
                    {
                        matchingConcrete = baseType;
                        break;
                    }
                    baseType = baseType.BaseType;
                }
            }

            if (matchingConcrete == null) return false;

            // 递归匹配泛型参数
            var openArgs = openType.GetGenericArguments();
            var concreteArgs = matchingConcrete.GetGenericArguments();

            if (openArgs.Length != concreteArgs.Length) return false;

            for (int i = 0; i < openArgs.Length; i++)
            {
                if (!InferGenericArgs(openArgs[i], concreteArgs[i], genericArgs, inferred))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 创建实例
        /// </summary>
        public static object CreateInstance(string typeName, object[] args)
        {
            var type = ResolveType(typeName);
            if (type == null)
                throw new ScriptRuntimeException(
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("new", typeName));

            return CreateInstanceInternal(type, args);
        }

        /// <summary>
        /// 创建实例（带 using 支持）
        /// </summary>
        public static object CreateInstance(string typeName, object[] args, List<string> usings)
        {
            var type = ResolveType(typeName, usings);
            if (type == null)
                throw new ScriptRuntimeException(
                    UnityMethodInvoker.BuildTypeNotFoundErrorMessage("new", typeName));

            return CreateInstanceInternal(type, args);
        }

        private static object CreateInstanceInternal(Type type, object[] args)
        {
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

            // 枚举类型转换
            if (targetType.IsEnum)
            {
                if (value is int intValue)
                {
                    return Enum.ToObject(targetType, intValue);
                }

                if (value is long longValue)
                {
                    return Enum.ToObject(targetType, longValue);
                }

                if (value is string strValue)
                {
                    return Enum.Parse(targetType, strValue);
                }

                // 尝试将值转换为基础类型再转换
                var underlyingType = Enum.GetUnderlyingType(targetType);
                var convertedValue = Convert.ChangeType(value, underlyingType);
                return Enum.ToObject(targetType, convertedValue);
            }

            // 基本类型转换
            return Convert.ChangeType(value, targetType);
        }
    }
}