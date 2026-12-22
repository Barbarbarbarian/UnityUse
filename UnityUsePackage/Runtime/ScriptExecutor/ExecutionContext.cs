#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 执行上下文（内部使用）
    /// </summary>
    public class ExecutionContext
    {
        /// <summary>
        /// 作用域栈
        /// </summary>
        public Stack<VariableScope> ScopeStack { get; } = new Stack<VariableScope>();

        /// <summary>
        /// 当前作用域（栈顶）
        /// </summary>
        public VariableScope CurrentScope => ScopeStack.Peek();

        /// <summary>
        /// 预定义变量（全局，不参与作用域）
        /// </summary>
        public Dictionary<string, object> BuiltinVariables { get; } = new Dictionary<string, object>();

        /// <summary>
        /// using 导入的命名空间列表
        /// </summary>
        public List<string> Usings { get; } = new List<string>();

        /// <summary>
        /// 用户定义的函数（预扫描注册，支持前向引用）
        /// </summary>
        public Dictionary<string, Ast.FunctionDeclaration> UserFunctions { get; } = new Dictionary<string, Ast.FunctionDeclaration>();

        /// <summary>
        /// 当前函数调用深度
        /// </summary>
        public int CallDepth { get; set; }

        /// <summary>
        /// 最大函数调用深度
        /// </summary>
        public int MaxCallDepth { get; set; } = 50;

        /// <summary>
        /// 生命周期闩锁（2026-10 lambda 批次）：Execute 收尾置位。脚本结束后被晚调用的
        /// lambda（ScriptLambda.InvokeBody 入口检查）报干净错误而不是未定义行为——
        /// 典型漏网：惰性 IEnumerable（Where 的产物）存进组件字段后被晚枚举。
        /// </summary>
        public bool IsExecutionComplete { get; set; }

        /// <summary>
        /// 结果数据
        /// </summary>
        public ScriptResultData Result { get; } = new ScriptResultData();

        /// <summary>已捕获输出行的累计字符数（预算记账，不序列化）。</summary>
        private int _outputChars;

        /// <summary>
        /// 捕获一行脚本输出（log()/print()/dump()）。超过行数或字符预算时丢弃并计数，
        /// 防止大量/超长输出把响应撑过协议 256KB 上限——那样整个命令会失败而不是降级。
        /// </summary>
        public void AddOutput(string line)
        {
            if (Result.output.Count >= ScriptResultData.MaxOutputEntries ||
                _outputChars + line.Length > ScriptResultData.MaxOutputTotalChars)
            {
                Result.output_truncated++;
                return;
            }
            Result.output.Add(line);
            _outputChars += line.Length;
        }

        /// <summary>
        /// 记录一个脚本创建的对象。超过条目上限时丢弃并计数（对象已真实创建，只是不进列表）。
        /// </summary>
        public void AddObject(ScriptObjectInfo info)
        {
            RecordCreatedObject($"{info.name} ({info.path ?? "?"}, id={info.instance_id})");

            if (Result.objects.Count >= ScriptResultData.MaxObjectEntries)
            {
                Result.objects_truncated++;
                return;
            }
            Result.objects.Add(info);
        }

        /// <summary>
        /// 记录 AddComponent 创建的组件（计入 512 上限，但不进 objects 列表——那是 GameObject 专用）。
        /// 限流可能由组件洪水触发：环形缓冲若只收 GameObject，纯 AddComponent 洪水的报错会缺失
        /// "最近创建"信息、误导 agent 去查不存在的 GameObject 洪水（2026-10-12）。
        /// </summary>
        public void RecordCreatedComponent(string componentTypeName, string targetName, int targetInstanceId)
        {
            RecordCreatedObject($"{componentTypeName} on {targetName} (id={targetInstanceId})");
        }

        /// <summary>
        /// 记录其它计入上限的创建（new 非 GameObject 的 UnityEngine.Object 派生实例）。
        /// </summary>
        public void RecordCreatedOther(string typeName, int instanceId)
        {
            RecordCreatedObject($"{typeName} (new instance, id={instanceId})");
        }

        // 最近创建环形缓冲（独立于 objects 列表的 200 条上限——超限后列表不再收新条目，
        // "最后 N 个"必须另行留底；限流报错用它指出创建洪水发生在哪。条目是描述字符串：
        // 覆盖全部计入上限的创建物——GameObject/组件/其它 Object 派生，2026-10-12）
        private readonly string?[] _lastCreated = new string?[3];
        private int _lastCreatedIndex;

        private void RecordCreatedObject(string description)
        {
            _lastCreated[_lastCreatedIndex] = description;
            _lastCreatedIndex = (_lastCreatedIndex + 1) % _lastCreated.Length;
        }

        /// <summary>
        /// 最近创建的（最多 3 个）对象描述，按创建时间序（旧→新）；无创建记录返回 null。
        /// 限流报错携带它，agent 能看到创建洪水止于何处（同名/同组件类型重复即失控循环的指纹）。
        /// </summary>
        public string? DescribeLastCreatedObjects()
        {
            var parts = new List<string>();
            for (var i = 0; i < _lastCreated.Length; i++)
            {
                var description = _lastCreated[(_lastCreatedIndex + i) % _lastCreated.Length];
                if (description == null) continue;
                parts.Add(description);
            }
            return parts.Count == 0
                ? null
                : $"Last {parts.Count} created objects: {string.Join("; ", parts)}";
        }

        /// <summary>
        /// 对象创建限流报错文案（上限值 + 当前计数 + 两条出路 + 最近创建对象）。
        /// 本工具的用户是"人类派活的 agent"：三个限流抛错点共用同一文案。
        /// </summary>
        public string BuildObjectCreateLimitExceededMessage()
        {
            var message =
                $"UnityEngine.Object creation limit exceeded ({ObjectCreateCount} creations, " +
                $"max {MaxObjectCreateCount} per script — only GameObject/Component/asset objects " +
                "count; value-type temporaries like Vector3/Color are not limited). " +
                "To proceed: ask the user to raise the limit in Tools > UnityUse > Control Panel (Script Execution Limits), " +
                "or split the work into multiple smaller scripts / execute_script batches.";
            var last = DescribeLastCreatedObjects();
            return last != null ? message + " " + last : message;
        }

        /// <summary>
        /// 运行期产生的 llm_hints（2026-10-12）：静态预扫只能按源码形态提示，运行期才知道
        /// 的真相（如 GameObject.Find 实际落空）在这里追加，由 ScriptCommands 在执行完成后
        /// 汇入结果 llm_hints——与源码级提示同一通道、同一渲染。
        /// </summary>
        public readonly List<LlmHint> RuntimeHints = new();

        /// <summary>
        /// NU-95：FindObjectsOfType / FindObjectOfType 空结果的 HideFlags.DontSave 核实检测，
        /// 按所查类型每脚本一次（同类型反复调用不重复扫描）。
        /// </summary>
        internal readonly HashSet<Type> DontSaveFindProbed = new();

        /// <summary>
        /// NU-124：以抽象基类为类型实参的 GetComponent 家族空结果披露，按（类型、目标名）
        /// 每脚本提示一次——遍历/轮询里同一对象反复落空、或 GetComponent 与 GetComponents 先后
        /// 落空，都不重复挂提示。
        /// </summary>
        internal readonly HashSet<(string Type, string Target)> AbstractLookupReported = new();

        /// <summary>
        /// NU-151：TMP 组件默认字体披露，按组件类型每脚本提示一次——批量建 33 个
        /// TextMeshProUGUI 的场景不逐个刷屏。
        /// </summary>
        internal readonly HashSet<string> TmpDefaultFontHintReported = new();

        /// <summary>
        /// 由脚本 lambda 支撑的惰性序列（NU-100）：方法调用带 lambda 实参、或接收者/实参已是此类
        /// 序列，且返回非集合的 IEnumerable 时登记（ExecutorBase.EvaluateMethodCall）。脚本收尾时
        /// 只对从 return_value 可达的登记对象做实体化（LazyResultMaterializer）。靠登记而不是
        /// 探测：不登记就分不出"建在 lambda 上"与"普通的惰性序列"（Skip/Take），后者不该动。
        /// 按对象身份比较。
        /// </summary>
        internal readonly HashSet<object> LambdaBackedSequences = new(RefEqualityComparer.Instance);

        internal bool IsLambdaBackedSequence(object? value) =>
            value != null && LambdaBackedSequences.Contains(value);

        /// <summary>惰性 = 是 IEnumerable、但不是已物化的集合（ICollection）、也不是字符串。</summary>
        internal void RegisterLazySequence(object? result)
        {
            if (result is IEnumerable sequence && !(result is ICollection) && !(result is string))
                LambdaBackedSequences.Add(sequence);
        }

        /// <summary>
        /// 默认导入的命名空间（无需脚本中显式 using）。
        /// 2026-10-14 核心短名表（CoreTypeNames）移除后的新口径：类型解析纯 using 化，
        /// 默认集 = Unity 命名空间 + .NET ImplicitUsings 安全子集（System.Collections.Generic /
        /// System）。此前 System 一度被撤出——扩展方法按命名空间前缀扫描会让 System.Linq
        /// 扩展免 using 可用；前缀匹配已改为精确（与 C# 的 using 不递归一致），该冲突消除，
        /// System 回归（裸 String/Convert/Action/Math/Attribute 等从"后缀碰运气"变为顺序确定）。
        /// UnityEngine 排最前 → 裸 Object/Random 钉在 UnityEngine 侧（与旧核心表结果一致）。
        /// 解析顺序：usings（默认+显式，插入序即优先级）→ 全局命名空间类型 → 唯一后缀兜底。
        /// </summary>
        private static readonly string[] DefaultNamespaces = new[]
        {
            "UnityEngine",
#if UNITY_EDITOR
            // 编辑器下默认导入 UnityEditor（AssetDatabase 等短名直达）；
            // Player 构建不编译此项，UnityEditor 程序集本就不存在于 Player
            "UnityEditor",
#endif
            "System.Collections.Generic",
            "System"
        };

        public ExecutionContext()
        {
            // 初始化全局作用域
            ScopeStack.Push(new VariableScope());

            // 导入默认命名空间
            foreach (var ns in DefaultNamespaces)
            {
                Usings.Add(ns);
            }
        }

        /// <summary>
        /// 进入新作用域
        /// </summary>
        public void EnterScope()
        {
            ScopeStack.Push(new VariableScope());
        }

        /// <summary>
        /// 进入函数体作用域（NU-122）：与普通块的区别仅在 IsFunctionScope 置位——
        /// 该标志界定独立声明空间（函数体与其嵌套块一侧，全局顶层/其他函数另一侧），
        /// 只影响声明冲突判定，不影响变量解析（读取仍沿栈内层优先、可及全局）
        /// </summary>
        public void EnterFunctionScope()
        {
            ScopeStack.Push(new VariableScope { IsFunctionScope = true });
        }

        /// <summary>
        /// 离开当前作用域
        /// </summary>
        public void ExitScope()
        {
            if (ScopeStack.Count > 1)
            {
                ScopeStack.Pop();
            }
        }

        /// <summary>
        /// 检查变量是否在当前作用域已存在（用于检测同级重复声明）
        /// </summary>
        public bool IsVariableDeclaredInCurrentScope(string name)
        {
            return CurrentScope.Variables.ContainsKey(name);
        }

        /// <summary>
        /// 检查变量是否在父作用域已存在（用于检测子作用域隐藏父作用域变量）。
        /// NU-122：最近的函数边界（IsFunctionScope）界定"本声明空间"——边界之上的
        /// 作用域（全局顶层、其他函数的栈帧）不参与冲突判定，函数局部与顶层变量
        /// 同名合法（C# 方法局部 vs 字段的遮蔽语义）。此前逐层查到全局且在执行期
        /// 对全局"当前内容"求值：顶层变量声明之前调用正常、之后调用才抛
        /// already declared——顺序依赖报错 + 已执行的副作用不回滚。无函数边界时
        ///（顶层、顶层块、lambda）保持旧行为全链检查。
        /// </summary>
        public bool IsVariableDeclaredInParentScopes(string name)
        {
            var scopes = ScopeStack.ToArray();   // LIFO：[0]=当前，末尾=全局
            int limit = scopes.Length - 1;       // 默认：全部父作用域（旧行为）
            for (int i = 0; i < scopes.Length; i++)
            {
                if (scopes[i].IsFunctionScope) { limit = i; break; }
            }
            for (int i = 1; i <= limit; i++)
            {
                if (scopes[i].Variables.ContainsKey(name))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 在当前作用域声明变量
        /// </summary>
        public void DeclareVariable(string name, object? value)
        {
            CurrentScope.Variables[name] = value;
        }

        /// <summary>
        /// 在当前作用域声明变量（带类型绑定）。kind 标注绑定来源（显式标注 vs var
        /// 初始化值绑定），赋值失败消息按来源区分措辞。
        /// </summary>
        public void DeclareVariable(string name, object? value, Type declaredType,
            VariableBindingKind kind = VariableBindingKind.Explicit)
        {
            CurrentScope.Variables[name] = value;
            CurrentScope.VariableTypes[name] = declaredType;
            CurrentScope.VariableBindingKinds[name] = kind;
        }

        /// <summary>
        /// 获取变量的声明/绑定类型。槽位感知（2026-10 var 语义收紧）：先找到持有
        /// Variables 槽位的作用域，再读同一作用域的 VariableTypes——函数局部同名变量
        /// 不再误读全局的绑定（此前按 VariableTypes 独立沿链查找，内层无类型条目时
        /// 会漏到外层，把局部赋值错按全局绑定判罚）。
        /// </summary>
        public Type? GetVariableDeclaredType(string name)
        {
            foreach (var scope in ScopeStack)
            {
                if (!scope.Variables.ContainsKey(name)) continue;
                // 槽位所在作用域没有类型条目 → 该变量无绑定（动态槽位）
                return scope.VariableTypes.TryGetValue(name, out var type) ? type : null;
            }
            return null;
        }

        /// <summary>
        /// 获取变量类型绑定的来源（与 GetVariableDeclaredType 同一槽位感知语义）。
        /// 仅在 GetVariableDeclaredType 非 null 时有意义；无条目默认 Explicit。
        /// </summary>
        public VariableBindingKind GetVariableBindingKind(string name)
        {
            foreach (var scope in ScopeStack)
            {
                if (!scope.Variables.ContainsKey(name)) continue;
                return scope.VariableBindingKinds.TryGetValue(name, out var kind)
                    ? kind : VariableBindingKind.Explicit;
            }
            return VariableBindingKind.Explicit;
        }

        /// <summary>
        /// 模式变量绑定（2026-10 is T x / case T x 批次）：declare-or-assign——当前作用域
        /// 已有同名槽位则原地写值并重绑类型（循环内重复求值安全），否则在当前作用域声明。
        /// 只看当前作用域：外层同名变量被本作用域的绑定遮蔽（C# 模式变量作用域的近似）。
        /// </summary>
        public void BindPatternVariable(string name, object? value, Type type)
        {
            if (CurrentScope.Variables.ContainsKey(name))
            {
                CurrentScope.Variables[name] = value;
                CurrentScope.VariableTypes[name] = type;
                CurrentScope.VariableBindingKinds[name] = VariableBindingKind.Initializer;
            }
            else
            {
                DeclareVariable(name, value, type, VariableBindingKind.Initializer);
            }
        }

        /// <summary>
        /// 设置变量值（从当前作用域向上查找）
        /// </summary>
        public bool SetVariable(string name, object value)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.ContainsKey(name))
                {
                    scope.Variables[name] = value;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 获取变量值（从当前作用域向上查找）
        /// </summary>
        public bool TryGetVariable(string name, out object? value)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.TryGetValue(name, out value))
                    return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// 检查变量是否存在（从当前作用域向上查找）
        /// </summary>
        public bool ContainsVariable(string name)
        {
            foreach (var scope in ScopeStack)
            {
                if (scope.Variables.ContainsKey(name))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 获取所有变量（用于兼容旧代码）
        /// </summary>
        [Obsolete("Use TryGetVariable instead")]
        public Dictionary<string, object?> Variables => CurrentScope.Variables;

        /// <summary>
        /// 开始时间（慢语句统计用）
        /// </summary>
        public DateTime StartTime { get; set; }

        /// <summary>
        /// 语句边界回调（每条顶层语句执行前由 Executor 调用）。Editor 侧注入取消进度条；
        /// null（默认，含 Player 全部场景）时零开销。脚本没有墙钟超时——失控防线是
        /// MaxLoopCount/MaxCallDepth/MaxObjectCreateCount 等确定性护栏 + 本回调的人工取消。
        /// </summary>
        public Action? OnStatementBoundary;

        /// <summary>
        /// 循环计数器
        /// </summary>
        public int LoopCount { get; set; }

        /// <summary>
        /// 最大循环次数
        /// </summary>
        public int MaxLoopCount { get; set; } = 10000;

        /// <summary>
        /// 返回值里每个序列的元素上限的默认值（控制面板"Execution Limits"的"重置默认"同源）。
        /// </summary>
        public const int DefaultMaxReturnedSequenceLength = 100;

        /// <summary>
        /// 返回值里每个序列（数组 / 有长度的集合，任意嵌套深度）的元素上限；惰性序列的隐式实体化
        /// 也以它为界（LazyResultMaterializer）。大结果直接读进上下文会把它撑爆，而只拦隐式那条路
        /// 的话一个 .ToList() 就绕过去了。Editor 侧由 ExecutorSettings 从控制面板注入——这是护栏，
        /// 脚本不得自抬（见 RuntimeTypeGuard）；Runtime 侧用默认值。
        /// </summary>
        public int MaxReturnedSequenceLength { get; set; } = DefaultMaxReturnedSequenceLength;

        /// <summary>
        /// scratch 文件写（writeText/writeBytes，NU-182 v1）单次/脚本累计上限的默认值。
        /// Editor 侧由 ExecutorSettings 从控制面板注入；Runtime（Player）侧用默认值——
        /// 但 scratch 写本身 Editor-only，Player 上内建直接拒绝。
        /// </summary>
        public const int DefaultMaxScratchWriteBytes = 16 * 1024 * 1024;
        public const int DefaultMaxScratchWriteBytesPerScript = 64 * 1024 * 1024;

        /// <summary>
        /// scratch 文件写的单次字节上限。护栏——脚本不得自抬
        /// （RuntimeTypeGuard 封 ExecutorSettings 属性 + EditorPrefs 键前缀嗅探）。
        /// </summary>
        public int MaxScratchWriteBytes { get; set; } = DefaultMaxScratchWriteBytes;

        /// <summary>scratch 文件写的脚本累计字节上限（同上，护栏）。</summary>
        public int MaxScratchWriteBytesPerScript { get; set; } = DefaultMaxScratchWriteBytesPerScript;

        /// <summary>本脚本已写出的 scratch 字节累计（预算计数器，每脚本清零）。</summary>
        public long ScratchWriteByteCount { get; set; }

        /// <summary>
        /// 对象创建计数
        /// </summary>
        public int ObjectCreateCount { get; set; }

        /// <summary>
        /// 最大对象创建数
        /// </summary>
        // 512：城堡/关卡搭建类真实工作流（README 使用案例）的对象量级，100 会误伤；
        // 护栏性质不变（失控防线仍是超时 + MaxLoopCount，此处为第三层纵深）。
        // 注意与 Editor 侧 ExecutorSettings.DefaultMaxObjectCreateCount 保持同步（跨编译域无法合一）。
        public int MaxObjectCreateCount { get; set; } = 512;

        /// <summary>
        /// 慢语句警告阈值（毫秒），0 表示禁用
        /// </summary>
        public int SlowStatementThresholdMs { get; set; } = 100;

        /// <summary>
        /// 慢语句警告列表
        /// </summary>
        public List<SlowStatementWarning> SlowStatementWarnings { get; } = new List<SlowStatementWarning>();

        /// <summary>
        /// 上下文物体路径（可选）
        /// </summary>
        public string? ContextObjectPath { get; set; }

        /// <summary>
        /// 当前执行的脚本行号（用于错误报告）
        /// </summary>
        public int CurrentLine { get; set; }

        /// <summary>
        /// 当前执行的脚本列号（用于错误报告）
        /// </summary>
        public int CurrentColumn { get; set; }

        /// <summary>
        /// 源代码按行拆分的数组（用于代码上下文显示）
        /// </summary>
        public string[]? SourceLines { get; set; }

        /// <summary>
        /// 获取指定行号的代码上下文（前后各 2 行）
        /// </summary>
        public string? GetCodeContext(int line) => FormatCodeContext(SourceLines, line);

        /// <summary>
        /// 按行数组渲染代码上下文（前后各 2 行，出错行带 "// ← here"）。独立成静态函数：
        /// 行坐标与行数组必须配套——@param 注入脚本的错误换算回调用方坐标后，要拿调用方
        /// 的原始脚本来渲染（ScriptCommands.RemapLinesToSource）
        /// </summary>
        public static string? FormatCodeContext(string[]? lines, int line)
        {
            if (lines == null || lines.Length == 0 || line <= 0 || line > lines.Length)
                return null;

            var sb = new System.Text.StringBuilder();
            int startLine = System.Math.Max(1, line - 2);
            int endLine = System.Math.Min(lines.Length, line + 2);

            for (int i = startLine; i <= endLine; i++)
            {
                var lineContent = lines[i - 1];
                lineContent = lineContent.TrimEnd('\r');

                if (i == line)
                {
                    sb.AppendLine($"> {i,3} | {lineContent}  // ← here");
                }
                else
                {
                    sb.AppendLine($"  {i,3} | {lineContent}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 检查循环是否超限（每轮循环体执行前调用；达限后恒 true）
        /// </summary>
        public bool CheckLoopLimit()
        {
            LoopCount++;
            return LoopCount > MaxLoopCount;
        }

        /// <summary>
        /// 检查对象创建限制
        /// </summary>
        public bool CheckObjectCreateLimit()
        {
            ObjectCreateCount++;
            return ObjectCreateCount > MaxObjectCreateCount;
        }
    }
}