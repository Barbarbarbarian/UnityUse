using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 反射辅助工具
    /// </summary>
    public static class ReflectionHelper
    {
        // 全名类型缓存（只缓存完全限定名）
        private static readonly Dictionary<string, Type> _fullNameCache = new Dictionary<string, Type>();

        // 已解析类型缓存（用于缓存已解析的类型，包括泛型实例如 List&lt;string&gt;）
        private static readonly Dictionary<string, Type> _resolvedTypeCache = new Dictionary<string, Type>();

        // 预加载标志
        private static bool _isPreloaded = false;

        // 成员缓存 (Type, MemberName) -> MemberInfo
        private static readonly Dictionary<(Type, string), PropertyInfo> _propertyCache = new Dictionary<(Type, string), PropertyInfo>();
        private static readonly Dictionary<(Type, string), FieldInfo> _fieldCache = new Dictionary<(Type, string), FieldInfo>();
        private static readonly Dictionary<(Type, string, int), MethodInfo> _methodCache = new Dictionary<(Type, string, int), MethodInfo>(); // int = param count

        // 扩展方法缓存 (targetType, methodName, argsCount) -> MethodInfo
        private static readonly Dictionary<(Type, string, int), MethodInfo> _extensionMethodCache = new Dictionary<(Type, string, int), MethodInfo>();

        // 缓存锁（用于线程安全）
        private static readonly object _cacheLock = new object();

        // 绑定标志
        private const BindingFlags MemberBindingFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        // C# 类型关键字别名映射
        private static readonly Dictionary<string, string> TypeAliases = new Dictionary<string, string>
        {
            { "int", "Int32" },
            { "float", "Single" },
            { "double", "Double" },
            { "bool", "Boolean" },
            { "string", "String" },
            { "object", "System.Object" },
            { "long", "Int64" },
            { "byte", "Byte" },
            { "short", "Int16" },
            { "char", "Char" },
            { "decimal", "Decimal" },
            { "uint", "UInt32" },
            { "ulong", "UInt64" },
            { "ushort", "UInt16" },
            { "sbyte", "SByte" },
            { "void", "Void" }
        };

        /// <summary>
        /// 将 C# 类型关键字映射到 .NET 类型名称
        /// </summary>
        private static string MapTypeAlias(string typeName)
        {
            return TypeAliases.TryGetValue(typeName, out var alias) ? alias : typeName;
        }

        /// <summary>
        /// 静态构造函数 - 预加载常用 Unity 类型
        /// </summary>
        static ReflectionHelper()
        {
            // 预缓存常用 Unity 类型的所有公共成员
            PreCacheType(typeof(GameObject));
            PreCacheType(typeof(Transform));
            PreCacheType(typeof(Component));
            PreCacheType(typeof(Behaviour));
            PreCacheType(typeof(MonoBehaviour));
            PreCacheType(typeof(Vector3));
            PreCacheType(typeof(Vector2));
            PreCacheType(typeof(Vector4));
            PreCacheType(typeof(Quaternion));
            PreCacheType(typeof(Color));
            PreCacheType(typeof(Rect));
            PreCacheType(typeof(Bounds));
            PreCacheType(typeof(Rigidbody));
            PreCacheType(typeof(Collider));
            PreCacheType(typeof(MeshRenderer));
            PreCacheType(typeof(SkinnedMeshRenderer));
            PreCacheType(typeof(MeshFilter));
            PreCacheType(typeof(Camera));
            PreCacheType(typeof(Light));
            PreCacheType(typeof(Animator));
            PreCacheType(typeof(Animation));
            PreCacheType(typeof(AudioSource));
            PreCacheType(typeof(ParticleSystem));
            PreCacheType(typeof(Canvas));
            PreCacheType(typeof(UnityEngine.UI.Image));
            PreCacheType(typeof(UnityEngine.UI.Text));
            PreCacheType(typeof(UnityEngine.UI.Button));
            // TextMeshPro（可能未安装）
            PreCacheType(Type.GetType("TMPro.TMP_Text, Unity.TextMeshPro"));
            PreCacheType(Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro"));
            PreCacheType(typeof(Material));
            PreCacheType(typeof(Shader));
            PreCacheType(typeof(Texture));
            PreCacheType(typeof(Texture2D));
            PreCacheType(typeof(RenderTexture));
            PreCacheType(typeof(ScriptableObject));
            PreCacheType(typeof(AssetBundle));

            // 常用静态类（用于直接访问，无需完整命名空间）
            PreCacheType(typeof(UnityEngine.SceneManagement.SceneManager));
            PreCacheType(typeof(UnityEngine.Object));
            PreCacheType(typeof(UnityEngine.GameObject));
            PreCacheType(typeof(UnityEngine.Component));
            PreCacheType(typeof(UnityEngine.Physics));
            PreCacheType(typeof(UnityEngine.Input));
            PreCacheType(typeof(UnityEngine.Time));
            PreCacheType(typeof(UnityEngine.Debug));
            PreCacheType(typeof(UnityEngine.Application));
            PreCacheType(typeof(UnityEngine.Screen));
            PreCacheType(typeof(UnityEngine.Resources));
            PreCacheType(typeof(UnityEngine.PlayerPrefs));

            // 预加载所有类型（确保单元测试也能获取类型缓存）
            PreloadAllTypes();
        }

        /// <summary>
        /// 预缓存类型的所有公共成员
        /// </summary>
        private static void PreCacheType(Type type)
        {
            if (type == null) return;

            try
            {
                // 缓存属性
                foreach (var prop in type.GetProperties(MemberBindingFlags))
                {
                    var key = (type, prop.Name);
                    if (!_propertyCache.ContainsKey(key))
                    {
                        _propertyCache[key] = prop;
                    }
                }

                // 缓存字段
                foreach (var field in type.GetFields(MemberBindingFlags))
                {
                    var key = (type, field.Name);
                    if (!_fieldCache.ContainsKey(key))
                    {
                        _fieldCache[key] = field;
                    }
                }

                // 缓存方法（按参数数量分组）
                foreach (var method in type.GetMethods(MemberBindingFlags))
                {
                    var paramCount = method.GetParameters().Length;
                    var key = (type, method.Name, paramCount);
                    if (!_methodCache.ContainsKey(key))
                    {
                        _methodCache[key] = method;
                    }
                }
            }
            catch
            {
                // 忽略无法访问的类型
            }
        }

        /// <summary>
        /// 预加载所有已加载程序集中的类型（只缓存完全限定名）
        /// </summary>
        public static void PreloadAllTypes()
        {
            // 防止重复执行
            if (_isPreloaded) return;
            _isPreloaded = true;

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int typeCount = 0;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var type in assembly.GetTypes())
                    {
                        // 只缓存完全限定名（避免短名称冲突）
                        if (!string.IsNullOrEmpty(type.FullName))
                        {
                            _fullNameCache[type.FullName] = type;
                        }
                        typeCount++;
                    }
                }
                catch
                {
                    // 忽略无法加载的程序集
                }
            }

            stopwatch.Stop();
            UnityEngine.Debug.Log($"[ReflectionHelper] Preloaded {typeCount} types in {stopwatch.ElapsedMilliseconds}ms");
        }

        /// <summary>
        /// 解析类型名称
        ///
        /// 查找优先级：
        /// 1. 已解析缓存（泛型实例）
        /// 2. 完全限定名（包含 "."）→ 直接从全名缓存获取或尝试 Type.GetType
        /// 3. 核心短名称 → 从 CoreTypeNames 获取完全限定名
        /// 4. 泛型类型 → 解析泛型定义并构造
        /// 5. 非核心短名称 → 返回 null（需要使用 using 或完全限定名）
        /// </summary>
        public static Type ResolveType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // C# 关键字别名映射（int -> Int32 等）
            typeName = MapTypeAlias(typeName);

            // 检查已解析缓存（泛型实例如 List<string> 会缓存到这里）
            if (_resolvedTypeCache.TryGetValue(typeName, out var cachedType))
            {
                return cachedType;
            }

            // 处理泛型类型（优先检查，因为可能包含命名空间）
            // 如 "List<string>" 或 "System.Collections.Generic.List<string>"
            if (TryResolveGenericType(typeName, out var genericType))
            {
                _resolvedTypeCache[typeName] = genericType;
                return genericType;
            }

            // 完全限定名：直接从全名缓存获取
            if (typeName.Contains("."))
            {
                if (_fullNameCache.TryGetValue(typeName, out var fullNameType))
                {
                    return fullNameType;
                }

                // 尝试 Type.GetType（处理带程序集名称的情况）
                var type = Type.GetType(typeName);
                if (type != null)
                {
                    _fullNameCache[typeName] = type;
                    return type;
                }

                return null;
            }

            // 短名称：检查核心类型映射
            if (CoreTypeNames.TryGetFullName(typeName, out var fullName))
            {
                // 从全名缓存或 Type.GetType 获取
                if (_fullNameCache.TryGetValue(fullName, out var coreType))
                {
                    return coreType;
                }

                var type = Type.GetType(fullName);
                if (type != null)
                {
                    _fullNameCache[fullName] = type;
                    return type;
                }
            }

            // 非核心短名称：返回 null（需要使用 using 或完全限定名）
            return null;
        }

        /// <summary>
        /// 尝试解析泛型类型，如 "List<string>" 或 "Dictionary<string, int>"
        /// </summary>
        private static bool TryResolveGenericType(string typeName, out Type genericType)
        {
            genericType = null;

            // 检查是否是泛型语法：TypeName<Arg1, Arg2, ...>
            var ltIndex = typeName.IndexOf('<');
            var gtIndex = typeName.LastIndexOf('>');
            if (ltIndex < 0 || gtIndex < 0 || gtIndex <= ltIndex)
            {
                return false;
            }

            // 提取基础类型名和类型参数
            var baseTypeName = typeName.Substring(0, ltIndex);
            var typeArgsPart = typeName.Substring(ltIndex + 1, gtIndex - ltIndex - 1);

            // 解析类型参数（支持嵌套泛型）
            var typeArgs = ParseGenericArguments(typeArgsPart);
            if (typeArgs == null || typeArgs.Count == 0)
            {
                return false;
            }

            // 解析基础泛型类型定义（如 List`1）
            // 优先在 System.Collections.Generic 命名空间中查找
            var baseType = ResolveGenericTypeDefinition(baseTypeName, typeArgs.Count);
            if (baseType == null)
            {
                return false;
            }

            // 如果基础类型是泛型定义，构造具体泛型类型
            if (baseType.IsGenericTypeDefinition)
            {
                // 解析所有类型参数
                var resolvedTypeArgs = new List<Type>();
                foreach (var arg in typeArgs)
                {
                    var argType = ResolveType(arg.Trim());
                    if (argType == null)
                    {
                        return false;
                    }
                    resolvedTypeArgs.Add(argType);
                }

                genericType = baseType.MakeGenericType(resolvedTypeArgs.ToArray());
                return true;
            }

            return false;
        }

        /// <summary>
        /// 解析泛型类型定义
        ///
        /// 使用核心短名缓存查找泛型类型定义，确保常用泛型类型（如 List、Dictionary）
        /// 总是解析到正确的命名空间，不受第三方插件类型污染。
        /// </summary>
        private static Type ResolveGenericTypeDefinition(string baseTypeName, int typeArgCount)
        {
            // 如果已经包含命名空间，直接解析
            if (baseTypeName.Contains("."))
            {
                // 检查是否已经包含泛型后缀
                var fullName = baseTypeName.Contains("`")
                    ? baseTypeName
                    : $"{baseTypeName}`{typeArgCount}";

                if (_fullNameCache.TryGetValue(fullName, out var cachedType))
                {
                    return cachedType;
                }
                return Type.GetType(fullName);
            }

            // 检查核心类型映射
            if (CoreTypeNames.TryGetFullName(baseTypeName, out var coreFullName))
            {
                // coreFullName 可能已经包含泛型后缀（如 List`1），也可能不包含
                string genericDefName;
                if (coreFullName.Contains("`"))
                {
                    // 已包含泛型后缀，直接使用
                    genericDefName = coreFullName;
                }
                else
                {
                    // 不包含泛型后缀，添加
                    genericDefName = $"{coreFullName}`{typeArgCount}";
                }

                if (_fullNameCache.TryGetValue(genericDefName, out var cachedType))
                {
                    return cachedType;
                }

                var type = Type.GetType(genericDefName);
                if (type != null && type.IsGenericTypeDefinition)
                {
                    _fullNameCache[genericDefName] = type;
                    return type;
                }
            }

            // 非核心类型：返回 null（需要使用完全限定名）
            return null;
        }

        /// <summary>
        /// 解析泛型参数列表，如 "string, int" 或 "Dictionary<string, int>, List<int>"
        /// </summary>
        private static List<string> ParseGenericArguments(string argsPart)
        {
            var result = new List<string>();
            var depth = 0;
            var start = 0;

            for (int i = 0; i < argsPart.Length; i++)
            {
                var c = argsPart[i];
                if (c == '<')
                {
                    depth++;
                }
                else if (c == '>')
                {
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    var arg = argsPart.Substring(start, i - start).Trim();
                    if (!string.IsNullOrEmpty(arg))
                    {
                        result.Add(arg);
                    }
                    start = i + 1;
                }
            }

            // 添加最后一个参数
            var lastArg = argsPart.Substring(start).Trim();
            if (!string.IsNullOrEmpty(lastArg))
            {
                result.Add(lastArg);
            }

            return result;
        }

        /// <summary>
        /// 解析类型名称（带 using 支持）
        /// </summary>
        public static Type ResolveType(string typeName, List<string> usings)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // 先尝试不带 using 的解析
            var type = ResolveType(typeName);
            if (type != null) return type;

            // UCMD 隐式类型别名（允许不加命名空间直接使用）
            if (!typeName.Contains("."))
            {
                var implicitType = ResolveImplicitTypeAlias(typeName);
                if (implicitType != null) return implicitType;
            }

            // 如果不是完全限定名，尝试用 using 命名空间组合
            if (usings != null && !typeName.Contains("."))
            {
                foreach (var ns in usings)
                {
                    var fullName = $"{ns}.{typeName}";
                    type = ResolveType(fullName);
                    if (type != null)
                    {
                        // 缓存已解析的类型（包括 using 解析的结果）
                        _resolvedTypeCache[typeName] = type;
                        return type;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 解析 UCMD 隐式类型别名（允许不加命名空间直接使用）
        /// </summary>
        private static Type ResolveImplicitTypeAlias(string typeName)
        {
            // 隐式类型别名映射
            return typeName switch
            {
                "PropUtils" => ResolveType("UnityUse.Editor.PropUtils"),
                "DebugUtils" => ResolveType("UnityUse.Runtime.DebugUtils"),
                _ => null
            };
        }

        /// <summary>
        /// 获取属性值
        /// </summary>
        public static object GetProperty(object target, string propertyName)
        {
            if (target == null) return null;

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
                property = type.GetProperty(propertyName, MemberBindingFlags);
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

            return null;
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
                property = type.GetProperty(propertyName, MemberBindingFlags);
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
        public static object InvokeMethod(object target, string methodName, object[] args, string typeArgument = null, List<string> usings = null)
        {
            if (target == null) return null;

            var type = target.GetType();
            var argCount = args?.Length ?? 0;
            var cacheKey = (type, methodName, argCount);

            // 尝试从缓存获取方法
            MethodInfo method = null;
            lock (_cacheLock)
            {
                _methodCache.TryGetValue(cacheKey, out method);
            }

            // 缓存未命中或需要类型匹配检查
            if (method == null)
            {
                var argTypes = args != null ?
                    Array.ConvertAll(args, a => a?.GetType() ?? typeof(object)) :
                    Type.EmptyTypes;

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
                    var genericType = ResolveType(typeArgument);
                    if (genericType != null)
                    {
                        method = method.MakeGenericMethod(genericType);
                    }
                }

                // 扩展方法：第一个参数是 this target，需要将 target 插入到参数数组首位
                var extParams = method.GetParameters();
                var extArgs = new object[extParams.Length];
                extArgs[0] = ConvertValue(target, extParams[0].ParameterType);
                for (int i = 1; i < extParams.Length; i++)
                {
                    extArgs[i] = i - 1 < args?.Length ?
                        ConvertValue(args[i - 1], extParams[i].ParameterType) :
                        extParams[i].HasDefaultValue ? extParams[i].DefaultValue : null;
                }

                return method.Invoke(null, extArgs);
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
            var methodParams = method.GetParameters();
            var convertedArgs = new object[methodParams.Length];
            for (int i = 0; i < methodParams.Length; i++)
            {
                convertedArgs[i] = i < args?.Length ?
                    ConvertValue(args[i], methodParams[i].ParameterType) :
                    methodParams[i].HasDefaultValue ? methodParams[i].DefaultValue : null;
            }

            return method.Invoke(method.IsStatic ? null : target, convertedArgs);
        }

        /// <summary>
        /// 在 using 命名空间中搜索扩展方法
        /// </summary>
        private static MethodInfo FindExtensionMethod(Type targetType, string methodName, int argCount, List<string> usings)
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

                            // 检查第一个参数类型是否兼容 target
                            if (!parameters[0].ParameterType.IsAssignableFrom(targetType)) continue;

                            lock (_cacheLock)
                            {
                                _extensionMethodCache[cacheKey] = method;
                            }
                            return method;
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
        /// 创建实例
        /// </summary>
        public static object CreateInstance(string typeName, object[] args)
        {
            var type = ResolveType(typeName);
            if (type == null) return null;

            return CreateInstanceInternal(type, args);
        }

        /// <summary>
        /// 创建实例（带 using 支持）
        /// </summary>
        public static object CreateInstance(string typeName, object[] args, List<string> usings)
        {
            var type = ResolveType(typeName, usings);
            if (type == null) return null;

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

        /// <summary>
        /// 检查是否是 Unity 对象
        /// </summary>
        public static bool IsUnityObject(object obj)
        {
            return obj is UnityEngine.Object;
        }

        /// <summary>
        /// 检查标识符是否可能是命名空间前缀
        /// 命名空间通常以大写字母开头（如 UnityEngine, UnityEditor, System）
        /// 或者是已知的常见命名空间前缀
        /// </summary>
        public static bool IsPotentialNamespace(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            // 检查是否以大写字母开头（PascalCase，常见于命名空间）
            if (char.IsUpper(name[0]))
            {
                return true;
            }

            // 常见的命名空间前缀（可以扩展）
            var knownNamespacePrefixes = new HashSet<string>(StringComparer.Ordinal)
            {
                "UnityEngine", "UnityEditor", "UnityUse", "System", "Microsoft",
                "UnityEngine.ProBuilder", "UnityEngine.SceneManagement", "UnityEngine.UI"
            };

            return knownNamespacePrefixes.Contains(name);
        }

        /// <summary>
        /// 检查类型上是否存在指定名称的非公共成员（私有字段或属性）。
        /// 用于在成员访问失败时判断是否应报错而非静默返回 null。
        /// </summary>
        public static bool HasNonPublicMember(Type type, string memberName)
        {
            var nonPublicFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            return type.GetField(memberName, nonPublicFlags) != null
                || type.GetProperty(memberName, nonPublicFlags) != null;
        }
    }
}
