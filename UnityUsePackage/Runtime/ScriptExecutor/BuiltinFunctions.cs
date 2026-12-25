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
    internal static partial class BuiltinFunctions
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
#else
            // 运行时模式：无选中物体
            GameObject selectedObject = null;
#endif

            // 预定义变量
            context.BuiltinVariables["transform"] = selectedObject?.transform;
            context.BuiltinVariables["gameObject"] = selectedObject;
            // Debug.Log/LogWarning/LogError 的双写行为已迁移到 InvokeDebugMethod 拦截
            // （BuiltinFunctions.Runtime.cs），DebugWrapper 于 2026-08 删除——Debug 走 TypeReference，
            // 全成员（LogFormat/Assert/Break...）恢复可用。Time/Input/Vector3/Vector2/Quaternion/
            // Color/PrimitiveType/Selection/Physics 的纯转发 wrapper 同批删除
            // （这些类型经默认导入 UnityEngine / 唯一后缀兜底解析）。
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
        /// 输出变量值
        /// </summary>
        private static object DumpVariables(ExecutionContext context, object[] args, string[] argNames)
        {
            var output = new System.Text.StringBuilder();
            output.AppendLine("--- Dump ---");

            // 输出代码上下文
            var codeContext = context.GetCodeContext(context.CurrentLine);
            if (codeContext != null)
            {
                output.AppendLine(codeContext);
            }

            if (args == null || args.Length == 0)
            {
                // dump() 无参数：输出所有变量
                output.AppendLine(GenerateVariableDump(context));
                output.AppendLine("=== Built-in Variables ===");
                if (context.BuiltinVariables.Count > 0)
                {
                    foreach (var kvp in context.BuiltinVariables)
                    {
                        output.AppendLine($"  {kvp.Key} = {FormatValue(kvp.Value)}");
                    }
                }
            }
            else
            {
                // dump(expr, ...) 一个或多个参数：输出值
                for (int i = 0; i < args.Length; i++)
                {
                    var name = argNames != null && i < argNames.Length && argNames[i] != null
                        ? argNames[i] : null;
                    if (name != null)
                        output.Append($"{name} = ");
                    output.Append(FormatValueDetailed(args[i]));
                    if (i < args.Length - 1)
                        output.AppendLine();
                }
            }

            output.AppendLine();
            output.Append("--- End Dump ---");
            context.AddOutput(output.ToString());
            return null;
        }

        /// <summary>
        /// 格式化值为详细输出（含类型信息和成员列表）
        /// </summary>
        private static string FormatValueDetailed(object value)
        {
            if (value == null) return "null";

            // Unity fake-null（2026-11-17 run3e ISSUE-3 文案修正）：GetComponent 未命中与
            // 真销毁都走 Unity 重载 ==null——旧文案 "(Light destroyed)" 误导 agent 以为
            // "组件存在但已销毁"，实际九成是 GO 上根本没有该组件
            if (value is UnityEngine.Object unityObj && unityObj == null)
                return $"null ({value.GetType().Name} missing-or-destroyed — GetComponent returns " +
                       "this placeholder when the object lacks the component)";

            var type = value.GetType();

            // 原始类型直接输出
            if (type.IsPrimitive || value is string || value is decimal)
                return FormatValue(value);

            // Unity 值类型
            if (value is Vector3 || value is Vector2 || value is Quaternion || value is Color)
                return FormatValue(value);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(FormatValue(value));

            // 复杂对象：列出成员
            if (value is GameObject go)
            {
                AppendGameObjectMembers(sb, go);
            }
            else if (value is Component comp)
            {
                AppendComponentMembers(sb, comp);
            }
            else if (value is IList list)
            {
                AppendListMembers(sb, list);
            }
            else if (value is IDictionary dict)
            {
                AppendDictMembers(sb, dict);
            }
            else
            {
                // 通用对象：列出公共属性
                AppendObjectMembers(sb, value, type);
            }

            return sb.ToString().TrimEnd();
        }

        private static void AppendGameObjectMembers(System.Text.StringBuilder sb, GameObject go)
        {
            sb.AppendLine($"  - transform: {FormatValue(go.transform)}");
            sb.AppendLine($"  - activeSelf: {FormatValue(go.activeSelf)}");
            sb.AppendLine($"  - layer: {go.layer}");
        }

        private static void AppendComponentMembers(System.Text.StringBuilder sb, Component comp)
        {
            sb.AppendLine($"  - gameObject: {FormatValue(comp.gameObject)}");
            sb.AppendLine($"  - transform: {FormatValue(comp.transform)}");
            sb.AppendLine($"  - enabled: {(comp is MonoBehaviour mb ? FormatValue(mb.enabled) : "N/A")}");
        }

        private static void AppendListMembers(System.Text.StringBuilder sb, IList list)
        {
            int count = Math.Min(list.Count, 5);
            for (int i = 0; i < count; i++)
            {
                sb.AppendLine($"  - [{i}]: {FormatValue(list[i])}");
            }
            if (list.Count > 5)
                sb.AppendLine($"  - ... ({list.Count} items total)");
        }

        private static void AppendDictMembers(System.Text.StringBuilder sb, IDictionary dict)
        {
            int count = 0;
            foreach (DictionaryEntry entry in dict)
            {
                if (count >= 5) break;
                sb.AppendLine($"  - [{FormatValue(entry.Key)}]: {FormatValue(entry.Value)}");
                count++;
            }
            if (dict.Count > 5)
                sb.AppendLine($"  - ... ({dict.Count} items total)");
        }

        private static void AppendObjectMembers(System.Text.StringBuilder sb, object value, Type type)
        {
            var props = type.GetProperties();
            int count = 0;
            foreach (var prop in props)
            {
                if (count >= 8) break;
                try
                {
                    if (prop.GetIndexParameters().Length > 0) continue;
                    var val = prop.GetValue(value);
                    sb.AppendLine($"  - {prop.Name}: {FormatValue(val)}");
                    count++;
                }
                catch { } // 单个成员读取失败跳过——dump 是错误报告的附加信息，不因部分失败失效
            }
            if (props.Length > 8)
                sb.AppendLine($"  - ... ({props.Length} properties total)");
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

            // bool（统一小写，匹配脚本语法）
            if (value is bool b)
                return b ? "true" : "false";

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

        // NU-126：log/print/warn/error 的单实参渲染。集合以元素 join 展示而非 .NET 类型名；
        // 这是 LLM-friendly 宽松语义的候选项（C# 里 "" + list 也是类型名），不是 parity 缺口。
        // 字符串按原样（log("x", list) 的第一段不受影响）；GameObject 等 Unity 类型维持
        // 既有 ToString 观感，不做 JSON 化重渲染。
        private const int LogEnumerableElementCap = 20;
        // 无界 IEnumerable（脚本自己的 yield 死循环形态）的计数安全网：显示元素照常封顶，
        // 计数到达上限即停并按"至少"口径表述
        private const int LogEnumerableCountLimit = 10000;

        private static string FormatLogArg(object a)
        {
            if (a is string s) return s;
            if (a is System.Collections.IDictionary dict) return FormatLogDictionary(dict);
            if (a is System.Collections.IEnumerable en) return FormatLogEnumerable(en);
            return a?.ToString() ?? "null";
        }

        private static string FormatLogEnumerable(System.Collections.IEnumerable en)
        {
            var items = new List<string>();
            int total = 0;
            bool exhaustive = true;
            var e = en.GetEnumerator();
            try
            {
                while (e.MoveNext())
                {
                    total++;
                    if (items.Count < LogEnumerableElementCap)
                        items.Add(FormatLogArg(e.Current));
                    if (total >= LogEnumerableCountLimit)
                    {
                        exhaustive = false;
                        break;
                    }
                }
            }
            finally
            {
                (e as IDisposable)?.Dispose();
            }

            var shown = string.Join(", ", items);
            if (items.Count < total)
            {
                var more = total - items.Count;
                return exhaustive
                    ? $"[{shown}, … (+{more} more, {total} total)]"
                    : $"[{shown}, … (+{more}+ more, at least {total})]";
            }
            return $"[{shown}]";
        }

        private static string FormatLogDictionary(System.Collections.IDictionary dict)
        {
            var items = new List<string>();
            foreach (var key in dict.Keys)
            {
                if (items.Count >= LogEnumerableElementCap) break;
                items.Add($"{key}={FormatLogArg(dict[key])}");
            }
            var shown = string.Join(", ", items);
            if (dict.Count > items.Count)
                return $"{{{shown}, … (+{dict.Count - items.Count} more, {dict.Count} entries)}}";
            return $"{{{shown}}}";
        }
        
        /// <summary>
        /// 调用全局方法
        /// </summary>
        public static object InvokeGlobalMethod(ExecutionContext context, string methodName, object[] args, string typeArgument, string[] argNames = null)
        {
            switch (methodName)
            {
                // print/log/warn/error 双通道（2026-09 LLM-feedback 批次）：result.output 保留，
                // 同时写 UnityEngine.Debug.Log* ——与 Debug.Log 拦截器的既定双写行为对齐。
                // 此前 print 只进 result.output，get_logs（console 通道）永远看不到，
                // agent 轮询观测脚本执行时会漏掉所有 print 输出（真实事故）。
                // 代价是控制台可见的行数变多：脚本中 print 量级通常很小、Unity 控制台
                // 可折叠且域重载清空，观测一致性优先于控制台整洁。
                case "print":
                case "log":
                    // 多参数用空格拼接（agent 常写 log("Created", go.name) 期望两段都显示）。
                    // NU-126：集合实参按元素渲染——.NET 类型名（List`1[System.String]）对 agent
                    // 零信息量，listAssemblies 的返回值只能改 string.Join 或 return
                    if (args.Length > 0)
                    {
                        var msg = string.Join(" ", args.Select(FormatLogArg));
                        context.AddOutput(msg);
                        UnityEngine.Debug.Log(msg);
                    }
                    return null;

                case "warn":
                    if (args.Length > 0)
                    {
                        var warnMsg = string.Join(" ", args.Select(FormatLogArg));
                        context.AddOutput("[Warning] " + warnMsg);
                        UnityEngine.Debug.LogWarning(warnMsg);
                    }
                    return null;

                case "error":
                    if (args.Length > 0)
                    {
                        var errMsg = string.Join(" ", args.Select(FormatLogArg));
                        context.AddOutput("[Error] " + errMsg);
                        UnityEngine.Debug.LogError(errMsg);
                    }
                    return null;

                case "dump":
                    return DumpVariables(context, args, argNames);

                case "parseJson":
                    return ParseJson(args);

                // 诊断函数（#3）：用于排查类型解析问题，返回字符串/字符串列表
                case "findType":
                    return DiagnosticFunctions.FindType(args);

                // 按名字取 System.Type（2026-09 起；2026-11-17 起与 findType 同返回 Type）：
                // getType 是主用（沙箱一致解析 + 跨程序集兜底）；findType 是宽松域诊断。
                // 读反射放行、写/Invoke 仍由守卫拦截（与 typeof(T) 同一能力分界）。
                case "getType":
                    return DiagnosticFunctions.GetType(args, context);

                case "canResolveType":
                    return DiagnosticFunctions.CanResolveType(args, context);

                case "listAssemblies":
                    // 可选 pattern + 读上下文里的返回值序列上限（产物必须能原样 return）
                    return DiagnosticFunctions.ListAssemblies(args, context);

                case "listTypesInAssembly":
                    return DiagnosticFunctions.ListTypesInAssembly(args, context);

                // scratch 文件写（NU-182 v1）：唯一写根 <project>/Temp/UnityUse，Editor-only，
                // 预算护栏 + 审计行；文本/字节两通道严格分型（错型在写点具名拒绝并指路姊妹函数）
                case "writeText":
                    return ScratchFileWriter.WriteText(context, args);

                case "writeBytes":
                    return ScratchFileWriter.WriteBytes(context, args);

                // 触发规则引擎的 Schedule/CancelRules/ListRules 已移除（2026-10-21）：
                // 编排职能不属于 UCMD（脚本是同步单发的短命世界——lambda 生命周期闩锁
                // 同款哲学）。引擎本体 TriggerRuleManager 保留在 Editor 侧，作为未来
                // UIS 时间线编排的底座；此前无公开使用记录，直接移除不留墓碑
            }

            return MethodNotHandled;
        }

        /// <summary>
        /// 处理静态类型方法调用（如 GameObject.Find）
        /// </summary>
        public static object InvokeStaticMethod(string typeName, string methodName, object[] args, string typeArgument, List<string> usings = null)
        {
            var type = ReflectionHelper.ResolveType(typeName, usings);
            if (type == null)
            {
                throw new ScriptRuntimeException($"Type not found: {typeName}");
            }

            return InvokeStaticMethod(type, methodName, args, typeArgument);
        }
        
         /// <summary>
        /// 处理静态类型方法调用（接受已解析的 Type，避免重复解析）
        /// </summary>
        public static object InvokeStaticMethod(Type type, string methodName, object[] args, string typeArgument, List<string> usings = null)
            => InvokeStaticMethod(null, type, methodName, args, typeArgument, usings);

         /// <summary>
        /// 处理静态类型方法调用（带 ExecutionContext，供需要写脚本结果 output 的拦截使用，如 Debug）
        /// </summary>
        public static object InvokeStaticMethod(ExecutionContext context, Type type, string methodName, object[] args, string typeArgument, List<string> usings = null)
        {
            if (type == null)
            {
                throw new ScriptRuntimeException($"Type is null");
            }

            // 运行时类型守卫(2026-10 安全下沉):静态层只看源码里写的名字,这里按
            // 实际解析出的 Type 拦截(类型别名 var P = System.Diagnostics.Process、
            // getType() 解析、API 返回值链等文本层看不到的形态)
            RuntimeTypeGuard.ThrowIfStaticCallBlocked(type, methodName);
            // 装载面字符串参数嗅探(2026-10-23 第四轮):Xml/Data 家族带 URL/路径参数的调用在此收口
            RuntimeTypeGuard.ThrowIfLoaderStringBlocked(type, methodName, args);
            // Json.NET $type 激活封堵(2026-10-23 第五轮):带毒 settings 实参 / 投毒目标 Type
            RuntimeTypeGuard.ThrowIfJsonTypeActivationBlocked(type, methodName, args);
            // 资产写入面代码扩展嗅探(2026-10-24 P1):CreateAssetWithContent 植入可编译内容
            RuntimeTypeGuard.ThrowIfCodeAssetWriteBlocked(type, methodName, args);
            // 护栏配置的 EditorPrefs 键直写封堵(2026-10-24 第八轮)
            RuntimeTypeGuard.ThrowIfPrefsGuardrailWriteBlocked(type, methodName, args);
#if UNITY_EDITOR
            // D9 模态守卫（2026-10）：场景保存 API 对无标题场景弹阻塞式另存为——
            // 在方法解析前拦截；主线程安全（处理器经 dispatcher 上主线程后才走到这里）
            RuntimeTypeGuard.ThrowIfSceneSaveWouldOpenModal(type, methodName, args);

            // D14 事后置脏（2026-10-14，三面多轮复现）：PropUtils 写路径的 Undo.RecordObject
            // 挂起记录在帧末才提交——脚本内 SaveScene 返回 isDirty=False，帧末的提交把场景
            // 重新标脏，下一条只读脚本读到 True（agent 被迫双保存对冲）。保存前先 flush，
            // 让挂起的脏标记落在保存之前；活编辑器实测（run2 序列）保存后保持干净。
            if (type.FullName == "UnityEditor.SceneManagement.EditorSceneManager" &&
                (methodName == "SaveScene" || methodName == "SaveOpenScenes"))
            {
                UnityEditor.Undo.FlushUndoRecordObjects();
            }
#endif

            var typeName = type.Name;

            // 特殊拦截：只保留"通用反射给不出等价行为"的少数特例（2026-09 拦截器瘦身）：
            // - Object：Destroy/DestroyImmediate 的编辑器 Undo 改写、Instantiate 的无显式 <T> 泛型分发
            // - Debug：Log/LogWarning/LogError 双写脚本结果 output
            // 其余静态类型（GameObject/AssetDatabase/PrefabUtility/EditorApplication/EditorUtility/Selection 等）
            // 一律走下方通用反射路径（FindBestMethod：重载匹配/枚举与默认值/params/显式 <T> + using）。
            object result;
            switch (typeName)
            {
                case "Object":
                    result = InvokeObjectStaticMethod(methodName, args);
                    break;

                case "Debug":
                    result = InvokeDebugMethod(context, methodName, args);
                    break;

                default:
                    // System.IO 只读白名单拦截
                    if (type.Namespace == "System.IO" && (type.Name == "File" || type.Name == "Directory"))
                    {
                        ValidateIoOperation(type.Name, methodName, args);
                    }
                    result = MethodNotHandled;
                    break;
            }

            // 特殊处理成功则直接返回
            if (result != MethodNotHandled)
            {
                return result;
            }

            // 通用反射调用（作为 fallback）
            var method = FindBestMethod(type, methodName, ref args, typeArgument, usings);
            if (method == null)
            {
                // 裸点分/裸类型名实参的专用指路（2026-10 评测）：实参是 UCMD 的 TypeReference
                // 包装值（FindObjectOfType(X) 的 X 解析产物）而方法存在 System.Type 重载时，
                // 通用重载明细只会误导——TypeReference 不解包、还会被 arity 匹配误配到别的
                // 参数位（如实测被配到 includeInactive: Boolean）。自家包装函数
                // （GetComponent/AddComponent）解包 TypeReference 所以能跑，原生静态方法
                // 不解包——直接告诉 agent 正字法（泛型形式含点分实参，或 typeof(X)）。
                if (args != null && args.Any(a => a is TypeReference) &&
                    type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .Any(m => m.Name == methodName &&
                                  m.GetParameters().Any(p => typeof(Type).IsAssignableFrom(p.ParameterType))))
                {
                    throw new ScriptRuntimeException(
                        $"{type.Name}.{methodName} expects a System.Type. Use the generic form " +
                        $"{methodName}<T>() (dotted type arguments allowed, e.g. FindObjectOfType<Namespace.Type>()) " +
                        $"or {methodName}(typeof(T)). Bare type names are only accepted by built-in wrappers " +
                        "like GetComponent/AddComponent which unwrap them.");
                }

                // 显式类型实参解析不了时先诊断实参（NU-98 残留）：T 填不上，泛型候选在匹配阶段
                // 就被跳过，剩下的只有非泛型重载——"no overload matches" 把 agent 引向参数类型，
                // 只字不提真正失败的类型名（BioMed 实测：命名空间笔误）。实例路径
                // （UnityMethodInvoker）一直先查类型，这里补齐静态侧；多实参表只点名解析不了的那个
                var unresolvedTypeArg = ReflectionHelper.FirstUnresolvedTypeArgument(typeArgument, usings);
                if (unresolvedTypeArg != null)
                {
                    throw new ScriptRuntimeException(
                        UnityMethodInvoker.BuildTypeNotFoundErrorMessage($"{type.Name}.{methodName}<T>", unresolvedTypeArg));
                }

                var argTypes = args?.Select(a => a?.GetType().Name ?? "null").ToArray() ?? Array.Empty<string>();
                var sig = string.Join(", ", argTypes);

                // 方法名存在但重载不匹配时，列出候选签名并指出不匹配的参数——
                // 避免"Method not found"被误读为方法不存在（agent 反馈的真实踩坑：
                // PropUtils.GetProperty(plainCsharpObj, ...) 实为首参类型不匹配）
                var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == methodName).ToArray();
                if (candidates.Length > 0)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append($"Cannot call {type.FullName}.{methodName}({sig}): the method exists but no overload matches these argument types.");
                    sb.Append(" Available overloads: ");
                    sb.Append(string.Join("; ", candidates.Select(c =>
                        $"{methodName}({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name))})")));
                    // 泛型方法缺显式类型实参且推断不出时，明确指出正字法（D18，2026-10-14）——
                    // "no overload matches" 对泛型方法有误导性：不是类型不匹配，是 T 没填
                    if (string.IsNullOrEmpty(typeArgument) && candidates.Any(c => c.IsGenericMethodDefinition))
                    {
                        var typeParams = string.Join(", ",
                            candidates.First(c => c.IsGenericMethodDefinition).GetGenericArguments()
                                .Select(g => g.Name));
                        sb.Append($". This is a generic method: type inference could not fill <{typeParams}> " +
                                  $"from the given arguments. Pass them explicitly, e.g. {type.Name}.{methodName}<ConcreteType>({sig}).");
                    }
                    var mismatch = DescribeFirstMismatch(candidates, args);
                    if (mismatch != null) sb.Append($". {mismatch}");
                    throw new ScriptRuntimeException(sb.ToString());
                }

                throw new ScriptRuntimeException(
                    $"Method not found on type {type.FullName}: static {methodName}({sig})");
            }

            // NU-199：被调方法自身抛出的异常此前以裸 TargetInvocationException 透传——默认文案
            // "Exception has been thrown by the target of an invocation" 把真实原因整个包掉
            // （PropUtils 点名槽型的 InvalidOperationException 一律变成这句）。解包重抛内层
            // （ExceptionDispatchInfo 保堆栈）：脚本 catch 到的是真异常本体；传进 .NET 方法的
            // 脚本 lambda 若抛控制流信号，同一解包反而恢复其原语义（此前被包装物破坏）
            object invokeResult;
            try
            {
                invokeResult = method.Invoke(null, args);
            }
            catch (System.Reflection.TargetInvocationException tie) when (tie.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw; // unreachable
            }

            // GAMEOBJECT_FIND 的运行期触发点（2026-10-12 重构）：此前是源码静态预扫，
            // 脚本里只要"出现" GameObject.Find( 就挂提示——Find 全部命中也挂（评测三面
            // 反馈常驻误报）。现在只有 Find 真正返回 null（未激活/不存在）才追加提示，
            // 经 ExecutionContext.RuntimeHints 汇入结果 llm_hints。
            // NU-115：code 由 HINT-GAMEOBJECT_FIND 统一命名为 GAMEOBJECT_FIND（旧名见
            // CHANGELOG）；dedupKey=查找名——不同目标的提示不合并，同一目标跨调用会话级抑制
            if (type == typeof(GameObject) && methodName == "Find" && invokeResult == null && context != null)
            {
                var searchedName = args is { Length: > 0 } && args[0] is string s ? s : null;
                context.RuntimeHints.Add(searchedName != null
                    ? new LlmHint
                    {
                        code = HintCodes.GameObjectFind,
                        dedupKey = searchedName,
                        message = $"Not found: \"{searchedName}\" — does not exist or is inactive (Find never returns inactive objects).",
                        suggestion = $"find_objects includes inactive; in scripts use Object.FindObjectsOfType<GameObject>(true) filtered by name, or transform.Find(\"{searchedName}\")"
                    }
                    : new LlmHint
                    {
                        code = HintCodes.GameObjectFind,
                        message = "Target not found: does not exist or is inactive (Find never returns inactive objects).",
                        suggestion = "find_objects includes inactive; in scripts use Object.FindObjectsOfType<GameObject>(true) filtered by name, or transform.Find(path)"
                    });
            }

            // NU-95：FindObjectsOfType / FindObjectOfType 返回空时核实一次"是否因为 HideFlags.DontSave"
            // （Unity 文档行为，C# 同）——只在所查类型确有带该标志的场景实例时追加提示
            if (context != null && IsSceneObjectFinder(type, methodName))
                AddDontSaveHiddenHint(context, method, methodName, args, invokeResult);

            return invokeResult;
        }

        /// <summary>
        /// 找出与实参个数相同的候选重载中第一个不匹配的参数，生成可读说明。
        /// </summary>
        private static string DescribeFirstMismatch(MethodInfo[] candidates, object[] args)
        {
            var argList = args ?? Array.Empty<object>();
            foreach (var candidate in candidates)
            {
                var parameters = candidate.GetParameters();
                if (parameters.Length != argList.Length) continue;

                for (var i = 0; i < parameters.Length; i++)
                {
                    var arg = argList[i];
                    if (arg == null)
                    {
                        if (parameters[i].ParameterType.IsValueType)
                            return $"Parameter {i + 1} ('{parameters[i].Name}') expects {parameters[i].ParameterType.Name} but got null";
                        continue;
                    }
                    if (!parameters[i].ParameterType.IsAssignableFrom(arg.GetType()))
                    {
                        // 数值间隐式转换是支持的，不算不匹配
                        if (ReflectionHelper.IsNumericType(parameters[i].ParameterType) && ReflectionHelper.IsNumericType(arg.GetType()))
                            continue;
                        return $"Parameter {i + 1} ('{parameters[i].Name}') expects {parameters[i].ParameterType.Name} but got {arg.GetType().Name}";
                    }
                }
            }
            return null;
        }

        #region JSON 解析

        private static object ParseJson(object[] args)
        {
            if (args == null || args.Length == 0 || !(args[0] is string json))
            {
                throw new ScriptRuntimeException("parseJson requires a string argument");
            }

            var token = Newtonsoft.Json.Linq.JToken.Parse(json);
            return ConvertJToken(token);
        }

        private static object ConvertJToken(Newtonsoft.Json.Linq.JToken token)
        {
            switch (token.Type)
            {
                case Newtonsoft.Json.Linq.JTokenType.Object:
                {
                    var obj = token as Newtonsoft.Json.Linq.JObject;
                    var dict = new Dictionary<string, object>(obj.Count, StringComparer.Ordinal);
                    foreach (var prop in obj.Properties())
                    {
                        dict[prop.Name] = ConvertJToken(prop.Value);
                    }
                    return dict;
                }

                case Newtonsoft.Json.Linq.JTokenType.Array:
                {
                    var arr = token as Newtonsoft.Json.Linq.JArray;
                    var list = new List<object>(arr.Count);
                    foreach (var item in arr)
                    {
                        list.Add(ConvertJToken(item));
                    }
                    return list;
                }

                case Newtonsoft.Json.Linq.JTokenType.String:
                    return token.ToObject<string>();

                case Newtonsoft.Json.Linq.JTokenType.Integer:
                    var longVal = token.ToObject<long>();
                    if (longVal >= int.MinValue && longVal <= int.MaxValue)
                        return (int)longVal;
                    return longVal;

                case Newtonsoft.Json.Linq.JTokenType.Float:
                    return token.ToObject<double>();

                case Newtonsoft.Json.Linq.JTokenType.Boolean:
                    return token.ToObject<bool>();

                case Newtonsoft.Json.Linq.JTokenType.Null:
                    return null;

                default:
                    return token.ToObject<object>();
            }
        }

        #endregion

        #region System.IO 只读白名单验证

        private static readonly HashSet<string> AllowedFileMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "ReadAllText", "ReadAllLines", "ReadAllBytes", "ReadLines", "Exists",
            "GetAttributes", "GetCreationTime", "GetLastWriteTime", "GetLastAccessTime"
        };

        private static readonly HashSet<string> AllowedDirectoryMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Exists", "GetFiles", "GetDirectories", "EnumerateFiles", "EnumerateDirectories",
            "GetParent", "GetFileSystemEntries"
        };

        private static void ValidateIoOperation(string typeName, string methodName, object[] args)
        {
            var allowed = typeName == "File" ? AllowedFileMethods : AllowedDirectoryMethods;
            if (!allowed.Contains(methodName))
            {
                throw new ScriptRuntimeException(
                    $"Method '{typeName}.{methodName}' is not allowed. Only read-only methods are permitted " +
                    "(File: ReadAllText/ReadAllLines/ReadAllBytes/ReadLines/Exists; Directory: Exists/GetFiles/" +
                    "GetDirectories/Enumerate*; project directory only). For scratch-sized writes use " +
                    "writeText/writeBytes (<project>/Temp/UnityUse only, Editor); for durable or out-of-project " +
                    "writes use your host-side file tools, or ask the user.");
            }

            // 从参数中提取路径（第一个 string 参数）
            string path = null;
            if (args != null)
            {
                foreach (var arg in args)
                {
                    if (arg is string s)
                    {
                        path = s;
                        break;
                    }
                }
            }

            if (path != null)
            {
                ValidateProjectPath(path);
            }
        }

        private static readonly string[] AllowedPathRoots = new string[5];
        private static bool _allowedRootsInitialized;
        private static readonly object _allowedRootsLock = new();

        // internal(2026-10-23 第四轮):RuntimeTypeGuard.ThrowIfLoaderStringBlocked 对 Xml/Data
        // 装载成员的路径形态参数复用同一把尺(允许目录判定),避免两套沙箱语义
        internal static string[] GetAllowedPathRoots()
        {
            if (!_allowedRootsInitialized)
            {
                lock (_allowedRootsLock)
                {
                    if (!_allowedRootsInitialized)
                    {
                        try
                        {
                            AllowedPathRoots[0] = GetProjectRoot();
                            AllowedPathRoots[1] = Application.dataPath;
                            AllowedPathRoots[2] = Application.persistentDataPath;
                            AllowedPathRoots[3] = Application.streamingAssetsPath;
                            AllowedPathRoots[4] = Application.temporaryCachePath;
                        }
                        catch
                        {
                            // If any path fails, resolve what we can
                            AllowedPathRoots[0] = GetProjectRoot();
                        }
                        _allowedRootsInitialized = true;
                    }
                }
            }
            return AllowedPathRoots;
        }

        private static void ValidateProjectPath(string path)
        {
            var fullPath = ResolveProjectPath(path);
            if (fullPath == null)
            {
                // 路径解析失败 = 拒绝（fail-closed，2026-10 安全加固：此前返回 null 直接放行）
                throw new ScriptRuntimeException(
                    $"Path '{path}' could not be resolved to an absolute path. " +
                    "File access is restricted to the project directory, dataPath, persistentDataPath, streamingAssetsPath, and temporaryCachePath.");
            }

            // Check against all allowed roots
            foreach (var root in GetAllowedPathRoots())
            {
                if (root != null && IsWithinRoot(fullPath, root))
                    return; // Allowed
            }

            throw new ScriptRuntimeException(
                $"Path '{path}' is outside allowed directories. File access is restricted to the project directory, " +
                "dataPath, persistentDataPath, streamingAssetsPath, and temporaryCachePath.");
        }

        /// <summary>
        /// 目录边界判定（2026-10 安全加固）：StartsWith 无分隔符边界会把 C:\ProjSecrets 判进 C:\Proj 的沙箱，
        /// 必须比较到目录分隔符；root 侧先经 GetFullPath 归一（Application.* 路径是正斜杠形式）。
        /// internal：Editor 侧 ScriptCommands 的脚本路径沙箱（execute_script P1-1）复用同一判定。
        /// </summary>
        // 路径解析失败一律 return false = 拒绝——fail-closed 方向是安全要求（IO 沙箱边界）
        internal static bool IsWithinRoot(string fullPath, string root)
        {
            string normalizedRoot;
            try
            {
                normalizedRoot = System.IO.Path.GetFullPath(root);
            }
            catch
            {
                return false;
            }

            if (string.Equals(fullPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return true;

            var separator = System.IO.Path.DirectorySeparatorChar;
            var altSeparator = System.IO.Path.AltDirectorySeparatorChar;
            return fullPath.StartsWith(normalizedRoot + separator, StringComparison.OrdinalIgnoreCase)
                || fullPath.StartsWith(normalizedRoot + altSeparator, StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveProjectPath(string path)
        {
            try
            {
                var projectRoot = GetProjectRoot();
                if (projectRoot == null)
                    return null;

                // 相对路径按工程根目录解析
                if (!System.IO.Path.IsPathRooted(path))
                {
                    path = System.IO.Path.Combine(projectRoot, path);
                }

                // 消除 .. 和 .
                return System.IO.Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
        }

        internal static string GetProjectRoot()
        {
            // Application.dataPath 指向 Assets 目录，取其上级即为工程根目录。
            // internal:RuntimeTypeGuard 的装载器路径校验(相对形态按工程根解析)复用,
            // 与 IO 白名单保持同一工程根定义
            return System.IO.Directory.GetParent(UnityEngine.Application.dataPath)?.FullName;
        }

        #endregion
    }
}
