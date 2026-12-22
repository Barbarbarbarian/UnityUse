#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// LLM 提示信息
    /// </summary>
    [Serializable]
    public class LlmHint
    {
        /// <summary>
        /// 提示代码（注册表唯一定义，见 <see cref="HintCodes"/>；如 GAMEOBJECT_FIND）
        /// </summary>
        public string code = "";

        /// <summary>
        /// 警告信息
        /// </summary>
        public string message = "";

        /// <summary>
        /// 建议修正方式
        /// </summary>
        public string suggestion = "";

        /// <summary>
        /// 关联位置（NU-115 结构化字段，替代"行号写进文案再正则拆出"）：hint 的主位置
        ///（如 EXCEPTION_CAUGHT 的 throw 行）。1-based 调用方坐标（@param 前导由
        /// RemapLinesToSource 按字段换算）。无位置为 null。
        /// </summary>
        public int? line;

        /// <summary>
        /// 次位置（如 EXCEPTION_CAUGHT 的 catch 子句行）；无则 null。
        /// </summary>
        public int? line2;

        /// <summary>
        /// 类别（HintPipeline.Apply 盖章）：diagnostic / result / notice——只影响排序。
        /// </summary>
        public string category = "";

        /// <summary>
        /// 去重键（NU-115）：同一 code 按参数变化时由发射点提供（如查找名），会话抑制
        /// 与响应内 ×N 聚合按 (code + dedupKey) 分键。不进线协议。无键为 null。
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public string? dedupKey;

        /// <summary>Pipeline 内部簿记：本响应内同键出现次数。不进线协议。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public int ResponseRepeatCount;

        /// <summary>Pipeline 内部簿记：全会话累计次数（短讯渲染用）。不进线协议。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public int SessionTotalCount;

        /// <summary>Pipeline 内部簿记：本条已转短讯形态。不进线协议。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool Suppressed;
    }

    /// <summary>
    /// LLM 常见错误模式检查器
    /// 扫描脚本中常见的 LLM 生成错误，返回提示信息
    /// </summary>
    internal static class LlmHintChecker
    {
        // SYNTAX_DEGRADED / FromCompilerNotes / Program.CompilerNotes 已随 NU-115 拆除：
        // try/catch/throw 2026-10 转正后降级备注再无生产者（死通道—— CompilerNotes 零写入，
        // hint 恒不出现）；"catch 真实语义"的锁定改由 ExecutorTryCatchTests 承担。

        // C# 上下文关键字（2026-10-25 提示批次；NU-115 自命令层收编）：await/async/yield
        // 不是 UCMD 关键字（合法标识符，与 C# 一致），但事故形态（await Foo() / async 修饰 /
        // yield return）解析必败——仅在解析失败分支匹配追加，合法标识符用法不会到达那里
        private static readonly Regex AwaitRegex = new Regex(@"\bawait\b", RegexOptions.Compiled);
        private static readonly Regex YieldIteratorRegex = new Regex(@"\byield\s+(?:return|break)\b", RegexOptions.Compiled);
        private static readonly Regex AsyncModifierRegex = new Regex(@"\basync\b", RegexOptions.Compiled);

        /// <summary>
        /// 解析失败路径的定向提示汇总（NU-115 收编——触发条件与 hint 工厂同归检查器，
        /// 此前正则在 Editor 命令层、工厂在 Runtime，条件/文案分家）。调用方保证：
        /// antlrErrors 非空（解析确实失败了）。
        /// </summary>
        public static void ApplyParseFailureHints(List<LlmHint> hints, string script,
            System.Collections.Generic.List<Antlr.AntlrParseError> antlrErrors)
        {
            // LAMBDA_SYNTAX / SWITCH_EXPRESSION 定向提示已退役（2026-10 T2 批次）：
            // 语句体 lambda 与 switch 表达式均已合法，两提示文案（"不支持"）对合法
            // 脚本为假——解析失败路径不再需要专门的 =>/switch { 指路
            if (AwaitRegex.IsMatch(script))
                hints.Add(AwaitSyntaxHint());
            if (YieldIteratorRegex.IsMatch(script))
                hints.Add(YieldSyntaxHint());
            if (AsyncModifierRegex.IsMatch(script))
                hints.Add(AsyncSyntaxHint());
            // 命名参数事故形态（2026-11-25 NU-71 裁决②尾巴）：Foo(x: 1) 解析必败，1.0 冻结
            // "不支持"。冒号形态需掩码匹配（字面量里的 "time: 5" 不得触发）
            if (HasNamedArgumentCall(script))
                hints.Add(NamedArgumentsHint());
            // 未闭合字符串（NU-99）：报错本身只说"哪里没闭合"，这里补上反误判信息
            //（语句可以跨行、字符串里的换行怎么写）。插在最前——它是本次失败的直接原因
            if (antlrErrors.Any(e => e.UnterminatedString))
                hints.Insert(0, UnterminatedStringHint());
            // 多字符 char 字面量（NU-109）：定向报错已换掉级联，这里补"用字符串写 <$ 这类
            // 多字符文本"的指路（插最前，它是本次失败的直接原因）
            if (antlrErrors.Any(e => e.MultiCharLiteral))
                hints.Insert(0, MultiCharLiteralHint());
            // 数组泛型实参（NU-123）：解析失败且源码含该形状时给定向提示，并抑制该场景的
            // LINQ_MISSING_USING presence 误报（脚本没有任何 LINQ 调用也挂）
            ApplyArrayGenericArgumentHint(hints, script);
        }

        /// <summary>
        /// 解析失败路径的 lambda 定向提示（2026-10 lambda 批次，替代已移除的 ARROW_FUNCTION
        /// 无条件正则）：仅当 antlrErrors 非空且源含 '=>' 时由调用方追加。最常见的失败形态是
        /// 语句体 lambda；合法的表达式体不会走到这里
        /// </summary>
        // LambdaSyntaxHint / SwitchExpressionHint 已退役（2026-10 T2 批次）：语句体
        // lambda 与 switch 表达式均已合法，两提示的"不支持"文案对合法脚本为假
        //（SWITCH_STATEMENT/ARROW_FUNCTION 同款教训）

        public static LlmHint AwaitSyntaxHint()
        {
            return new LlmHint
            {
                code = HintCodes.AwaitSyntax,
                message = "The script failed to parse and contains 'await' — async/await is not " +
                          "supported: UCMD executes synchronously to completion on the editor main thread.",
                suggestion = "Drop await and use the result directly (var r = Foo();). For real waiting, " +
                             "split into multiple execute_script calls and poll agent-side (a Bash sleep " +
                             "keeps the editor running and frames advancing)."
            };
        }

        /// <summary>
        /// 解析失败路径的 yield 定向提示（2026-10-25）：yield return/break 解析必败
        ///（yield 是 C# 上下文关键字，UCMD 里是合法标识符）
        /// </summary>
        public static LlmHint YieldSyntaxHint()
        {
            return new LlmHint
            {
                code = HintCodes.YieldSyntax,
                message = "The script failed to parse and contains 'yield return'/'yield break' — " +
                          "iterator blocks are not supported.",
                suggestion = "Collect into a List and return it: function List<int> Gen() { " +
                             "var l = new List<int>(); l.Add(1); return l; } — consume with foreach."
            };
        }

        /// <summary>
        /// 解析失败路径的 async 定向提示（2026-10-25）：async 修饰的函数声明解析必败
        ///（async 是 C# 上下文关键字，UCMD 里是合法标识符）
        /// </summary>
        public static LlmHint AsyncSyntaxHint()
        {
            return new LlmHint
            {
                code = HintCodes.AsyncSyntax,
                message = "The script failed to parse and contains 'async' — async modifiers are not " +
                          "supported: UCMD scripts run synchronously to completion.",
                suggestion = "Drop async (and await): call the function directly. For timing/orchestration " +
                             "use run_usl (frame-driven sequences); for host-side waiting split into " +
                             "multiple execute_script calls with agent-side polling."
            };
        }

        /// <summary>
        /// 解析失败路径的命名参数定向提示（2026-11-25 NU-71 裁决②尾巴）：命名参数
        /// Foo(name: value) 解析必败，1.0 冻结"不支持"（1.x 可作纯加法引入，NU-68 替换
        /// 政策——不改任何 1.0 合法脚本含义）。触发条件由调用方保证：antlrErrors 非空。
        /// 与 AWAIT_SYNTAX 等同族，但判定走括号上下文栈扫描（见 HasNamedArgumentCall）
        /// </summary>
        public static LlmHint NamedArgumentsHint()
        {
            return new LlmHint
            {
                code = HintCodes.NamedArguments,
                message = "The script failed to parse and contains named arguments (Foo(name: value)) — " +
                          "named arguments are not supported in UCMD (frozen at 1.0).",
                suggestion = "Pass arguments positionally in declaration order: Foo(1, \"x\") instead of " +
                             "Foo(count: 1, name: \"x\") — check the parameter list with script_ref if unsure"
            };
        }

        // NU-123：数组类型做泛型实参（new List<int[]>() / Dictionary<string, int[]>）解析必败，
        // 报错只说 Unexpected token ']'。定向提示点名形状与替代写法；该场景的
        // LINQ_MISSING_USING presence 误报由 ApplyArrayGenericArgumentHint 一并抑制
        private static readonly Regex ArrayGenericArgRegex = new(
            @"\[\s*\]\s*>|\[\s*,\s*\]\s*>", RegexOptions.Compiled);

        // NU-153：字面量内容里的双反斜杠+转义样字符（\\x / \\n / \\u …）——C# 转义习惯
        // 写进 verbatim 字面量会原样落盘两个反斜杠+字母
        private static readonly Regex DoubledEscapeRegex = new(
            @"\\\\[xuUnrt0]", RegexOptions.Compiled);

        /// <summary>
        /// NU-153 判定：只扫字符串字面量的内容（UCMD 无转义处理，每个未配对引号即开闭——
        /// 与词法器的 STRING 语义一致）；注释与代码区不看。判定独立成函数供单测直测
        /// </summary>
        public static bool HasDoubledEscapeSequence(string script)
        {
            if (string.IsNullOrEmpty(script)) return false;
            var contents = new System.Text.StringBuilder();
            var inString = false;
            for (var i = 0; i < script.Length; i++)
            {
                var ch = script[i];
                if (inString)
                {
                    if (ch == '"') inString = false;
                    else contents.Append(ch);
                    continue;
                }
                if (ch == '"') { inString = true; continue; }
                if (ch == '/' && i + 1 < script.Length && script[i + 1] == '/')
                {
                    while (i < script.Length && script[i] != '\n') i++;   // 行注释吞到行尾
                }
            }
            return DoubledEscapeRegex.IsMatch(contents.ToString());
        }

        public static LlmHint DoubledEscapeHint()
        {
            return new LlmHint
            {
                code = HintCodes.DoubledEscapeInLiteral,
                message = "A string literal contains a doubled backslash sequence (e.g. \\\\x, \\\\n, \\\\u) — " +
                          "UCMD string literals are verbatim (no escape processing), so it lands exactly as " +
                          "written: two characters (backslash backslash) plus the letter.",
                suggestion = "If you intended an escape sequence (newline, unicode escape, tab), use a SINGLE " +
                             "backslash. If you intended a literal backslash (Windows path, regex), this is " +
                             "correct and the hint can be ignored. Doubled sequences in generated text values " +
                             "are the usual accidental case — check the landed value with get_object."
            };
        }

        /// <summary>
        /// 空的 [] 紧贴 '&gt;'——只在泛型实参位置出现（索引 [i] 括号内有内容，不匹配；
        /// 字面量/注释已掩码）。判定独立成函数供单测直测
        /// </summary>
        public static bool HasArrayGenericArgument(string script)
        {
            if (string.IsNullOrEmpty(script)) return false;
            return ArrayGenericArgRegex.IsMatch(MaskLiteralsAndComments(script));
        }

        /// <summary>
        /// NU-123 调用方入口：解析失败且源码含数组泛型实参形状时，追加定向提示并
        /// 移除 LINQ_MISSING_USING（此时它是无验证的 presence 匹配——atp2 的结构脚本
        /// 无任何 LINQ 调用也挂上了）。触发条件由调用方保证：antlrErrors 非空
        /// </summary>
        public static void ApplyArrayGenericArgumentHint(List<LlmHint> hints, string script)
        {
            if (!HasArrayGenericArgument(script)) return;
            hints.RemoveAll(h => h.code == HintCodes.LinqMissingUsing);
            hints.Add(ArrayGenericArgumentHint());
        }

        public static LlmHint ArrayGenericArgumentHint()
        {
            return new LlmHint
            {
                code = HintCodes.ArrayGenericArgument,
                message = "The script failed to parse and uses an array type as a generic type argument " +
                          "(e.g. new List<int[]>() / Dictionary<string, int[]>) — not supported; the parser " +
                          "reports it as an unspecific 'Unexpected token ]'.",
                suggestion = "Nest instead: List<List<int>>, or store coordinate pairs as List<Vector2> " +
                             "(or a small struct). Jagged array declarations themselves (int[][]) are supported."
            };
        }

        /// <summary>
        /// 解析失败路径的未闭合字符串定向提示（NU-99）：词法器对缺闭合引号是容忍的，
        /// 报错落在下一行的闭合引号或 EOF 上。触发条件由调用方保证
        ///（AntlrParseError.UnterminatedString）。文案必须写明"语句可以跨行"——缺这句时
        /// agent 会从"多行语句报错"反推出续行不支持（NU-90 的误报正是如此）
        /// </summary>
        public static LlmHint UnterminatedStringHint()
        {
            return new LlmHint
            {
                code = HintCodes.UnterminatedString,
                message = "The script failed to parse because a string literal is not closed — a regular " +
                          "string cannot contain a raw line break (an unbalanced quote can also mean the " +
                          "shell transport ate one).",
                suggestion = "Close the string on the same line. For a line break inside the text write \\n; " +
                             "for multi-line text use a verbatim string @\"...\" or an interpolated string " +
                             "$\"...\" (both may span lines). Statements themselves MAY span lines — break " +
                             "after an operator/dot/comma/open bracket, or start the next line with the operator."
            };
        }

        /// <summary>
        /// 多字符 char 字面量的定向提示（NU-109）：'ab' 不匹配 CHAR 规则，碎片 token 让语法层
        /// 只报裸 "Unexpected token: '"'"。触发条件由调用方保证（AntlrParseError.MultiCharLiteral）。
        /// 高频现场是 PPtr&lt;T&gt; 类泛型字段名要写 "&lt;$"（字符串）而非多字符 char。
        /// </summary>
        public static LlmHint MultiCharLiteralHint()
        {
            return new LlmHint
            {
                code = HintCodes.MultiCharLiteral,
                message = "The script failed to parse because a character literal holds more than one " +
                          "character — a char holds exactly one.",
                suggestion = "Use a string literal for multi-character text (\"ab\", \"<$\") — or a single " +
                             "character if a char is intended. C# rejects multi-character char literals too (CS1012)."
            };
        }

        /// <summary>
        /// 命名参数事故形态判定（实参位锚定的括号上下文栈扫描）：仅当 ident: 的 ident
        /// 紧跟在「括号层内、最近开括号是 ( 」的实参起始位（( 之后，或该 ( 层内的逗号
        /// 之后）才判命中。关键区分：逗号在 {} 内是对象初始化器属性分隔——UCMD 匿名
        /// 对象 name: 属性合法，{ a: 1, b: 2 } 的 "b:" 不得命中（首轮正则版
        /// (?<=[(,]\s*) 恰被这个逗号击穿，headless 误报守卫抓回）。三元 a : b /
        /// switch 的 case X:/default:（ident 非实参起始）天然不落网；字面量/注释先掩码
        /// </summary>
        public static bool HasNamedArgumentCall(string script)
        {
            if (string.IsNullOrEmpty(script)) return false;
            var s = MaskLiteralsAndComments(script);
            var stack = new System.Collections.Generic.Stack<char>();
            bool argStart = false;
            int i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (c == '(' || c == '{' || c == '[')
                {
                    stack.Push(c);
                    argStart = c == '(';   // 只有 ( 层开启实参位；{ [ 的首个元素不是实参
                    i++;
                    continue;
                }
                if (c == ')' || c == '}' || c == ']')
                {
                    if (stack.Count > 0) stack.Pop();
                    argStart = false;
                    i++;
                    continue;
                }
                if (c == ',')
                {
                    // ( 层内的逗号 = 实参分隔 → 下一个 token 重新进入实参位判定
                    argStart = stack.Count > 0 && stack.Peek() == '(';
                    i++;
                    continue;
                }
                if (argStart && (char.IsLetter(c) || c == '_'))
                {
                    int j = i;
                    while (j < n && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                    int k = j;
                    while (k < n && char.IsWhiteSpace(s[k])) k++;
                    if (k < n && s[k] == ':') return true;
                    // 该实参位被普通表达式占据：其后表达式内部的 ':'（三元等）不再判定
                    argStart = false;
                    i = j;
                    continue;
                }
                i++;
            }
            return false;
        }

        /// <summary>
        /// 已知的 LLM 错误模式（正则预编译）
        /// </summary>
        private static readonly (string Code, Regex Regex, string Message, string Suggestion)[] Patterns =
        {
            (
                // 2026-09 能力分面：读反射（Get*/GetValue/typeof/BindingFlags）已放行，不再提示。
                // 只提示真正会被拦截的形态：SetValue 写、InvokeMember 任意调用、Assembly 装载
                //（静态文本匹配可能误报项目自有的 SetValue 方法——仅提示，运行时守卫才做准确判定）
                "REFLECTION_USAGE",
                new Regex(@"\.(SetValue|InvokeMember)\s*\(|Assembly\.Load", RegexOptions.Compiled),
                "Reflection READS are allowed (GetFields/GetField/GetValue/typeof...), but SetValue writes, InvokeMember arbitrary calls, and Assembly.Load are blocked.",
                "Writes must go through the designated channels: Unity object + serialized field -> PropUtils.SetProperty(obj, \"fieldName\", value) (Editor, Undo+persistent); plain C# object / non-serialized field / Player -> DebugUtils.SetFieldValue(obj, \"fieldName\", value). Assembly.Load is forbidden"
            ),
            // TMP_TEXT 已删除（2026-11-27 NU-124）：预扫文案"GetComponent<TMP_Text>() returns null"
            // 与事实相反——查找匹配派生组件，挂在 TextMeshPro / TextMeshProUGUI 的对象上返回的
            // 就是它们（SKILL 还把这个写法当推荐）。presence 预扫断言不了运行期结果；空结果的
            // 披露改到真正落空的那一刻（UnityMethodInvoker.DiscloseEmptyLookup，抽象基类类型实参
            // 且结果为 null / 空数组才提示）。同批另两条属实，保留
            (
                "ADD_COMPONENT_TMP_TEXT",
                new Regex(@"AddComponent\s*<\s*TMP_Text\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text is an abstract base class and cannot be used with AddComponent.",
                "Use AddComponent<TextMeshProUGUI>() or AddComponent<TextMeshPro>()"
            ),
            (
                "NEW_TMP_TEXT",
                new Regex(@"\bnew\s+TMP_Text\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text is an abstract base class and cannot be instantiated.",
                "Use new GameObject().AddComponent<TextMeshProUGUI>()"
            ),
            // ARROW_FUNCTION 已移除（2026-10 lambda 批次）：表达式体 lambda 现在是合法语法，
            // 无条件正则会对所有合法脚本误报。定向提示改为解析失败路径的 LAMBDA_SYNTAX
            //（ScriptCommands 在 antlrErrors 非空且源含 '=>' 时追加，见 LambdaSyntaxHint）
            // TRY_CATCH 规则已移除（2026-08）：try/catch/finally/throw 现在"解析接受 + 降级执行"——
            // try 块按普通块执行，catch/finally/throw 被丢弃（解析时有 Debug.LogWarning 提示），
            // 异常照常终止脚本。不再需要提示 AI 避免写 try-catch。
            // CSHARP_FUNCTION_DEF 已移除（2026-10 修饰词吸收批次）：public/private/protected/
            // internal/static 在函数与类型化声明位被语法层解析丢弃，`static string GetPath(...)`
            // 是合法可执行脚本——无条件正则会对每个这类合法脚本误报"不支持访问修饰符"
            //（SWITCH_STATEMENT/ARROW_FUNCTION 同款教训）。语义词（async/virtual/override/
            // abstract/partial/unsafe）仍拒绝：async 由解析失败路径的 ASYNC_SYNTAX 覆盖，
            // 类模型词无高频证据、不加提示（证据驱动，先有摩擦再加）
            (
                "THREADING_BLOCK",
                new Regex(@"Thread\.Sleep\s*\(|SpinWait\.SpinUntil|Monitor\.Wait\s*\(|\.WaitOne\s*\(|Task\.Delay\s*\(|new\s+(?:System\.Threading\.)?(?:Mutex|Semaphore|AutoResetEvent|ManualResetEvent|EventWaitHandle)\b", RegexOptions.Compiled),
                "UCMD runs interpreted on the editor main thread; blocking calls like Thread.Sleep freeze the whole editor (the cooperative timeout checks at statement boundaries — stuck inside a single call it cannot fire, not even logs get out).",
                "Split waiting across calls: UnityUse execute_script a.ucmd; sleep 5; UnityUse execute_script b.ucmd — during the Bash sleep the editor keeps running and frames advance (each CLI call pumps a frame); poll agent-side for the condition (get_object / get_logs)"
            ),
            // HINT-GAMEOBJECT_FIND 不在静态表里：按实际查找名字面量插值，见 Check() 的特判
            (
                "DOMAIN_RELOAD",
                // 单条字面量（避免 Roslyn 对 @"..." + 多行连接的行为分歧——
                // 曾实测部分段在 Unity 编译产物里静默丢失，见 2026-08 调试记录）
                new Regex(
                    @"isPlaying\s*=\s*(?:true|false)|isPlayingOrWillChangePlaymode\s*=\s*|AssetDatabase\.(?:ImportAsset|Refresh|SaveAssets|MoveAsset|DeleteAsset)\s*\(|CompilationPipeline\.RequestScriptCompilation\s*\(|EditorBuildSettings\.scenes\s*=|ProjectSettings\.Save\s*\(|Client\.(?:Add|Remove|Embed|Reset)\s*\(|PlayerSettings\.[\w.]+\s*=",
                    RegexOptions.Compiled),
                "Domain-reload triggering operation detected: isPlaying assignment, AssetDatabase import/save, CompilationPipeline, package-management/PlayerSettings changes in the script can all trigger a Unity domain reload (recompile).",
                "A domain reload aborts the current execute_script call (later lines never run; the call may appear to hang). Use the play_mode tool for play-state switches (returns a stub immediately, safe to resume after reload; confirm with --wait or get_logs 'play mode changed'). Split asset imports across calls and collect new compile errors with the refresh_assets timestamp + get_logs(since:)"
            ),
            // SWITCH_STATEMENT 已删除（2026-10-21，冒烟反馈）：switch 语句自 e92ff50 起支持，
            // 无条件正则对每个合法 switch 脚本误报"不支持"。仍不支持的 switch 表达式
            //（C# 8，x switch { ... }）改为解析失败路径的 SWITCH_EXPRESSION 定向提示
            //（ScriptCommands 在 antlrErrors 非空且源含 'switch {' 时追加，见 SwitchExpressionHint）
            (
                // out/ref 参数（2026-11-19 DEF-15，run3f/g 两轮复踩）：UCMD 不支持 out/ref
                // 声明与调用（调用约定需回写变量绑定——执行器语义改造，收益不配成本）。
                // 事故形态：int.TryParse("5", out var n) 解析失败无指引。正则锚 out/ref 后跟
                // 标识符/var（误报面：字符串里的 "about" 等不会被 \b(out|ref)\s 匹配到）
                "OUT_REF_PARAM",
                new Regex(@"\b(out|ref)\s+(?:var\s+)?[A-Za-z_]\w*\s*(?:,|\))", RegexOptions.Compiled),
                "UCMD does not support out/ref parameters (declaration or call site).",
                "Use the return value (most .NET Try-parse pairs have a non-throwing alternative: " +
                "int.TryParse style APIs can be replaced by parseJson/pre-checks), or return a " +
                "List/Dictionary and read members back after the call"
            ),
            (
                // 整数字面量 L 后缀（2026-11-17 run3e ISSUE-7）：UCMD 支持 f/d 浮点后缀，
                // 不支持 L/l 长整型后缀——2L 直接解析失败。数字后紧跟 L/l 是精确形态，
                // 误报面极小（标识符不以数字开头）
                "INT_SUFFIX",
                new Regex(@"(?<![\w.])\d+[Ll]\b", RegexOptions.Compiled),
                "UCMD integer literals do not support the L/l suffix — '2L' fails to parse (f/d float suffixes ARE supported).",
                "Write the plain integer (2) — it widens automatically where an API takes a long; for an explicit long use Convert.ToInt64(2)"
            ),
            (
                // 矩形多维数组（2026-11-20 NU-9，run3g-MCP S3；2026-11-24 jagged 合法化后收窄）：
                // rank 逗号（new int[3,4]、int[,]）仍不解析。锯齿创建（new int[3][]）已合法，
                // 从正则删除——否则合法脚本误报（SWITCH_STATEMENT 同教训）。误报面：合法的
                // m[i][j] 链式索引无 new 前缀不匹配；[,] 声明形要求括号内仅逗号
                "MULTIDIM_ARRAY",
                new Regex(@"new\s+\w[\w.<>]*\s*\[[^\]]*,|\w\s*\[\s*,\s*\]\s*\w", RegexOptions.Compiled),
                "UCMD does not support rectangular multi-dimensional arrays (new int[3,4], int[,]) — jagged arrays (new int[n][]) are supported.",
                "For 2D data use jagged int[][] — new int[n][] with per-row new int[m] — or List<List<T>>"
            ),
            (
                // 裸 SerializedProperty 类型化写入（2026-11-20 NU-60-B，run3j-CLI S2）：
                // p.intValue = x 是普通成员赋值，沙箱不拦（拦的是反射 SetValue）；但绕开
                // propertyType 分派。NU-111 实测修正（隔离活体探针 + 兼容矩阵）：
                // intValue=1 在 Boolean 槽上真实写入——run3j 把 261 条 int 拒收错误归因给
                // Boolean 槽是按条数猜的误归因（真凶是 Float/Color/PPtr/vector 槽）；真实
                // 规则是表示族匹配：整数族 setter（intValue/boolValue/longValue…）落
                // Integer/Boolean/LayerMask/Enum/Character，跨族（如 Enum 槽 + floatValue）
                // 一律控制台报错 + 不写值。运行期逐写入归因见
                // SerializedPropertyWriteAdvisor（RAW_SERIALIZEDPROPERTY_TYPE_MISMATCH）。
                // 成员名集合是 SerializedProperty 专属（误报面可忽略）；arraySize 刻意
                // 豁免——直设 arraySize 是合法扩容惯用法（NU-19 背书）；== 比较与 =>
                // 箭头由负向环视排除
                "RAW_SERIALIZEDPROPERTY_WRITE",
                new Regex(@"\.(intValue|boolValue|floatValue|doubleValue|longValue|stringValue|objectReferenceValue|colorValue|vector2Value|vector3Value|vector2IntValue|vector3IntValue|quaternionValue|boundsValue|boundsIntValue|rectValue|boxedValue)\s*=(?![=>])", RegexOptions.Compiled),
                "Raw SerializedProperty writes ('.intValue =' etc.) bypass the propertyType dispatch — the setter must match the slot's representation family: integer-family setters (intValue/boolValue/longValue...) write Integer/Boolean/LayerMask/Enum/Character slots, but a cross-family write is silently rejected — an Enum slot (m_Type, m_CastShadows ...) rejects 'floatValue', a Float slot rejects 'intValue' (one console error per attempt, the field stays unset; the YAML 0/1 on disk is NOT the API-level type).",
                "Match the slot family (intValue = 1 does write a Boolean slot; an Enum slot takes intValue for the raw value), or use PropUtils.SetProperty(target, path, value) for single fields / PropUtils.SetProperties(target, path1, value1, path2, value2, ...) for batches — they dispatch on the slot's propertyType. Setting 'arraySize' directly is fine (legitimate resize idiom)."
            ),
            (
                // 收窄（2026-10-25）：\block\b 对合法脚本误报——door.lock = true 成员写、
                // var lock = 5 声明都是合法用法（lock 从不是 UCMD 关键字，与已删的
                // SWITCH_STATEMENT/ARROW_FUNCTION 同一教训）。事故形态必有括号且不在
                // 成员位：lock (x) { } 能解析成"调用+块"、死在运行时——解析失败路径
                // 够不到，静态表是唯一宿主。残余边界：用户自定义 lock() 函数会误报
                //（罕见；提示是建议性的，运行时结果才是判定）
                "LOCK_STATEMENT",
                new Regex(@"(?<!\.)\block\s*\(", RegexOptions.Compiled),
                "UCMD does not support lock statements.",
                "UCMD scripts execute single-threaded; no synchronization locks are needed"
            ),
        };

        /// <summary>
        /// 检查脚本中的常见错误模式
        /// </summary>
        /// <param name="script">脚本内容</param>
        /// <returns>提示列表（如果没有问题则返回空列表）</returns>
        public static List<LlmHint> Check(string script)
        {
            var hints = new List<LlmHint>();

            if (string.IsNullOrEmpty(script))
                return hints;

            // D12（2026-10 基准）：字符串/字符字面量与注释里的内容不是代码——
            // 值中出现 "=>" / ".First(" 等形态此前触发 ARROW_FUNCTION/LINQ 误报。
            // 先掩码再扫描；using 检查用原文（指令不在字面量里）
            var masked = MaskLiteralsAndComments(script);

            foreach (var (code, regex, message, suggestion) in Patterns)
            {
                if (regex.IsMatch(masked))
                {
                    hints.Add(new LlmHint
                    {
                        code = code,
                        message = message,
                        suggestion = suggestion
                    });
                }
            }

            // NU-153：字面量内的双反斜杠转义形态。UCMD 字符串字面量是 verbatim 语义
            //（无 C# 转义处理），生成器按 C# 习惯写的 `\\xB0` / `\\n` 会原样落成
            // 两个反斜杠+字母，静默错值只在验收比对时暴露（run3n 实测 3 项验收失败）。
            // 只扫字面量内容（注释/代码区不看）；presence 提示不假定对错——本意就是
            // 字面反斜杠（Windows 路径/正则）时该写法正确，提示语里写明这一点
            if (HasDoubledEscapeSequence(script))
                hints.Add(DoubledEscapeHint());

            // LINQ_MISSING_USING（2026-10-13 System.* 收敛）：System.Linq 不再默认导入
            // （与真实 Unity C# 一致），扩展方法解析受 using 门控——.First()/.Count() 等
            // 没写 using 会解析失败。源码出现 LINQ 方法调用形状且无 using 时
            // 预先提示（presence 触发在这里是对的：调用意图就写在源码里）。
            // NU-135：静态数学类型的 Min/Max（Vector2.Min / Mathf.Min / Math.Max …）与
            // LINQ 扩展同名同形——按命中回看接收者，全部命中都落在这些静态类型上时
            // 不提示（presence 扫描不知道接收者类型，但看得到接收者标识符）
            if (!script.Contains("using System.Linq") && HasLinqShapedCall(masked))
            {
                hints.Add(new LlmHint
                {
                    code = HintCodes.LinqMissingUsing,
                    message = "LINQ extension method calls detected (.First()/.Count()...) but System.Linq is no longer default-imported (2026-10-13, aligned with real Unity C#) — without the using these calls fail to resolve.",
                    suggestion = "Add using System.Linq; at the top of the script (same as real C#); or use instance members / explicit loops instead"
                });
            }

            // HINT-GAMEOBJECT_FIND 已移出静态预扫（2026-10-12）：预扫是"源码出现 GameObject.Find(
            // 即挂"的 presence 触发——Find 全部命中的脚本也挂（评测三面反馈常驻误报）。现改为
            // 运行期 Find 真返回 null 时经 ExecutionContext.RuntimeHints 追加（见
            // BuiltinFunctions.InvokeStaticMethod 的 Find 钩子），命中不再产生提示。
            return hints;
        }

        private static readonly Regex LinqMethodCall = new Regex(
            @"\.\s*(?:First|Last|Reverse|OrderBy|OrderByDescending|Any|All|Sum|Max|Min|Average|Distinct|ToList|ToArray|Count|Select|Where|Skip|Take)\s*\(",
            RegexOptions.Compiled);

        /// <summary>
        /// 与 LINQ 扩展方法同名同形的静态数学成员（NU-135）：默认导入域内这类调用真实存在——
        /// Mathf.Min/Max、System.Math.Min/Max、Vector2/3/4(+Int).Min/Max。接收者标识符
        /// （点号前的最后一段标识符，含 UnityEngine. 前缀形态）命中其一即非 LINQ。
        /// 命中集合全部落在这里才抑制；混有真 LINQ 调用时照常提示
        /// </summary>
        private static readonly string[] StaticMathReceiverNames =
        {
            "Mathf", "Math", "Vector2", "Vector2Int", "Vector3", "Vector3Int", "Vector4",
        };

        private static bool HasLinqShapedCall(string masked)
        {
            foreach (Match m in LinqMethodCall.Matches(masked))
            {
                if (!IsStaticMathReceiver(masked, m.Index)) return true;
            }
            return false;
        }

        private static bool IsStaticMathReceiver(string masked, int dotIndex)
        {
            var windowStart = Math.Max(0, dotIndex - 32);
            var before = masked.Substring(windowStart, dotIndex - windowStart);
            foreach (var name in StaticMathReceiverNames)
            {
                if (!before.EndsWith(name, StringComparison.Ordinal)) continue;
                var idStart = before.Length - name.Length;
                if (idStart == 0) return true;
                var preceding = before[idStart - 1];
                if (!char.IsLetterOrDigit(preceding) && preceding != '_') return true;
            }
            return false;
        }

        /// <summary>
        /// 把字符串/插值/字符字面量与行/块注释的内容替换为空格（保留换行与总长度，
        /// 不需要位置信息）。插值字符串整体掩码（含洞——洞里若真写了 lambda，解析层
        /// 会给出自己的诊断，不依赖这里的提示）。转义状态按 UCMD 字面量规则跟踪
        /// （\x 转义、字符串无裸换行——与词法器一致）。
        /// </summary>
        private static string MaskLiteralsAndComments(string script)
        {
            var chars = script.ToCharArray();
            int n = chars.Length;
            int i = 0;

            void Mask(int from, int toExclusive)
            {
                for (int k = from; k < toExclusive && k < n; k++)
                    if (chars[k] != '\n' && chars[k] != '\r') chars[k] = ' ';
            }

            while (i < n)
            {
                char c = chars[i];

                // 行注释
                if (c == '/' && i + 1 < n && chars[i + 1] == '/')
                {
                    int start = i;
                    while (i < n && chars[i] != '\n') i++;
                    Mask(start, i);
                    continue;
                }
                // 块注释
                if (c == '/' && i + 1 < n && chars[i + 1] == '*')
                {
                    int start = i;
                    i += 2;
                    while (i + 1 < n && !(chars[i] == '*' && chars[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, n);
                    Mask(start, i);
                    continue;
                }
                // 插值字符串（$" 或 $" 开头的引号串——$ 已被上一轮当普通字符放过，这里靠引号前窥）
                if (c == '"')
                {
                    int start = i;
                    i++;
                    while (i < n && chars[i] != '"')
                    {
                        if (chars[i] == '\\') i++;   // 转义（含 \"）
                        i++;
                    }
                    i = Math.Min(i + 1, n);
                    Mask(start, i);
                    continue;
                }
                // 字符字面量（含 '\n'、'\\'、'\u00B0' 转义形态）
                if (c == '\'')
                {
                    int start = i;
                    i++;
                    while (i < n && chars[i] != '\'')
                    {
                        if (chars[i] == '\\') i++;
                        i++;
                    }
                    i = Math.Min(i + 1, n);
                    Mask(start, i);
                    continue;
                }

                i++;
            }

            return new string(chars);
        }
    }
}
