using System;
using System.Collections.Generic;
using UnityEngine;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// Unity 方法调用器 - 处理 GameObject 和 Component 的常用方法
    /// </summary>
    internal static class UnityMethodInvoker
    {
        /// <summary>
        /// 支持从参数中提取类型的方法名集合
        /// </summary>
        private static readonly string[] TypeFromParameterMethods = new[]
        {
            "GetComponent", "GetComponents",
            "GetComponentInChildren", "GetComponentsInChildren",
            "GetComponentInParent", "GetComponentsInParent",
            "AddComponent"
        };

        /// <summary>
        /// 调用 GameObject 方法
        /// </summary>
        public static object InvokeGameObjectMethod(GameObject go, string methodName, object[] args, string typeArgument, ExecutionContext context, int line, int column)
        {
            // 尝试从参数中提取类型（支持 LLM 生成的非标准语法）
            Type resolvedType = null;
            object[] remainingArgs = args;

            if (string.IsNullOrEmpty(typeArgument) && IsTypeFromParameterMethod(methodName) && args.Length > 0)
            {
                (resolvedType, remainingArgs) = TryExtractTypeFromArgument(args, context);
            }
            else if (!string.IsNullOrEmpty(typeArgument))
            {
                resolvedType = ReflectionHelper.ResolveType(typeArgument, context.Usings);
            }

            switch (methodName)
            {
                case "SetActive":
                    if (args.Length == 0)
                    {
                        throw new ScriptRuntimeException(line, column,
                            "SetActive: missing argument. Pass a bool, e.g. SetActive(true) or SetActive(false).");
                    }
                    if (!(args[0] is bool active))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"SetActive: argument type mismatch — expected bool, got {args[0]?.GetType().Name ?? "null"}. Usage: SetActive(true) or SetActive(false).");
                    }
                    go.SetActive(active);
                    return null;

                case "AddComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("AddComponent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    if (!typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: type '{resolvedType.FullName}' is not a Component subclass and cannot be added to a GameObject.");
                    }
                    return AddComponentChecked(go, resolvedType, context, line, column);

                case "GetComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    return DiscloseEmptyLookup(go.GetComponent(resolvedType), "GetComponent", resolvedType, go.name, context);

                case "GetComponents":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponents", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    return DiscloseEmptyLookup(go.GetComponents(resolvedType), "GetComponents", resolvedType, go.name, context);

                case "GetComponentInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInChildren", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive1 = remainingArgs.Length > 0 && remainingArgs[0] is bool b1 && b1;
                    return DiscloseEmptyLookup(go.GetComponentInChildren(resolvedType, includeInactive1), "GetComponentInChildren", resolvedType, go.name, context);

                case "GetComponentsInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInChildren", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive2 = remainingArgs.Length > 0 && remainingArgs[0] is bool b2 && b2;
                    return DiscloseEmptyLookup(go.GetComponentsInChildren(resolvedType, includeInactive2), "GetComponentsInChildren", resolvedType, go.name, context);

                case "GetComponentInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInParent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive3 = remainingArgs.Length > 0 && remainingArgs[0] is bool b3 && b3;
                    return DiscloseEmptyLookup(go.GetComponentInParent(resolvedType, includeInactive3), "GetComponentInParent", resolvedType, go.name, context);

                case "GetComponentsInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInParent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive4 = remainingArgs.Length > 0 && remainingArgs[0] is bool b4 && b4;
                    return DiscloseEmptyLookup(go.GetComponentsInParent(resolvedType, includeInactive4), "GetComponentsInParent", resolvedType, go.name, context);

                case "Find":
                    // GameObject 没有实例 Find（2026-10-24 移除吸收特例）：该特例曾在
                    // transform.Find（想要 Transform）与 GameObject.Find（想要场景查找）两种
                    // 意图之间静默猜测，并固定返回 GameObject——类比 transform.Find 的调用方
                    // 在返回类型处断裂（"Member not found on GameObject"）。幻觉调用现在得到
                    // 定向指路错误，一轮自纠后落在可移植的 C# 形态上
                    throw new ScriptRuntimeException(line, column,
                        "GameObject has no instance method 'Find'. " +
                        "To find a child object use go.transform.Find(name) — returns Transform (chain transform members directly; " +
                        "slash paths like \"ChildA/ChildB\" work; inactive children are found too), then .gameObject when you need the GameObject. " +
                        "For a scene-wide search by name use GameObject.Find(name) (active objects only).");

                case "SendMessage":
                    if (args.Length == 0)
                    {
                        throw new ScriptRuntimeException(line, column,
                            "SendMessage: missing argument. Pass the message name as a string, e.g. SendMessage(\"OnCustomEvent\").");
                    }
                    go.SendMessage(args[0]?.ToString(), args.Length > 1 ? args[1] : null);
                    return null;
            }

            // 通用反射
            return ReflectionHelper.InvokeMethod(go, methodName, args, typeArgument, context.Usings);
        }

        /// <summary>
        /// 调用 Component 方法
        /// </summary>
        public static object InvokeComponentMethod(Component comp, string methodName, object[] args, string typeArgument, ExecutionContext context, int line, int column)
        {
            // 尝试从参数中提取类型（支持 LLM 生成的非标准语法）
            Type resolvedType = null;
            object[] remainingArgs = args;

            if (string.IsNullOrEmpty(typeArgument) && IsTypeFromParameterMethod(methodName) && args.Length > 0)
            {
                (resolvedType, remainingArgs) = TryExtractTypeFromArgument(args, context);
            }
            else if (!string.IsNullOrEmpty(typeArgument))
            {
                resolvedType = ReflectionHelper.ResolveType(typeArgument, context.Usings);
            }

            switch (methodName)
            {
                case "GetComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    return DiscloseEmptyLookup(comp.GetComponent(resolvedType), "GetComponent", resolvedType, comp.gameObject.name, context);

                case "AddComponent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("AddComponent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    if (!typeof(Component).IsAssignableFrom(resolvedType))
                    {
                        throw new ScriptRuntimeException(line, column,
                            $"AddComponent: type '{resolvedType.FullName}' is not a Component subclass and cannot be added to a GameObject.");
                    }
                    return AddComponentChecked(comp.gameObject, resolvedType, context, line, column);

                case "GetComponents":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponents", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    return DiscloseEmptyLookup(comp.GetComponents(resolvedType), "GetComponents", resolvedType, comp.gameObject.name, context);

                case "GetComponentInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInChildren", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive1 = remainingArgs.Length > 0 && remainingArgs[0] is bool b1 && b1;
                    return DiscloseEmptyLookup(comp.GetComponentInChildren(resolvedType, includeInactive1), "GetComponentInChildren", resolvedType, comp.gameObject.name, context);

                case "GetComponentsInChildren":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInChildren", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive2 = remainingArgs.Length > 0 && remainingArgs[0] is bool b2 && b2;
                    return DiscloseEmptyLookup(comp.GetComponentsInChildren(resolvedType, includeInactive2), "GetComponentsInChildren", resolvedType, comp.gameObject.name, context);

                case "GetComponentInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentInParent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive3 = remainingArgs.Length > 0 && remainingArgs[0] is bool b3 && b3;
                    return DiscloseEmptyLookup(comp.GetComponentInParent(resolvedType, includeInactive3), "GetComponentInParent", resolvedType, comp.gameObject.name, context);

                case "GetComponentsInParent":
                    if (resolvedType == null)
                    {
                        throw new ScriptRuntimeException(line, column,
                            BuildTypeNotFoundErrorMessage("GetComponentsInParent", ExtractTypeNameArgs(typeArgument, args)));
                    }
                    var includeInactive4 = remainingArgs.Length > 0 && remainingArgs[0] is bool b4 && b4;
                    return DiscloseEmptyLookup(comp.GetComponentsInParent(resolvedType, includeInactive4), "GetComponentsInParent", resolvedType, comp.gameObject.name, context);
            }

            return ReflectionHelper.InvokeMethod(comp, methodName, args, typeArgument, context.Usings);
        }

        /// <summary>
        /// GetComponent 家族以抽象基类为类型实参时的空结果披露（NU-124）。查找本身匹配派生组件——
        /// GetComponent&lt;TMP_Text&gt;() 在挂了 TextMeshPro / TextMeshProUGUI 的对象上返回的就是它们，
        /// 所以命中时这里什么都不做；只有结果为 null / 空数组才追加 hint，说明空结果的含义是
        /// "对象上没有这一族组件"。非抽象类型落空不提示（那只是普通的没找到）。按（类型、目标）
        /// 每脚本提示一次——同一对象上 GetComponent / GetComponents 先后落空说的是同一件事。
        /// 原静态预扫（TMP_TEXT）无条件声称 returns null，已删除。
        /// </summary>
        private static object DiscloseEmptyLookup(object result, string methodName, Type resolvedType, string targetName, ExecutionContext context)
        {
            if (!resolvedType.IsAbstract || !IsEmptyLookup(result)) return result;
            if (!context.AbstractLookupReported.Add((resolvedType.FullName ?? resolvedType.Name, targetName))) return result;

            var isTmpText = resolvedType.FullName == "TMPro.TMP_Text";
            context.RuntimeHints.Add(new LlmHint
            {
                code = HintCodes.AbstractLookupEmpty,
                message = $"{methodName}<{resolvedType.Name}>() found nothing on '{targetName}' — {resolvedType.Name} is an " +
                          "abstract base class and the lookup matches its derived components too, so an empty result means " +
                          "the object has none of that family.",
                suggestion = AbstractLookupSuggestion(resolvedType.FullName)
            });
            return result;
        }

        /// <summary>ABSTRACT_LOOKUP_EMPTY 的 suggestion：TMP 多说一句具体类型（它是最常见的抽象基类查找），
        /// 其余给通用出路。按全名匹配——本程序集不引用 TMPro。internal：单测不必装 TMP 包。</summary>
        internal static string AbstractLookupSuggestion(string typeFullName) =>
            typeFullName == "TMPro.TMP_Text"
                ? "TextMeshProUGUI (UGUI) and TextMeshPro (world-space 3D) both derive from TMP_Text, so one " +
                  "GetComponent<TMP_Text>() matches either; legacy UI text (UnityEngine.UI.Text) is a different family. " +
                  "Check the object's components with get_object, or widen the search (GetComponentInChildren / find_objects)."
                : "Check the object's components with get_object, or widen the search (GetComponentInChildren / find_objects).";

        private static bool IsEmptyLookup(object result) =>
            result == null ||
            (result is UnityEngine.Object unityObject && unityObject == null) ||
            (result is Array array && array.Length == 0);

        #region Type Extraction Helpers

        /// <summary>
        /// Extract the type name string from typeArgument or the first argument in args.
        /// Returns null if no type name is available.
        /// </summary>
        /// <summary>
        /// AddComponent 双站点共享体（GameObject 直挂 / Component 转挂同语义）。
        /// NU-18（run3g S2）可见跳过：重复添加禁重复组件（典型：TextMesh 的
        /// RequireComponent 已自动带上 MeshRenderer，再显式 Add）曾被 Unity 拒绝并
        /// 走进 "returned null" 报错，Likely causes 指向依赖/抽象——误导排查。
        /// 判据分两层（2026-11-19 实测：MeshRenderer 等引擎原生组件的禁重复规则
        /// 只在 native 元数据里，托管层没有 DisallowMultipleComponent；而 AudioSource
        /// 这类原生类型又允许多实例，"已存在"单独不能当判据）：
        /// ① 托管 attribute 在场 + 已存在 → 干净跳过（不调 Unity，无原生报错日志）；
        /// ② 原生类型 → 先尝试添加，Unity 拒绝（返 null + 它自己的 Can't add 日志）
        ///    且已有同型组件在场 → 恢复为返回已有实例 + hint（说明那行原生日志）。
        /// 两层都返回已有实例 + ADDCOMPONENT_DUPLICATE_SKIPPED llm_hint：不报错
        /// （脚本继续），也不静默（hint 经 RuntimeHints 汇入结果 llm_hints）。
        /// 跳过检查在限流之前——重复返回不消耗创建预算；允许多实例的类型
        /// （如 AudioSource）不走任何跳过路径，照常添加第二个。
        /// </summary>
        private static object AddComponentChecked(GameObject go, Type resolvedType, ExecutionContext context, int line, int column)
        {
            var existing = go.GetComponent(resolvedType);
            if (existing != null && resolvedType.IsDefined(typeof(DisallowMultipleComponent), true))
            {
                AppendDuplicateSkipHint(context, resolvedType, go, nativeLogMentioned: false);
                return existing;
            }
            if (context.CheckObjectCreateLimit())
            {
                // 共享限流文案（上限/计数/出路/最近创建对象）——此前这里是裸文案，
                // 与 EvaluateNewObject 的富文案不一致（2026-10-12 对齐）
                throw new ScriptRuntimeException(line, column,
                    context.BuildObjectCreateLimitExceededMessage());
            }
#if UNITY_EDITOR
            Component addedComp;
            if (!Application.isPlaying)
            {
                // 编辑器非播放模式：使用 Undo.AddComponent 支持撤销并标记场景为脏
                addedComp = UnityEditor.Undo.AddComponent(go, resolvedType);
            }
            else
            {
                addedComp = go.AddComponent(resolvedType);
            }
#else
            var addedComp = go.AddComponent(resolvedType);
#endif
            if (addedComp == null)
            {
                if (existing != null)
                {
                    // 原生禁重复类型（无托管 attribute）：Unity 已拒绝并记了它自己的
                    // "Can't add component" 错误日志——那行指的是这次跳过，hint 里点明
                    AppendDuplicateSkipHint(context, resolvedType, go, nativeLogMentioned: true);
                    return existing;
                }
                throw new ScriptRuntimeException(line, column,
                    $"AddComponent: adding component '{resolvedType.FullName}' failed (returned null). Likely causes: the component requires other dependencies, or the type is abstract or an interface.");
            }
            // NU-151：TMP 组件创建时的默认字体披露。AddComponent 得到的是 TMP 包内无空格
            // 的 LiberationSansSDF 变体（TMP 的静态默认），与工程导入 TMP Essentials 后
            // 存在的 "LiberationSans SDF"（带空格）资产不同——两变体常并存，按名找会歧义，
            // 验收比对才暴露字号/材质全落默认（run3n 实测 33 个组件 66 项验收失败）。
            // 按组件类型每脚本提示一次。Editor 侧条件化（roadmap W1 精化）：仅当工程确有
            // Essentials 资产、且该组件实际落在无空格变体上才提示——单一变体工程不刷屏；
            // Player 无 AssetDatabase 可查，保持无条件静态提示
            if (resolvedType.Name == "TextMeshProUGUI" || resolvedType.Name == "TextMeshPro")
            {
#if UNITY_EDITOR
                if (context.TmpDefaultFontHintReported.Add(resolvedType.Name) &&
                    LandedOnBundledTmpDefault(addedComp) && EssentialsTmpFontAssetExists())
                {
                    context.RuntimeHints.Add(new LlmHint
                    {
                        code = HintCodes.AddComponentTmpDefaultFont,
                        message = $"AddComponent created '{resolvedType.Name}' and its default font landed on TMP's " +
                                  "bundled 'LiberationSansSDF' (no space) while this project also contains the TMP " +
                                  "Essentials 'LiberationSans SDF' asset — name-based lookups between the two are " +
                                  "genuinely ambiguous, and acceptance comparisons only surface the wrong font later.",
                        suggestion = "If the design expects the Essentials asset, assign it explicitly (m_fontData.m_FontAsset / " +
                                     "m_sharedMaterial via PropUtils.SetProperty on the component) instead of relying on the default."
                    });
                }
#else
                if (context.TmpDefaultFontHintReported.Add(resolvedType.Name))
                {
                    context.RuntimeHints.Add(new LlmHint
                    {
                        code = HintCodes.AddComponentTmpDefaultFont,
                        message = "AddComponent created a TMP component; it comes with TMP's bundled default " +
                                  "font asset (LiberationSansSDF, no space) — not the project's TMP Essentials " +
                                  "'LiberationSans SDF' asset even when that exists alongside it.",
                        suggestion = "If the design expects the Essentials asset, assign it explicitly (m_fontData.m_FontAsset / " +
                                     "m_sharedMaterial via PropUtils.SetProperty on the component) instead of relying on the default."
                    });
                }
#endif
            }
            // 播放模式形态（NU-41，2026-11-20 UHB 活体）：play-mode 的 AddComponent 对
            // 禁重复类型不拒绝也不报错，静默返回既有实例——attempt 结果与入口快照同
            // instance id 即为该形态。统一走可见跳过（hint 在场）；不依赖 Unity 的
            // 报错日志（live editor 的 LogAssert 管制环境下该日志是否落地依模式而变，
            // 两用例期望落空的事故根源）。允许多实例的类型 existing 是首个实例、
            // added 是新实例，id 必不同，不误入本分支
            if (existing != null && addedComp.GetInstanceID() == existing.GetInstanceID())
            {
                AppendDuplicateSkipHint(context, resolvedType, go, nativeLogMentioned: false);
                return addedComp;
            }
            // NU-160 候选的防御后检（run3m 单次未复现）：AddComponent 不抛不返回 null、
            // 但组件事后不在对象上——静默空转是项目声明的最坏失败类，宁可显式失败
            if (go.GetComponent(resolvedType) == null)
                throw new ScriptRuntimeException(line, column,
                    $"AddComponent: '{resolvedType.FullName}' reported success but the component is not on " +
                    $"'{go.name}' afterwards (Unity accepted then discarded it). Verify with get_object; re-add " +
                    "or use the constructor form new GameObject(name, typeof("
                    + resolvedType.Name + ")).");
            context.RecordCreatedComponent(resolvedType.Name, go.name, go.GetInstanceID());
            return addedComp;
        }

#if UNITY_EDITOR
        /// <summary>NU-151 条件化：TMP 组件的默认字体是否为包内无空格 LiberationSansSDF
        /// 变体（经 TMP_Text.font 反射读取，无 TMPro 程序集引用）。读不到（尚未赋值等）
        /// 视为不是——披露宁可漏报不可误报。</summary>
        private static bool LandedOnBundledTmpDefault(Component addedComp)
        {
            try
            {
                var fontProperty = addedComp.GetType().GetProperty("font");
                return fontProperty?.GetValue(addedComp) is UnityEngine.Object font &&
                       font.name == "LiberationSansSDF";
            }
            catch { return false; }
        }

        /// <summary>NU-151 条件化：工程是否含有 TMP Essentials 的 "LiberationSans SDF"
        ///（带空格）字体资产——FindAssets 名字过滤是子串匹配，无空格变体不含带空格串，
        /// 不会误命中；t:TMP_FontAsset 限定只看字体资产本体。</summary>
        private static bool EssentialsTmpFontAssetExists() =>
            UnityEditor.AssetDatabase.FindAssets("LiberationSans SDF t:TMP_FontAsset").Length > 0;
#endif

        /// <summary>ADDCOMPONENT_DUPLICATE_SKIPPED 的共享产出。nativeLogMentioned：
        /// 原生恢复路径下 Unity 已记了一条自己的 Can't add 错误日志，hint 需向读者
        /// 说明那行日志与本次跳过的关系——否则读错误日志的 agent 会误判为失败。</summary>
        private static void AppendDuplicateSkipHint(ExecutionContext context, Type resolvedType, GameObject go, bool nativeLogMentioned)
        {
            context.RuntimeHints.Add(new LlmHint
            {
                code = HintCodes.AddComponentDuplicateSkipped,
                message = $"AddComponent: '{resolvedType.Name}' is already on '{go.name}' — returning the existing instance (Unity forbids duplicates of this component type).",
                suggestion = nativeLogMentioned
                    ? "It was likely auto-added by another component's RequireComponent. Unity also logged its own \"Can't add component\" error for the rejected duplicate — that line refers to this skip; configure the component via the returned instance, no re-add needed."
                    : "It was likely auto-added by another component's RequireComponent; configure it via the returned instance, no re-add needed."
            });
        }

        private static string ExtractTypeNameArgs(string typeArgument, object[] args)
        {
            if (!string.IsNullOrEmpty(typeArgument))
                return typeArgument;

            if (args != null && args.Length > 0)
            {
                if (args[0] is string s) return s;
                if (args[0] is TypeReference typeRef)
                    return typeRef.Type?.Name ?? typeRef.Type?.FullName ?? null;
                if (args[0] is Type typeInstance)
                    return typeInstance.FullName ?? typeInstance.Name;
            }

            return null;
        }

        /// <summary>
        /// Build a type-not-found error message with root-cause diagnosis.
        /// Uses DiagnosticFunctions.FindTypeInAssemblies to distinguish:
        ///   (A) type doesn't exist in any assembly (typo / compile error)
        ///   (B) type exists in a namespace but can't be resolved by short name
        ///   (C) unexpected failure for a global-namespace type
        /// </summary>
        internal static string BuildTypeNotFoundErrorMessage(string methodName, string typeName)
        {
            // Validate input
            if (string.IsNullOrEmpty(typeName))
            {
                return $"{methodName}: no type specified. Use generic syntax ({methodName}<Rigidbody>()) or string argument ({methodName}(\"Rigidbody\")).";
            }

            // 泛型构造名（如 List<Foo>）物理上不存在对应类型，FindTypeInAssemblies 必然失败——
            // 逐个拆出顶层泛型实参做诊断（2026-09）：定位"哪个实参解析不了、它在哪个命名空间"，
            // 给出可照抄的 using / 全限定名建议（P4 场景：as Stack<IUndoableCommand> 缺 using）。
            // 2026-10 asmdef 互操作批次：改用后缀候选全集——短名歧义时 first-match 单一答案会误导
            if (typeName.Contains("<"))
            {
                var sb = new System.Text.StringBuilder();
                sb.Append($"{methodName}: cannot construct generic type '{typeName}'.");
                var diagnosed = false;
                foreach (var arg in SplitTopLevelGenericArgs(typeName))
                {
                    var trimmed = arg.Trim();
                    if (trimmed.Length == 0 || trimmed.Contains("<")) continue; // 嵌套泛型实参整体交给下方 tip

                    var candidates = ReflectionHelper.FindTypesByShortName(trimmed);
                    if (candidates.Count > 1)
                    {
                        sb.Append($"\n  Type argument '{trimmed}' is ambiguous: {candidates.Count} loaded types share this short name:");
                        foreach (var candidate in candidates)
                        {
                            sb.Append($"\n    - {candidate.FullName} ({ReflectionHelper.AssemblyNameOf(candidate)})");
                        }
                        sb.Append($"\n  Fix: use the fully qualified name in '{typeName.Replace(trimmed, candidates[0].FullName)}' (pick the intended one).");
                        diagnosed = true;
                        continue;
                    }

                    var argType = candidates.Count == 1 ? candidates[0] : DiagnosticFunctions.FindTypeInAssemblies(trimmed);
                    if (argType == null || argType.FullName == null || !argType.FullName.Contains(".")) continue;

                    sb.Append($"\n  Type argument '{trimmed}' exists as '{argType.FullName}' but cannot be resolved by short name.");
                    sb.Append($"\n  Fix: add 'using {GetNamespace(argType)}' at the top of your script, or use '{typeName.Replace(trimmed, argType.FullName)}'.");
                    diagnosed = true;
                }
                if (!diagnosed)
                {
                    sb.Append("\n  Reason: the base generic type or one of its type arguments could not be resolved.");
                    sb.Append("\n  Tip: make sure every type argument resolves — use a fully qualified name (e.g. System.Collections.Generic.List<UnityEditor.Foo>) " +
                              "or add the matching using directive; findType(\"ArgName\") can locate a type's namespace.");
                }
                return sb.ToString();
            }

            // Check physical existence
            var actualType = DiagnosticFunctions.FindTypeInAssemblies(typeName);

            if (actualType == null)
            {
                return $"{methodName}: type '{typeName}' not found in any loaded assembly.\n" +
                       $"  Check spelling or compilation state.\n" +
                       $"  Tip: use findType(\"{typeName}\") to search all assemblies.";
            }

            if (actualType.FullName != null && actualType.FullName.Contains("."))
            {
                // 共享诊断（2026-10 asmdef 互操作批次）：短名歧义列出全部候选（FindTypeInAssemblies 只回
                // first-match，歧义时单一答案会误导）；类型在 Assembly-CSharp 系时升级为 asmdef 限制说明
                var hint = ReflectionHelper.BuildShortNameResolutionHint(typeName);
                if (hint != null)
                {
                    return $"{methodName}: {hint}";
                }

                return $"{methodName}: type '{typeName}' exists as '{actualType.FullName}' but cannot be resolved by short name.\n" +
                       $"  Reason: the type is in a namespace; sandbox requires the fully qualified name or a using directive.\n" +
                       $"  Fix: use '{actualType.FullName}' directly, or add 'using {GetNamespace(actualType)}' at the top of your script.";
            }

            // Global-namespace type that should have been resolvable (defense against #1 regression)
            return $"{methodName}: unexpected resolution failure for global type '{typeName}'. This type has no namespace and should be resolvable.\n" +
                   $"  Tip: try findType(\"{typeName}\") and canResolveType(\"{typeName}\") to diagnose.";
        }

        /// <summary>
        /// Extract the namespace from a Type's FullName (everything before the last dot).
        /// </summary>
        private static string GetNamespace(Type type)
        {
            if (type.FullName == null) return "?";
            var lastDot = type.FullName.LastIndexOf('.');
            return lastDot >= 0 ? type.FullName.Substring(0, lastDot) : "(global)";
        }

        /// <summary>
        /// 拆出泛型名的顶层实参（"Stack&lt;A&gt;" → ["A"]，"Dictionary&lt;K, V&gt;" → ["K", "V"]）。
        /// 顶层 = 最外层尖括号内、深度 1 处的逗号分隔；嵌套泛型实参（"List&lt;Dictionary&lt;K,V&gt;&gt;"）
        /// 作为整体返回，由调用方决定是否继续拆。
        /// </summary>
        private static List<string> SplitTopLevelGenericArgs(string typeName)
        {
            // 括号配对骨架保留（只取首个 <...> 组、未闭合输入按既有行为处理），段切分委托
            // ReflectionHelper.SplitAtTopLevelCommas（同一算法曾双写；本消费方自带 .Trim()，
            // 统一为 Trim+跳空段语义后行为不变）。
            var result = new List<string>();
            var lt = typeName.IndexOf('<');
            if (lt < 0) return result;

            var depth = 0;
            var start = lt + 1;
            for (var i = lt; i < typeName.Length; i++)
            {
                var c = typeName[i];
                if (c == '<')
                {
                    depth++;
                }
                else if (c == '>')
                {
                    depth--;
                    if (depth == 0)
                    {
                        result.AddRange(ReflectionHelper.SplitAtTopLevelCommas(typeName, start, i));
                        return result;
                    }
                }
                else if (c == ',' && depth == 1)
                {
                    result.AddRange(ReflectionHelper.SplitAtTopLevelCommas(typeName, start, i));
                    start = i + 1;
                }
            }
            return result;
        }

        /// <summary>
        /// 检查方法名是否支持从参数中提取类型
        /// </summary>
        private static bool IsTypeFromParameterMethod(string methodName)
        {
            foreach (var name in TypeFromParameterMethods)
            {
                if (name == methodName) return true;
            }
            return false;
        }

        /// <summary>
        /// 尝试从第一个参数中提取类型
        /// <para>
        /// 支持三种 LLM 常见的非标准语法：
        /// 1. GetComponent("My.Namespace.Class") - 字符串作为类型名
        /// 2. GetComponent(My.Namespace.Class) - 类型标识符作为参数
        /// 3. GetComponent(typeInstance) - 运行时 System.Type 实例（如 Type.GetType(...) 的返回值，与 C# 的 GetComponent(Type) 重载语义一致）
        /// </para>
        /// </summary>
        /// <returns>
        /// Item1: 解析到的类型（如果成功），否则为 null
        /// Item2: 剩余的参数数组（移除类型参数后）
        /// </returns>
        private static (Type type, object[] remainingArgs) TryExtractTypeFromArgument(object[] args, ExecutionContext context)
        {
            if (args == null || args.Length == 0)
            {
                return (null, args);
            }

            var firstArg = args[0];
            Type resolvedType = null;

            // 情况 1: 参数是 TypeReference（类型标识符，如 GetComponent(Rigidbody)）
            if (firstArg is TypeReference typeRef)
            {
                resolvedType = typeRef.Type;
            }
            // 情况 2: 参数是字符串（类型名，如 GetComponent("Rigidbody")）
            else if (firstArg is string typeName)
            {
                resolvedType = ReflectionHelper.ResolveType(typeName, context.Usings);
            }
            // 情况 3: 参数是运行时 System.Type 实例（如 Type.GetType(...) 的返回值）
            else if (firstArg is Type runtimeType)
            {
                resolvedType = runtimeType;
            }

            if (resolvedType != null)
            {
                // 移除第一个参数（类型参数）
                var remainingArgs = new object[args.Length - 1];
                if (args.Length > 1)
                {
                    Array.Copy(args, 1, remainingArgs, 0, args.Length - 1);
                }
                return (resolvedType, remainingArgs);
            }

            return (null, args);
        }

        #endregion
    }
}
