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
    internal static partial class ReflectionHelper
    {
        // 全名类型缓存（只缓存完全限定名）。非 readonly：AssemblyLoad 增量走 copy-on-write
        // 整体替换（见 OnAssemblyLoad）——读者无锁拿旧快照（完整一致），写者原子发布新引用
        private static Dictionary<string, Type> _fullNameCache = new Dictionary<string, Type>();

        // 短名索引（type.Name → 该短名的全部类型，List 保程序集扫描序 = first-match 语义）。
        // findType/FindTypesByShortName 的 O(1) 查询面（2026-11-17 run3d ISSUE-4.2：线性全扫
        // 实测 miss 494ms/次，agent 循环里反复查不存在的名字时累积成"超时"表象）
        private static Dictionary<string, List<Type>> _shortNameIndex = new Dictionary<string, List<Type>>();

        // 已解析类型缓存（用于缓存已解析的类型，包括泛型实例如 List&lt;string&gt;）
        private static readonly Dictionary<string, Type> _resolvedTypeCache = new Dictionary<string, Type>();

        // 全局命名空间类型短名缓存（Namespace == null 的类型，如用户项目里无 namespace 的 QuitButton）
        // 供 ResolveType 短名分支兜底查找，first-match-wins
        private static readonly Dictionary<string, Type> _globalTypeCache = new Dictionary<string, Type>();

        // 短名唯一后缀兜底的负缓存：扫描过且"无命中或命中多于一个"的短名。
        // 全名缓存条目可达十万级，失败路径若每次都线性扫描会拖慢错误脚本的执行
        private static readonly HashSet<string> _suffixNoUniqueMatchCache = new HashSet<string>();

        // 预加载标志
        private static bool _isPreloaded = false;

        // 成员缓存 (Type, MemberName) -> MemberInfo
        private static readonly Dictionary<(Type, string), PropertyInfo> _propertyCache = new Dictionary<(Type, string), PropertyInfo>();
        private static readonly Dictionary<(Type, string), FieldInfo> _fieldCache = new Dictionary<(Type, string), FieldInfo>();
        private static readonly Dictionary<(Type, string, int), MethodInfo> _methodCache = new Dictionary<(Type, string, int), MethodInfo>(); // int = param count

        // 扩展方法缓存 (targetType, methodName, argsCount, usings指纹, 泛型回填开关, 显式类型实参) -> MethodInfo。
        // usings 必须进键（2026-10-13 System.* 收敛暴露的既有缺陷）：解析受 using 门控，
        // 此前键不含 usings——带 using 的脚本解析成功后缓存，无 using 的脚本直接命中
        // 缓存绕过门控（.First() 在 System.Linq 退出默认导入后仍"幽灵可用"）。
        // 回填开关进键（2026-10 lambda 批次）：无显式类型实参的调用允许 object 回填兜底
        // （OrderBy 的 TKey 等），带显式实参的不允许——两种形态同键会互相污染。
        // 显式类型实参也进键（2026-10 存储支持批次）：Cast<GameObject>/Cast<string> 同名
        // 同形参，闭包不同
        private static readonly Dictionary<(Type, string, int, string, bool, string), MethodInfo> _extensionMethodCache = new Dictionary<(Type, string, int, string, bool, string), MethodInfo>();

        // using 依赖的解析结果缓存 (typeName, usings指纹) -> Type：ResolveType(name, usings)
        // 里 using 组合/后缀兜底的命中必须带 using 指纹进键（2026-10-14，同 _extensionMethodCache
        // 修过的同类洞）——核心短名表移除后解析结果随 using 变化，裸名键会让带 using 的脚本
        // 解析成功后污染后续无 using 脚本（Button 歧义被缓存绕过、using 门控失效）
        private static readonly Dictionary<(string, string), Type> _usingsResolvedCache =
            new Dictionary<(string, string), Type>();

        // 索引器缓存 (targetType, keyType) -> PropertyInfo：a[i] 反射兜底的重载选择结果
        // （value 可为 null = 探测过但无兼容索引器，负缓存，避免错误脚本重复扫描）
        private static readonly Dictionary<(Type, Type), PropertyInfo> _indexerCache = new Dictionary<(Type, Type), PropertyInfo>();

        // 缓存锁（用于线程安全）
        private static readonly object _cacheLock = new object();

        /// <summary>
        /// 标记对象，用于区分"成员未找到"和"成员值为 null"
        /// </summary>
        internal static readonly object MemberNotFound = new object();

        // 绑定标志
        private const BindingFlags MemberBindingFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        // C# 类型关键字别名映射（目标必须是全限定名：点分名直接命中全名缓存，
        // 确定性解析——2026-10-14 前映射到裸 "String"/"Int32" 等短名，靠核心短名表或
        // 唯一后缀兜底接住；删表后 "String" 的后缀匹配撞 UnityEditor.SerializedPropertyFilters+String
        // 嵌套枚举变歧义，`string x = "a";` 直接失败）
        private static readonly Dictionary<string, string> TypeAliases = new Dictionary<string, string>
        {
            { "int", "System.Int32" },
            { "float", "System.Single" },
            { "double", "System.Double" },
            { "bool", "System.Boolean" },
            { "string", "System.String" },
            { "object", "System.Object" },
            { "long", "System.Int64" },
            { "byte", "System.Byte" },
            { "short", "System.Int16" },
            { "char", "System.Char" },
            { "decimal", "System.Decimal" },
            { "uint", "System.UInt32" },
            { "ulong", "System.UInt64" },
            { "ushort", "System.UInt16" },
            { "sbyte", "System.SByte" },
            { "void", "System.Void" }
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
                        IndexTypeIntoCaches(type);
                        typeCount++;
                    }
                }
                catch
                {
                    // 忽略无法加载的程序集
                }
            }

            // Preload 之后新加载的程序集（getType("Type, AssemblyName") 的按名加载、插件
            // 程序集）走增量索引——原线性扫是每次实时的，索引化必须补这条尾巴才能等价
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoadIncremental;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoadIncremental;

            stopwatch.Stop();
            UnityEngine.Debug.Log($"[ReflectionHelper] Preloaded {typeCount} types in {stopwatch.ElapsedMilliseconds}ms");
        }

        /// <summary>单个类型进两个缓存（Preload 主线程直写；增量路径走 copy-on-write 副本）。</summary>
        private static void IndexTypeIntoCaches(Type type, Dictionary<string, Type> fullNameCache, Dictionary<string, List<Type>> shortNameIndex)
        {
            // 全名缓存：单值字典（全名精确查询的 first-match 语义，TryFindIndexed 的契约）。
            // 同全名的不同类型（见下）在此互相顶替——所以去重不能依赖它
            if (!string.IsNullOrEmpty(type.FullName))
            {
                fullNameCache[type.FullName] = type;
            }
            if (string.IsNullOrEmpty(type.Name))
            {
                return;
            }

            if (!shortNameIndex.TryGetValue(type.Name, out var list))
            {
                list = new List<Type>(1);
                shortNameIndex[type.Name] = list;
            }

            // 同一类型重复枚举去重（ShortNameSuffix 测试实证：TypeForwardedTo 让同一类型从
            // 多个程序的 GetTypes() 反复出现——原实现扫字典 key 天然去重，List 索引必须显式防）。
            // 判据是"列表里已有同一实例"，不是全名缓存命中（NU-65，2026-11-23 修正）：
            // 旧守卫 `fullNameCache[FullName] == type` 在"同全名的不同类型"下双向失效——
            // UnityEditor.SearchService.Scene 在 UnityEditor 与 UnityEditor.CoreModule 各有
            // 一个真实定义（TypeHandle 不同，非转发），两者轮流顶替全名缓存槽，守卫对两者
            // 都恒为 false，重复枚举时各进两次（索引 5 条 = 3 个类型 + 2 条重复）。
            // 必须按实例而非全名去重：同全名的不同类型是真歧义，按全名去重会把它吞成静默错绑
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == type)
                {
                    return;
                }
            }
            list.Add(type);
        }

        private static void IndexTypeIntoCaches(Type type)
        {
            IndexTypeIntoCaches(type, _fullNameCache, _shortNameIndex);

            // 全局命名空间类型：用短名建索引，供 ResolveType 兜底解析
            // （如用户项目里无 namespace 的 QuitButton，其 Name == FullName）。
            // 仅顶层类型（DeclaringType == null，2026-11-11 WaterTreatment/ASE 事故）：
            // 嵌套类型继承声明类型的 Namespace（全局类的嵌套类型 Namespace 也是 null），
            // 按短名入索引会让 ASE 的 WindowsUtil+Rect 以 "Rect" 抢在 using 组合之前
            // 静默压过 UnityEngine.Rect——裸名被劫持且 _resolvedTypeCache 污染全进程。
            // 嵌套类型经 "Parent.Nested" 全名或唯一后缀兜底（+短名边界）解析。
            if (type.Namespace == null && type.DeclaringType == null && !string.IsNullOrEmpty(type.Name))
            {
                // first-match-wins，不覆盖已存在的（与项目现有策略一致，不报歧义）
                if (!_globalTypeCache.ContainsKey(type.Name))
                {
                    _globalTypeCache[type.Name] = type;
                }
            }
        }

        /// <summary>
        /// AssemblyLoad 增量（可在任意线程触发）：copy-on-write——构建两个缓存的副本、
        /// 加入新程序集类型、原子替换引用。读者无锁拿旧快照（旧快照本身完整一致），
        /// 避免对解析热路径的 _fullNameCache 加锁。~45k 条目的字典复制在后台线程毫秒级。
        /// </summary>
        private static void OnAssemblyLoadIncremental(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                var fullNameCopy = new Dictionary<string, Type>(_fullNameCache);
                var shortNameCopy = new Dictionary<string, List<Type>>(_shortNameIndex.Count);
                foreach (var kv in _shortNameIndex)
                {
                    shortNameCopy[kv.Key] = new List<Type>(kv.Value);
                }
                foreach (var type in args.LoadedAssembly.GetTypes())
                {
                    IndexTypeIntoCaches(type, fullNameCopy, shortNameCopy);
                }
                _fullNameCache = fullNameCopy;
                _shortNameIndex = shortNameCopy;
            }
            catch
            {
                // 无法枚举类型的程序集：跳过增量（下一次域重载的 Preload 全量重建）
            }
        }

        /// <summary>
        /// 索引查询（findType/FindTypeInAssemblies 的统一入口，2026-11-17 索引化）：
        /// 全名精确优先，短名 first-match。懒触发 Preload（Player 侧无 InitializeOnLoad，
        /// 原线性扫描不依赖 Preload——索引版必须自举）。
        /// </summary>
        internal static bool TryFindIndexed(string typeName, out Type match)
        {
            match = null;
            if (string.IsNullOrEmpty(typeName)) return false;
            if (!_isPreloaded) PreloadAllTypes();
            if (_fullNameCache.TryGetValue(typeName, out var byFull)) { match = byFull; return true; }
            if (_shortNameIndex.TryGetValue(typeName, out var byShort) && byShort.Count > 0)
            {
                match = byShort[0];
                return true;
            }
            return false;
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
