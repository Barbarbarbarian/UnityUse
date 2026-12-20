using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnityUse.ScriptExecutor
{
    internal static partial class ReflectionHelper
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

            // 挂点 5:被拦类型实例的属性写(2026-10 P0-2)
            RuntimeTypeGuard.ThrowIfMemberWriteBlocked(target.GetType(), propertyName);

            // 委托封禁（2026-10）：真委托值写入对象成员/字段一律拒绝（事件订阅的底座）。
            // 对象初始化器 new X { Prop = f } 不走 AssignValue，这里是它的闸口
            if (value is Delegate)
                throw new ScriptRuntimeException(RuntimeTypeGuard.DelegateValueBlockedMessage(
                    "Storing into an object member",
                    "Event subscriptions would defer unchecked code past the sandbox. Keep the value in a " +
                    "script variable if you only need to inspect it (f.Method)."));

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
                    // NU-148：持久对象经裸反射写入（绕过 SerializedObject 的自动标脏）——
                    // 执行窗口记录，execute_* 响应披露"写了但 SaveAssets 不会存"
                    UnityUse.Editor.PersistentWriteTracker.RecordIfPersistent(setMethod?.IsStatic == true ? null : target);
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
                    // NU-148：同上——字段路径的裸反射写，持久目标入窗
                    UnityUse.Editor.PersistentWriteTracker.RecordIfPersistent(field.IsStatic ? null : target);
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

            // 反射调用兜底守卫（GameObject/Component 特判路径也会到达这里）。
            // 2026-09 能力分面：读侧放行，仅拦截写/任意调用
            ReflectionCallGuard.ThrowIfBlockedReflectionCall(target, methodName, 0, 0);

            var type = target.GetType();
            // 运行时类型守卫(2026-10 安全下沉):按运行时 Type 拦截危险能力面
            RuntimeTypeGuard.ThrowIfInstanceCallBlocked(type, methodName);
            // 装载面字符串参数嗅探(2026-10-23 第四轮):Xml/Data 家族带 URL/路径参数的调用在此收口
            RuntimeTypeGuard.ThrowIfLoaderStringBlocked(type, methodName, args);
            // Json.NET $type 激活封堵(2026-10-23 第五轮):带毒 settings 实参 / 投毒目标 Type
            RuntimeTypeGuard.ThrowIfJsonTypeActivationBlocked(type, methodName, args);
            // 资产写入面代码扩展嗅探(2026-10-24 P1):CreateAssetWithContent 植入可编译内容
            RuntimeTypeGuard.ThrowIfCodeAssetWriteBlocked(type, methodName, args);
            // 护栏配置的 EditorPrefs 键直写封堵(2026-10-24 第八轮)
            RuntimeTypeGuard.ThrowIfPrefsGuardrailWriteBlocked(type, methodName, args);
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

            // 缓存命中时验证参数类型兼容性（处理同参数数量不同类型的重载）。
            // 注意：这里必须用严格匹配（仅可赋值），不能用搜索阶段的数值/枚举宽松规则——
            // 否则 Echo(int) 的调用会复用缓存中的 Echo(float)（数值宽松），选错重载。
            if (method != null)
            {
                if (!IsCacheEntryValid(method, argTypes))
                {
                    method = null;
                }
            }

            // 缓存未命中或参数类型不匹配
            if (method == null)
            {

                // 查找方法：先精确个数匹配，再可选参数填充，最后 params 展开
                foreach (var allowParams in new[] { false, true })
                {
                    foreach (var m in type.GetMethods(MemberBindingFlags))
                    {
                        if (m.Name != methodName) continue;
                        if (IsParamsMethod(m) != allowParams) continue;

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

                    if (method != null) break;
                }

                // 宽松匹配：可选参数填充 / params 展开（含数值与枚举转换余地）。
                // 多个可转换候选时按亲和度评分取最优（Echo(3.14)：double→float 优于 double→int 截断）。
                if (method == null)
                {
                    foreach (var allowParams in new[] { false, true })
                    {
                        MethodInfo best = null;
                        var bestScore = int.MaxValue;
                        foreach (var m in type.GetMethods(MemberBindingFlags))
                        {
                            if (m.Name != methodName) continue;
                            if (IsParamsMethod(m) != allowParams) continue;
                            if (IsUnclosableGeneric(m, typeArgument)) continue;
                            if (!LambdaArgsFitMethod(m, args)) continue;
                            if (!IsMethodCompatible(m, argTypes)) continue;
                            var ps = m.GetParameters();
                            var fixedCount = allowParams ? ps.Length - 1 : ps.Length;
                            var score = MethodConversionScore(ps, argTypes, fixedCount);
                            if (score < bestScore) { bestScore = score; best = m; }
                        }

                        if (best != null) { method = best; break; }
                    }
                }

                // 如果没找到，尝试按参数数量匹配（依赖 ConvertValue 的转换能力）。
                // - lambda 实参的委托形参过滤（2026-10 lambda 批次）：Sort 的 IComparer/
                //   Comparison 同重载族里，脚本 lambda 只可能装进委托形参——按反射序盲选会
                //   撞上 IComparer 这种接口形参，ConvertValue 落到 ChangeType 报
                //   "Object must implement IConvertible"
                // - 开放泛型方法跳过：.NET LINQ 迭代器自带优化的泛型实例方法
                //   （WhereListIterator<T>.Select<TResult> 等），无显式类型实参时无法闭合，
                //   盲选会在 Invoke 处炸 "ContainsGenericParameters is true"——落到扩展
                //   方法路径解析才是正确归宿（2026-10 lambda 批次首踩，预存潜在缺陷）
                if (method == null)
                {
                    foreach (var m in type.GetMethods(MemberBindingFlags))
                    {
                        if (m.Name != methodName || m.GetParameters().Length != argCount) continue;
                        if (IsUnclosableGeneric(m, typeArgument)) continue;
                        if (!LambdaArgsFitMethod(m, args)) continue;
                        method = m;
                        break;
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
                // 尝试扩展方法（显式类型实参在场时禁用 object 回填兜底——显式实参优先填槽，
                // 见 FindExtensionMethod 的 TryMakeGenericMethodWithFill）
                method = FindExtensionMethod(type, methodName, argCount, usings,
                    allowObjectBackfill: string.IsNullOrEmpty(typeArgument), typeArgument: typeArgument);

                if (method == null)
                {
                    // 显式类型实参解析不了：先诊断实参（与静态侧 BuiltinFunctions.InvokeStaticMethod
                    // 对称，NU-98 残留）——"Method not found" 会把 agent 引向拼写/参数个数
                    var unresolvedTypeArg = FirstUnresolvedTypeArgument(typeArgument, usings);
                    if (unresolvedTypeArg != null)
                    {
                        throw new ScriptRuntimeException(
                            UnityMethodInvoker.BuildTypeNotFoundErrorMessage($"{type.Name}.{methodName}<T>", unresolvedTypeArg));
                    }

                    // LINQ 兜底指路（2026-10-13 System.* 收敛）：System.Linq 不再默认导入，
                    // 扩展方法解析受 using 门控——.First() 等忘写 using 时落进这里，
                    // 错误直接给正字法（最后一道网，静态 LINQ_MISSING_USING hint 是第一道）
                    if (IsLinqExtensionName(methodName) &&
                        (usings == null || !usings.Contains("System.Linq")) &&
                        typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
                    {
                        throw new ScriptRuntimeException(
                            $"Method not found: {type.Name}.{methodName}({argCount} args) — '{methodName}' is a LINQ extension method, " +
                            "and System.Linq is no longer default-imported. Fix: add 'using System.Linq;' at the top of the script.");
                    }

                    throw new ScriptRuntimeException(
                        DescribeMissingInstanceMethod(type, methodName, argCount, args, typeArgument));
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
                //（接收者有 ConvertExtensionReceiver 的专项翻译；其余实参同走 NU-120 诊断）
                var extParams = method.GetParameters();
                var extSite = new ArgSite(type, methodName, args);
                var extArgs = new object[extParams.Length];
                extArgs[0] = ConvertExtensionReceiver(target, method, extParams[0].ParameterType);
                for (int i = 1; i < extParams.Length; i++)
                {
                    extArgs[i] = i - 1 < args?.Length
                        ? ConvertScriptArg(extSite, args[i - 1], extParams[i].ParameterType, extParams[i], i - 1, isParamsElement: false)
                        : extParams[i].HasDefaultValue ? extParams[i].DefaultValue : null;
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

            // 转换参数（含 params 尾部打包）。逐实参走 ConvertScriptArg：转换失败时
            // 诊断点名实参槽位（NU-120），不再裸抛 ChangeType 的 IConvertible
            var methodParams = method.GetParameters();
            var argSite = new ArgSite(type, methodName, args);
            object[] convertedArgs;
            if (IsParamsMethod(method) && args != null && NeedsParamsPacking(methodParams, args))
            {
                var fixedCount = methodParams.Length - 1;
                var lastParam = methodParams[methodParams.Length - 1];
                var elementType = lastParam.ParameterType.GetElementType()!;
                var tail = Array.CreateInstance(elementType, args.Length - fixedCount);
                for (int i = fixedCount; i < args.Length; i++)
                    tail.SetValue(ConvertScriptArg(argSite, args[i], elementType, lastParam, i, isParamsElement: true), i - fixedCount);

                convertedArgs = new object[methodParams.Length];
                for (int i = 0; i < fixedCount; i++)
                    convertedArgs[i] = ConvertScriptArg(argSite, args[i], methodParams[i].ParameterType, methodParams[i], i, isParamsElement: false);
                convertedArgs[methodParams.Length - 1] = tail;
            }
            else
            {
                convertedArgs = new object[methodParams.Length];
                for (int i = 0; i < methodParams.Length; i++)
                {
                    convertedArgs[i] = i < args?.Length
                        ? ConvertScriptArg(argSite, args[i], methodParams[i].ParameterType, methodParams[i], i, isParamsElement: false)
                        : methodParams[i].HasDefaultValue ? methodParams[i].DefaultValue : null;
                }
            }

            return method.Invoke(method.IsStatic ? null : target, convertedArgs);
        }

        /// <summary>
        /// NU-120 实参转换诊断的调用点上下文：诊断的方法全名与候选重载清单都要它。
        /// 打包后单实参转换只剩槽位语义（site + 槽位 + 目标类型），不再九参平铺
        /// （Refrain long_params 裁决，2026-11-28）
        /// </summary>
        private sealed class ArgSite
        {
            public ArgSite(Type type, string methodName, object[] args)
            {
                Type = type;
                MethodName = methodName;
                Args = args ?? Array.Empty<object>();
            }

            public Type Type { get; }
            public string MethodName { get; }
            public object[] Args { get; }
        }

        /// <summary>
        /// 单实参转换（NU-120）：重载匹配全落空后的第三层兜底按参数个数盲选，转不动的
        /// 实参此前裸抛 Convert.ChangeType 的 InvalidCastException——"Object must implement
        /// IConvertible"，不带方法名/参数位/源与目标类型，agent 会先怀疑重载选错
        /// （BioMed 实测：把首参记错成 Mesh[] 后做了 3 轮探针才定位是自己记错 API）。
        /// 翻译成静态路径（BuiltinFunctions）同款诊断：点名方法、实参槽位、源与目标类型，
        /// 并列候选重载。只翻 InvalidCastException——本漏斗里的 ICE 都是实参转换失败；
        /// 其他异常类型语义不同（用户 op_Implicit 抛错等），原样上抛
        /// </summary>
        private static object ConvertScriptArg(
            ArgSite site, object value, Type targetType, ParameterInfo param, int argIndex, bool isParamsElement)
        {
            try
            {
                return ConvertValue(value, targetType);
            }
            catch (InvalidCastException)
            {
                throw ArgConversionDiagnostic(site, argIndex, param, targetType, isParamsElement);
            }
        }

        private static ScriptRuntimeException ArgConversionDiagnostic(
            ArgSite site, int argIndex, ParameterInfo param, Type targetType, bool isParamsElement)
        {
            var argSig = string.Join(", ", site.Args.Select(a => a?.GetType().Name ?? "null"));
            var slot = isParamsElement
                ? $"argument {argIndex + 1} (an element of params '{param.Name}')"
                : $"argument {argIndex + 1} ('{param.Name}')";
            var dest = isParamsElement ? "the params element type" : "parameter type";
            var sb = new System.Text.StringBuilder();
            sb.Append($"Cannot call {site.Type.FullName}.{site.MethodName}({argSig}): the method exists but {slot} " +
                      $"cannot convert to {dest} '{targetType.FullName ?? targetType.Name}'.");
            var overloadText = DescribeOverloads(site.Type, site.MethodName);
            if (overloadText.Length > 0) sb.Append(' ').Append(overloadText);
            return new ScriptRuntimeException(sb.ToString());
        }

        /// <summary>同方法名的候选重载清单（静态路径诊断的同款格式，封顶 8 条 + 溢出计数）；
        /// 无候选时返回空串。</summary>
        private static string DescribeOverloads(Type type, string methodName)
        {
            var overloads = type.GetMethods(MemberBindingFlags)
                .Where(m => m.Name == methodName)
                .Select(m => $"{methodName}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})")
                .ToList();
            if (overloads.Count == 0) return "";
            const int maxOverloads = 8;
            var text = "Available overloads: " + string.Join("; ", overloads.Take(maxOverloads));
            if (overloads.Count > maxOverloads) text += $"; (+{overloads.Count - maxOverloads} more)";
            return text + ".";
        }

        /// <summary>
        /// 扩展方法接收者到 this 形参的转换。显式类型实参把 TSource 定死之后，接收者的实际元素类型
        /// 可能对不上——最常见的是 `new[] { "a", "b" }`：UCMD 把它造成 object[]（C# 推断 string[]），
        /// `xs.Select&lt;string, int&gt;(...)` 的 this 是 IEnumerable&lt;string&gt;，裸 ConvertValue 落到
        /// ChangeType 抛 "Object must implement IConvertible"，看不出与类型实参的关系。只翻译这一种
        /// 裸异常：点名接收者与 this 形参，并提示声明元素类型。
        /// </summary>
        private static object ConvertExtensionReceiver(object target, MethodInfo method, Type thisParamType)
        {
            try
            {
                return ConvertValue(target, thisParamType);
            }
            catch (InvalidCastException ex) when (ex.Message.StartsWith("Object must implement IConvertible", StringComparison.Ordinal))
            {
                var typeArgs = method.IsGenericMethod
                    ? "<" + string.Join(", ", method.GetGenericArguments().Select(t => t.Name)) + ">"
                    : "";
                var message =
                    $"Cannot apply '{method.Name}{typeArgs}' to a value of type '{target.GetType()}': " +
                    $"the method's receiver parameter is '{thisParamType}'. " +
                    "Check the explicit type arguments against the element type of the sequence";
                if (target is Array array && array.GetType().GetElementType() == typeof(object))
                {
                    message += " — note that new[] { ... } is typed object[] by UCMD (C# infers the element type): " +
                               "declare it (new string[] { ... }) or use a List<T>";
                }
                throw new ScriptRuntimeException(message + ".");
            }
        }

        /// <summary>方法是否为 params 展开形式（末参数带 [ParamArray]）。</summary>
        private static bool IsParamsMethod(MethodInfo method)
        {
            var parameters = method.GetParameters();
            return parameters.Length > 0 &&
                   parameters[parameters.Length - 1].IsDefined(typeof(ParamArrayAttribute), false);
        }

        /// <summary>
        /// 实参是否需要打包成 params 数组：实参个数超过固定参数个数，
        /// 且末实参本身不是直接可赋给数组参数的数组（如 Split(new[]{','}) 无需打包）。
        /// </summary>
        private static bool NeedsParamsPacking(ParameterInfo[] methodParams, object[] args)
        {
            var fixedCount = methodParams.Length - 1;
            if (args.Length < methodParams.Length) return false;
            if (args.Length == methodParams.Length)
            {
                var lastArg = args[args.Length - 1];
                if (lastArg == null) return false; // null 直接作为数组实参
                if (methodParams[methodParams.Length - 1].ParameterType.IsAssignableFrom(lastArg.GetType()))
                    return false; // 实参本身就是目标数组类型
            }
            return args.Length > fixedCount;
        }

        /// <summary>
        /// 宽松的方法-实参兼容性判定：支持可选参数填充、params 展开，
        /// 以及数值间转换、字符串/整数到枚举的转换余地（与 ConvertValue 能力对齐）。
        /// </summary>
        private static bool IsMethodCompatible(MethodInfo method, Type[] argTypes)
        {
            var parameters = method.GetParameters();
            var isParams = IsParamsMethod(method);
            var fixedCount = isParams ? parameters.Length - 1 : parameters.Length;

            if (argTypes.Length < fixedCount)
            {
                // 实参少于固定参数：缺口必须全部由可选参数填充
                for (int i = argTypes.Length; i < fixedCount; i++)
                    if (!parameters[i].HasDefaultValue) return false;
            }
            else if (argTypes.Length > parameters.Length && !isParams)
            {
                return false;
            }

            // 固定参数逐个检查
            var checkCount = Math.Min(argTypes.Length, fixedCount);
            for (int i = 0; i < checkCount; i++)
            {
                if (!IsArgumentCompatible(parameters[i].ParameterType, argTypes[i])) return false;
            }

            // params 尾部实参：必须可赋给元素类型（整个数组直接传入的情形除外）
            if (isParams && argTypes.Length > fixedCount)
            {
                var arrayType = parameters[parameters.Length - 1].ParameterType;
                if (!(argTypes.Length == parameters.Length &&
                      argTypes[argTypes.Length - 1] != typeof(object) &&
                      arrayType.IsAssignableFrom(argTypes[argTypes.Length - 1])))
                {
                    var elementType = arrayType.GetElementType()!;
                    for (int i = fixedCount; i < argTypes.Length; i++)
                    {
                        if (!IsArgumentCompatible(elementType, argTypes[i])) return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// 缓存条目校验（严格版）：仅要求实参可赋值给形参，
        /// 但容忍可选参数填充与 params 展开的个数差异（不做数值/枚举宽松）。
        /// </summary>
        private static bool IsCacheEntryValid(MethodInfo method, Type[] argTypes)
        {
            var parameters = method.GetParameters();
            var isParams = IsParamsMethod(method);
            var fixedCount = isParams ? parameters.Length - 1 : parameters.Length;

            if (argTypes.Length < fixedCount)
            {
                for (int i = argTypes.Length; i < fixedCount; i++)
                    if (!parameters[i].HasDefaultValue) return false;
            }
            else if (argTypes.Length > parameters.Length && !isParams)
            {
                return false;
            }

            var checkCount = Math.Min(argTypes.Length, fixedCount);
            for (int i = 0; i < checkCount; i++)
            {
                if (argTypes[i] == typeof(object)) continue;
                if (!parameters[i].ParameterType.IsAssignableFrom(argTypes[i])) return false;
            }

            if (isParams && argTypes.Length > fixedCount)
            {
                var arrayType = parameters[parameters.Length - 1].ParameterType;
                if (!(argTypes.Length == parameters.Length &&
                      argTypes[argTypes.Length - 1] != typeof(object) &&
                      arrayType.IsAssignableFrom(argTypes[argTypes.Length - 1])))
                {
                    var elementType = arrayType.GetElementType()!;
                    for (int i = fixedCount; i < argTypes.Length; i++)
                    {
                        if (argTypes[i] == typeof(object)) continue;
                        if (!elementType.IsAssignableFrom(argTypes[i])) return false;
                    }
                }
            }

            return true;
        }

        /// <summary>单个实参与形参的宽松兼容：可赋值，或数值间/到枚举的可转换。</summary>
        private static bool IsArgumentCompatible(Type paramType, Type argType)
        {
            if (argType == typeof(object)) return true; // null 实参，类型未知，放行
            if (paramType.IsAssignableFrom(argType)) return true;
            if (IsNumericTypeOrChar(paramType) && IsNumericTypeOrChar(argType)) return true;
            if (paramType.IsEnum && (argType == typeof(string) || IsNumericTypeOrChar(argType))) return true;
            return false;
        }

        /// <summary>
        /// 找与键类型兼容的单参公共实例索引器（a[i] 的自定义 this[] 反射兜底）。
        /// 多个重载兼容时取"参数类型最派生"者：JObject 同时有 Item[object]/Item[string]，
        /// string 键必须选 Item[string] 而非先扫到的 Item[object]（走错重载会在
        /// object 键语义下查错 bucket）。返回 null 表示该键类型无可用索引器。
        /// </summary>
        public static PropertyInfo FindIndexerProperty(Type targetType, Type keyType)
        {
            var cacheKey = (targetType, keyType);
            lock (_cacheLock)
            {
                if (_indexerCache.TryGetValue(cacheKey, out var cached))
                    return cached;
            }

            PropertyInfo best = null;
            Type bestParamType = null;
            foreach (var prop in targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var parameters = prop.GetIndexParameters();
                if (parameters.Length != 1) continue;
                var paramType = parameters[0].ParameterType;
                if (!IsArgumentCompatible(paramType, keyType)) continue;

                // 语法上 IndexerExpression 只有一个下标表达式，多参/多维索引器天然不在选择范围
                if (best == null || (bestParamType != paramType && bestParamType.IsAssignableFrom(paramType)))
                {
                    best = prop;
                    bestParamType = paramType;
                }
            }

            lock (_cacheLock)
            {
                _indexerCache[cacheKey] = best;
            }
            return best;
        }

        /// <summary>
        /// 数值转换亲和度评分（2026-09 float-literal 批次，越小越优先）：
        /// 无后缀小数字面量改为 double 后，多个数值重载同时"可转换"时不能按声明序抢跑——
        /// Echo(3.14) 必须选 Echo(float) 而非声明在前的 Echo(int)（截断 + 精度丢失）。
        /// 0=同型；1=整数→浮点（宽化）；2=同族窄化（double→float / long→int）；
        /// 3=浮点→整数（跨族窄化，截断风险最高）。
        /// </summary>
        internal static int NumericConversionPenalty(Type paramType, Type argType)
        {
            if (paramType == argType) return 0;
            bool paramFloat = IsFloatingNumeric(paramType);
            bool argFloat = IsFloatingNumeric(argType);
            if (paramFloat && argFloat) return 2;
            if (!paramFloat && !argFloat) return 2;
            if (argFloat) return 3;
            return 1;
        }

        private static bool IsFloatingNumeric(Type t)
            => t == typeof(float) || t == typeof(double) || t == typeof(decimal);

        /// <summary>重载总分：兼容的候选里挑总分最小者。非数值兼容项计 1 分。</summary>
        private static int MethodConversionScore(ParameterInfo[] parameters, Type[] argTypes, int fixedCount)
        {
            var score = 0;
            var checkCount = Math.Min(argTypes.Length, fixedCount);
            for (int i = 0; i < checkCount; i++)
            {
                var argType = argTypes[i];
                var paramType = parameters[i].ParameterType;
                if (argType == typeof(object) || paramType.IsAssignableFrom(argType)) continue;
                if (IsNumericTypeOrChar(paramType) && IsNumericTypeOrChar(argType))
                    score += NumericConversionPenalty(paramType, argType);
                else
                    score += 1;
            }
            return score;
        }

        /// <summary>
        /// 数值基元判定(11 种,不含 char)——全程序集唯一权威实现。此前三份分叉:
        /// BuiltinFunctions.MethodResolution 一份(11 型)、本类一份(12 型,方法绑定
        /// 计分含 char)、IsNumericTypeCode 用 TypeCode 区间又一份(SByte..Decimal =
        /// 同 11 型)——Refrain t4 三胞胎,数值语义修复只会落到其中一份,即合并动机。
        /// 需要含 char 的方法绑定计分场景用 <see cref="IsNumericTypeOrChar"/>。
        /// </summary>
        internal static bool IsNumericType(Type t) =>
            t == typeof(int) || t == typeof(long) || t == typeof(float) || t == typeof(double)
            || t == typeof(short) || t == typeof(byte) || t == typeof(uint) || t == typeof(ulong)
            || t == typeof(ushort) || t == typeof(sbyte) || t == typeof(decimal);

        /// <summary>方法绑定实参计分的放宽形态:数值基元 + char(char 实参到数值形参的
        /// 历史兼容,仅 MemberAccess 的兼容判定与计分路径使用)。</summary>
        internal static bool IsNumericTypeOrChar(Type t) => IsNumericType(t) || t == typeof(char);

        /// <summary>
        /// 在 using 命名空间中搜索扩展方法
        /// 支持泛型扩展方法的类型推断（如 LINQ 的 Where、Select 等）
        /// </summary>
        /// <summary>LINQ 扩展方法名集合（无参形态 + 常用带参形态的名字部分）——方法未找到错误的兜底指路用。</summary>
        private static readonly HashSet<string> LinqExtensionNames = new HashSet<string>
        {
            "First", "Last", "Reverse", "OrderBy", "OrderByDescending", "Any", "All",
            "Sum", "Max", "Min", "Average", "Distinct", "ToList", "ToArray", "Count",
            "Select", "Where", "Skip", "Take"
        };

        private static bool IsLinqExtensionName(string methodName) =>
            LinqExtensionNames.Contains(methodName);

        private static MethodInfo FindExtensionMethod(Type targetType, string methodName, int argCount,
            List<string> usings, bool allowObjectBackfill, string typeArgument = null)
        {
            if (usings == null || usings.Count == 0) return null;

            // usings 指纹 + 回填开关 + 显式类型实参进缓存键（见 _extensionMethodCache 声明处注释）
            var cacheKey = (targetType, methodName, argCount, string.Join("|", usings), allowObjectBackfill, typeArgument ?? "");
            lock (_cacheLock)
            {
                if (_extensionMethodCache.TryGetValue(cacheKey, out var cached))
                    return cached;
            }

            // 泛型回填兜底命中（严格推断全败后才返回，见循环内注释）
            MethodInfo fallbackConstructed = null;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var type in assembly.GetTypes())
                    {
                        // 跳过非静态类
                        if (!type.IsSealed || type.IsGenericType || !type.IsAbstract) continue;

                        // 检查类是否在 using 的命名空间中。
                        // 精确匹配（与 C# 一致：using 不递归导入子命名空间）——
                        // 2026-10-14 前是前缀匹配（using X 连带 X.* 子树扩展可见），实测子树里
                        // 只有 Unity 内部设施（PackageManager.UI.Internal.* / Experimental.Animations.*
                        // 等 71 个类），却让默认导入 System 时漏出整个 System.* 扩展面
                        // （System.Linq 免 using 可用，冲垮 LINQ 显式 using 契约）——改为精确
                        if (type.Namespace == null) continue;
                        bool inUsings = false;
                        foreach (var ns in usings)
                        {
                            if (type.Namespace == ns)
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
                            if (constructed == null)
                            {
                                // 泛型回填兜底（2026-10 lambda 批次）：严格推断失败的候选——缺失泛型
                                // 参数若只出现在非 this 形参的类型图里（OrderBy 的 TKey、Select 的
                                // TResult：实参是脚本 lambda，无静态类型可推），用 object 回填再试一轮。
                                // 仅在无严格命中时启用（fallback 延迟到循环外才返回），现有解析行为
                                // 零变化。显式类型实参在场时（2026-10 存储支持批次）：实参填第一个
                                // 缺失槽（Cast<T>/OfType<T> 的 T 只活在返回类型，参数图守卫不适用
                                //——用户意图无条件生效），其余缺失槽仍走 object 回填守卫
                                if (fallbackConstructed == null &&
                                    (allowObjectBackfill || !string.IsNullOrEmpty(typeArgument)))
                                    fallbackConstructed = TryMakeGenericMethodWithFill(method, thisParamType, targetType, typeArgument, usings);
                                continue;
                            }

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

            // 泛型回填兜底：无严格命中时才返回（两遍策略的第二遍）
            if (fallbackConstructed != null)
            {
                lock (_cacheLock)
                {
                    _extensionMethodCache[cacheKey] = fallbackConstructed;
                }
                return fallbackConstructed;
            }

            // 缓存未找到的结果（使用 null 标记避免重复扫描）
            lock (_cacheLock)
            {
                _extensionMethodCache[cacheKey] = null;
            }

            return null;
        }

        /// <summary>
        /// 泛型回填版推断（2026-10 lambda 批次）：与 TryMakeGenericMethod 同，但缺失泛型参数被补齐。
        /// 两个补齐源：(1) 显式类型实参（&lt;typeparam name="T"/&gt; 调用形态）——实参个数等于泛型参数
        /// 个数时按声明序全量填充（C# 形态 Select&lt;string,int&gt;），否则填第一个缺失槽（UCMD 宽松形态
        /// Cast&lt;T&gt;/OfType&lt;T&gt;/Select&lt;int&gt;）。显式实参优先于从 this 推断的结果，用户意图
        /// 无条件生效（Cast&lt;T&gt;/OfType&lt;T&gt; 的 T 只活在返回类型，参数图守卫不适用）；
        /// (2) 其余缺失槽用 object 回填，守卫：只回填出现在非 this 形参类型图里的泛型参数
        /// （OrderBy 的 TKey、Select 的 TResult——用户经 lambda 实参表达意图，动态求值可比）；
        /// 只活在 receiver/返回类型里的参数不回填。
        /// this 形参兼容性由从 this 的推断结果裁决（开放泛型与非泛型一视同仁，见方法内注释）。
        /// </summary>
        private static MethodInfo TryMakeGenericMethodWithFill(MethodInfo genericMethod, Type thisParamType,
            Type targetType, string typeArgument, List<string> usings)
        {
            var genericArgs = genericMethod.GetGenericArguments();
            var inferred = new Type[genericArgs.Length];

            // this 形参的兼容性统一交给推断结果裁决：openType 非泛型时 InferGenericArgs 就是
            // IsAssignableFrom（Cast<T>/OfType<T> 的 this 是非泛型 IEnumerable，显式实参路径照走；
            // ParallelEnumerable.Cast 的 receiver 是 ParallelQuery，守卫仍在——不复核会让它先于
            // Enumerable.Cast 命中，ConvertValue(Int32[]→ParallelQuery) 炸 "Object must implement
            // IConvertible"），开放泛型时推断成功即兼容。此前另有一道独立的
            // `!thisParamType.IsAssignableFrom(targetType)` 守卫，对开放泛型 this（Select/OrderBy 的
            // IEnumerable<TSource>）恒为假——显式类型实参在场时整族被挡成 Method not found（NU-101）
            if (!InferGenericArgs(thisParamType, targetType, genericArgs, inferred))
                return null;

            var parameters = genericMethod.GetParameters();
            var anyFilled = false;

            // 显式类型实参（解析失败 = 整体放弃，让上层走 method-not-found 报错）
            if (!string.IsNullOrEmpty(typeArgument))
            {
                var explicitTypes = new List<Type>();
                foreach (var part in SplitAtTopLevelCommas(typeArgument, 0, typeArgument.Length))
                {
                    var explicitType = ResolveType(part, usings);
                    if (explicitType == null) return null;
                    explicitTypes.Add(explicitType);
                }
                if (explicitTypes.Count > inferred.Length) return null;

                if (explicitTypes.Count == inferred.Length)
                {
                    // 完整实参表（C# 形态 Select<TSource,TResult>）：按声明序全量填充——
                    // 显式实参优先于从 this 推断的结果（C# 语义），与 source 冲突时由 Invoke 报类型不匹配
                    for (int i = 0; i < inferred.Length; i++)
                        inferred[i] = explicitTypes[i];
                }
                else
                {
                    // 部分实参（UCMD 宽松形态 Select<int>）：填第一个缺失槽
                    for (int i = 0; i < inferred.Length; i++)
                    {
                        if (inferred[i] != null) continue;
                        inferred[i] = explicitTypes[0];
                        break;
                    }
                }
                anyFilled = true;
            }

            for (int i = 0; i < inferred.Length; i++)
            {
                if (inferred[i] != null) continue;

                bool inParamGraph = false;
                for (int p = 1; p < parameters.Length; p++)
                {
                    if (TypeGraphContainsGenericParam(parameters[p].ParameterType, genericArgs[i].Name))
                    {
                        inParamGraph = true;
                        break;
                    }
                }
                if (!inParamGraph) return null;

                inferred[i] = typeof(object);
                anyFilled = true;
            }
            if (!anyFilled) return null;

            try
            {
                return genericMethod.MakeGenericMethod(inferred);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>类型图（含泛型实参、数组元素）里是否出现指定名字的泛型参数。</summary>
        private static bool TypeGraphContainsGenericParam(Type type, string genericParamName)
        {
            if (type.IsGenericParameter) return type.Name == genericParamName;
            if (type.IsGenericType)
            {
                foreach (var arg in type.GetGenericArguments())
                    if (TypeGraphContainsGenericParam(arg, genericParamName))
                        return true;
            }
            if (type.IsArray && type.HasElementType)
                return TypeGraphContainsGenericParam(type.GetElementType(), genericParamName);
            return false;
        }

        /// <summary>
        /// 泛型方法定义且无显式类型实参可闭合——选中也只会带开放泛型参数进 Invoke
        /// （"ContainsGenericParameters is true"）。
        /// </summary>
        private static bool IsUnclosableGeneric(MethodInfo m, string typeArgument) =>
            m.IsGenericMethodDefinition && string.IsNullOrEmpty(typeArgument);

        /// <summary>
        /// 实例方法"找不到"的文案。基线是拼写/参数个数提示；类型上存在同名泛型定义时换成定向指引
        ///（NU-92，与静态侧的 "type inference could not fill &lt;T&gt;" 对称）：UCMD 不为泛型
        /// 实例方法推断类型实参——无显式实参时三遍匹配全部跳过它（IsUnclosableGeneric），
        /// 基线文案会把 agent 引向拼写/参数个数（BioMed 实测：浪费一轮）。候选的形参里有脚本
        /// lambda 装不进的委托类型时把话说全：写了显式实参也过不了参数转换，直接指路。
        /// 纯函数（只读反射元数据），便于直接测试。
        /// </summary>
        internal static string DescribeMissingInstanceMethod(
            Type type, string methodName, int argCount, object[] args, string typeArgument)
        {
            args = args ?? Array.Empty<object>();
            var candidates = type.GetMethods(MemberBindingFlags)
                .Where(m => m.Name == methodName && m.IsGenericMethodDefinition)
                .ToArray();
            if (candidates.Length == 0)
            {
                return $"Method not found: {type.Name}.{methodName}({argCount} args). " +
                       $"Tip: check the method name spelling and argument count (the method must be public). " +
                       $"List candidate methods via listTypesInAssembly / reflection or consult the type's API documentation.";
            }

            var message = $"Method not found: {type.Name}.{methodName}({argCount} args) — '{methodName}' is a generic method: " +
                          string.Join("; ", candidates.Select(m =>
                              $"{m.Name}<{string.Join(", ", m.GetGenericArguments().Select(g => g.Name))}>(" +
                              string.Join(", ", m.GetParameters().Select(p => PrettyTypeName(p.ParameterType))) + ")")) +
                          ".";
            if (string.IsNullOrEmpty(typeArgument))
            {
                message += " UCMD does not infer type arguments for generic instance methods — pass them explicitly " +
                           $"(e.g. {methodName}<ConcreteType>(...)); the signature above names the type parameters to fill.";
            }

            // lambda 实参对不上委托白名单：即便类型实参写对了，参数转换那一关也过不了
            var blocked = new List<string>();
            foreach (var m in candidates)
            {
                var ps = m.GetParameters();
                if (ps.Length != args.Length) continue;
                for (var i = 0; i < ps.Length; i++)
                {
                    var pt = ps[i].ParameterType;
                    if (args[i] is ScriptLambda && typeof(Delegate).IsAssignableFrom(pt) &&
                        !ScriptLambda.IsWhitelistedDelegate(pt) && !blocked.Contains(PrettyTypeName(pt)))
                        blocked.Add(PrettyTypeName(pt));
                }
            }
            if (blocked.Count > 0)
            {
                message += " Note: its parameter is a " + string.Join(" / ", blocked) + " delegate — script lambdas convert only " +
                           "to Func/Action/Predicate/Comparison/Converter, so this method cannot take a lambda even with the " +
                           "type argument given. Use 'using System.Linq;' + Select(...).ToList() or a foreach loop instead.";
            }
            return message;
        }

        /// <summary>可读的类型名：泛型参数按名（TOutput），构造泛型按 C# 形态（Converter&lt;String, TOutput&gt;）。</summary>
        private static string PrettyTypeName(Type t)
        {
            if (t.IsGenericParameter) return t.Name;
            if (!t.IsGenericType) return t.Name;
            var name = t.Name.Contains("`") ? t.Name.Substring(0, t.Name.IndexOf("`", StringComparison.Ordinal)) : t.Name;
            return name + "<" + string.Join(", ", t.GetGenericArguments().Select(PrettyTypeName)) + ">";
        }

        /// <summary>
        /// 脚本 lambda 实参只能装进委托形参（ConvertValue 对 ScriptLambda 的唯一转换路径）——
        /// 含 lambda 实参的调用在候选过滤处排除非委托形参的重载，Sort(IComparer) 不再抢在
        /// Sort(Comparison) 前面被按反射序盲选
        /// </summary>
        private static bool LambdaArgsFitMethod(MethodInfo m, object[] args)
        {
            if (args == null) return true;
            var ps = m.GetParameters();
            for (int i = 0; i < ps.Length && i < args.Length; i++)
            {
                if (args[i] is ScriptLambda && !typeof(Delegate).IsAssignableFrom(ps[i].ParameterType))
                    return false;
            }
            return true;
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
            // 运行时类型守卫(2026-10 安全下沉):new 表达式与构造调用统一在此拦截
            // (System.IO 实例面、逃逸原语类型及其继承族)
            RuntimeTypeGuard.ThrowIfInstantiationBlocked(type);

            // 无参构造
            if (args == null || args.Length == 0)
            {
                return Activator.CreateInstance(type);
            }

            var constructors = type.GetConstructors();
            var sameArity = Array.FindAll(constructors, c => c.GetParameters().Length == args.Length);

            // 两轮绑定（2026-11-11 WaterTreatment 事故）：严格轮优先，宽松轮兜底——
            // Texture2D 在 2022.3 有三个 4 参构造（TextureFormat/DefaultFormat/GraphicsFormat 系），
            // 宽松 ConvertValue 曾把 TextureFormat.RGBA32(4) 按值转成 DefaultFormat(4)、false 转成
            // TextureCreationFlags(0)，反射顺序第一个 (int,int,DefaultFormat,TextureCreationFlags)
            // 被错绑——纹理格式全错。严格轮先走，正解 (int,int,TextureFormat,bool) 不再依赖反射顺序。
            var bound = BindConstructorExact(type, args, sameArity)
                        ?? BindConstructorConverted(type, args, sameArity);
            if (bound != null)
            {
                LogSelectedConstructor(type, bound.Value.Constructor, sameArity, bound.Value.Strict);
                return bound.Value.Constructor.Invoke(bound.Value.Args);
            }

            throw new ScriptRuntimeException(
                $"No matching constructor for '{type.Name}' with {args.Length} argument(s). Available: " +
                string.Join("; ", constructors.Select(c =>
                    $"{type.Name}({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name))})")));
        }

        /// <summary>构造绑定结果（两轮制：Strict 标记命中轮次，供诊断日志）。</summary>
        private static (ConstructorInfo Constructor, object[] Args, bool Strict)? BindConstructorExact(
            Type type, object[] args, ConstructorInfo[] sameArity)
        {
            foreach (var ctor in sameArity)
            {
                var parameters = ctor.GetParameters();
                var match = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (args[i] == null || !parameters[i].ParameterType.IsInstanceOfType(args[i]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return (ctor, (object[])args.Clone(), Strict: true);
            }
            return null;
        }

        /// <summary>宽松轮：逐参 ConvertValue（数值提升/字面量转换等既有语义）。</summary>
        private static (ConstructorInfo Constructor, object[] Args, bool Strict)? BindConstructorConverted(
            Type type, object[] args, ConstructorInfo[] sameArity)
        {
            foreach (var ctor in sameArity)
            {
                var parameters = ctor.GetParameters();
                var convertedArgs = new object[args.Length];
                var match = true;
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
                if (match) return (ctor, convertedArgs, Strict: false);
            }
            return null;
        }

        /// <summary>
        /// 构造选择诊断（2026-11-11 WaterTreatment 事故）：同元数构造 ≥2（歧义形状）时
        /// 打印选中的签名与轮次——多原生重载类型（Texture2D 等）错绑时一眼可见。
        /// 唯一构造不打（噪音无信息）。
        /// </summary>
        private static void LogSelectedConstructor(Type type, ConstructorInfo ctor, ConstructorInfo[] sameArity, bool strict)
        {
            if (sameArity.Length < 2) return;
            var sig = string.Join(", ", ctor.GetParameters().Select(p => p.ParameterType.Name));
            UnityEngine.Debug.Log($"[UCMD] new {type.Name}({sig}) [{(strict ? "exact" : "converted")} match, {sameArity.Length} same-arity ctors]");
        }

        /// <summary>
        /// 转换值到目标类型
        /// </summary>
        public static object ConvertValue(object value, Type targetType)
        {
            if (value == null) return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

            // 脚本 lambda → 真委托（2026-10 lambda 批次）：实例/扩展/构造/静态/indexer/属性写
            // 的全部实参装配都汇入本漏斗，单点挂载全路径生效。委托形状白名单与闭包语义见
            // ScriptLambda——LINQ 谓词/选择器/Sort 比较器经此变为强类型委托
            if (typeof(Delegate).IsAssignableFrom(targetType) && value is ScriptLambda lambda)
                return lambda.ToDelegate(targetType);

            // 静态成员引用（如 PrefabUnpackMode.Complete）：先解析为实际运行时值（枚举常量/const/静态字段/属性），
            // 再递归转换。这是实例方法/构造函数/属性赋值/FindBestMethod 策略3 的共同漏斗——
            // 不在这里收口，SMR 会一路漏到 MethodInfo.Invoke 触发
            // "Object of type 'StaticMemberReference' cannot be converted to type 'X'"。
            // 解析出的值不会再是 SMR（字段/属性读取返回的是真实值），递归一层即止。
            if (value is StaticMemberReference smr && TryResolveStaticMemberValue(smr, out var smrValue))
            {
                return ConvertValue(smrValue, targetType);
            }

            var sourceType = value.GetType();

            if (targetType.IsAssignableFrom(sourceType))
            {
                return value;
            }

            // 枚举源 → 数值目标（2026-09 转换批次，宽松规则）：int 参数的 API 接收枚举值
            // （layer/mask 形态）。C# 中这是显式转换，binder 放宽为可用；经 IConvertible 走底层值。
            if (sourceType.IsEnum && IsNumericTypeCode(targetType))
            {
                try { return Convert.ChangeType(value, targetType); }
                catch { /* 底层不兼容，继续走后面的路径 */ }
            }

            // 用户定义隐式转换（2026-09 转换批次）：LayerMask→int、Vector2→Vector3 等 op_Implicit，
            // 定义在源或目标类型上（C# 规则）。单跳——不与数值提升链式组合。
            var implicitOp = FindConversionOperator(sourceType, targetType, explicitOnly: false);
            if (implicitOp != null)
            {
                return implicitOp.Invoke(null, new[] { value });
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

                // 底层值兜底仅接受整型族（byte/short/uint/ulong 等）。C# 语义里枚举间与
                // bool/浮点→枚举都不存在隐式转换，此前无卫兵的 ChangeType 兜底曾让
                // TextureFormat.RGBA32(4) 按值滑进 DefaultFormat(4)、false→0 滑进
                // TextureCreationFlags(0)——多原生重载类型（Texture2D）被静默错绑
                // （2026-11-11 WaterTreatment 事故，绑定器两轮制为第二道防线）
                if (value is byte || value is sbyte || value is short || value is ushort ||
                    value is uint || value is ulong || value is char)
                {
                    var underlyingType = Enum.GetUnderlyingType(targetType);
                    var convertedValue = Convert.ChangeType(value, underlyingType);
                    return Enum.ToObject(targetType, convertedValue);
                }

                throw new InvalidCastException(
                    $"cannot convert {sourceType.Name} to enum {targetType.Name} (only same enum, " +
                    $"integer, or name string is accepted; cross-enum/bool/float would silently pick the wrong value)");
            }

            // 基本类型转换
            return Convert.ChangeType(value, targetType);
        }

        /// <summary>
        /// 将静态成员引用（Type.Member 形式、求值阶段未读出值的占位）解析为运行时值。
        /// 覆盖：枚举常量（PrefabUnpackMode.Complete）、const、静态字段、静态属性。
        /// 成员名实际是方法时（方法组）返回 false——交由方法绑定处理。
        /// 读静态字段/属性/枚举常量是安全操作（不触发反射写），沙箱允许。
        /// </summary>
        public static bool TryResolveStaticMemberValue(StaticMemberReference smr, out object value)
        {
            value = null;
            if (smr == null) return false;
            var type = smr.Type;
            var memberName = smr.MemberName;
            if (type == null || string.IsNullOrEmpty(memberName)) return false;

            // 枚举：直接 Enum.Parse（大小写不敏感），不依赖 GetField。
            // 绑定阶段的兜底：若求值阶段因某种路径仍产出枚举 SMR，这里能稳定解析。
            // （实战根因复盘：PrefabUnpackMode.Complete 报 SMR 是因为成员名拼错——实为 Completely，
            // GetField 正确返回 null；现在 member access 阶段对不存在的枚举成员直接报清晰错误。）
            if (type.IsEnum)
            {
                return TryParseEnumValue(type, memberName, out value);
            }

            var field = type.GetField(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field != null)
            {
                value = field.GetValue(null);
                return true;
            }

            var prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (prop != null)
            {
                value = prop.GetValue(null);
                return true;
            }

            return false;
        }

        /// <summary>
        /// 解析枚举成员名为枚举值（Enum.Parse，大小写不敏感）。失败返回 false。
        /// </summary>
        public static bool TryParseEnumValue(Type enumType, string memberName, out object value)
        {
            value = null;
            if (enumType == null || !enumType.IsEnum || string.IsNullOrEmpty(memberName)) return false;
            try
            {
                value = Enum.Parse(enumType, memberName, ignoreCase: true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 数值类型判定（2026-09 转换批次）：SByte..Decimal 的 TypeCode 连续区间，
        /// 排除 bool(3) 与 char(4)。Refrain t4 三胞胎合并（2026-10）：该区间与
        /// <see cref="IsNumericType"/> 的 11 型显式清单等价，转发唯一实现。
        /// </summary>
        internal static bool IsNumericTypeCode(Type type) => IsNumericType(type);

        /// <summary>
        /// 查找 source→target 的用户定义转换运算符（2026-09 转换批次）。
        /// C# 规则：运算符必须定义在 source 或 target 类型上，返回类型精确等于 target，
        /// 参数类型可接受 source。explicitOnly=false 时仅接受 op_Implicit（binder 隐式匹配用）；
        /// true 时 op_Implicit 优先、op_Explicit 兜底（cast 语法两者皆合法）。
        /// </summary>
        public static MethodInfo FindConversionOperator(Type sourceType, Type targetType, bool explicitOnly)
        {
            if (sourceType == null || targetType == null) return null;

            foreach (var declaring in new[] { sourceType, targetType })
            {
                MethodInfo implicitOp = null;
                MethodInfo explicitOp = null;
                foreach (var m in declaring.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.ReturnType != targetType) continue;
                    var ps = m.GetParameters();
                    if (ps.Length != 1 || !ps[0].ParameterType.IsAssignableFrom(sourceType)) continue;

                    if (m.Name == "op_Implicit") { implicitOp = m; break; }
                    if (m.Name == "op_Explicit" && explicitOp == null) { explicitOp = m; }
                }
                if (implicitOp != null) return implicitOp;
                if (explicitOnly && explicitOp != null) return explicitOp;
            }

            return null;
        }
    }
}