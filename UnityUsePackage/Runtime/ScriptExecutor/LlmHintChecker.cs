using System;
using System.Collections.Generic;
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
        /// 提示代码（如 TMP_TEXT）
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
    }

    /// <summary>
    /// LLM 常见错误模式检查器
    /// 扫描脚本中常见的 LLM 生成错误，返回提示信息
    /// </summary>
    public static class LlmHintChecker
    {
        /// <summary>
        /// 编译期降级备注(catch 丢弃/throw 丢弃)转 LlmHint。
        /// AntlrAstBuilder 采集、Program.CompilerNotes 携带,execute_script 并入结果——
        /// 只进 Unity 控制台时,只看结果的 agent 会误以为自己的 catch 生效了
        /// </summary>
        public static List<LlmHint> FromCompilerNotes(Ast.Program program)
        {
            var hints = new List<LlmHint>();
            foreach (var note in program.CompilerNotes)
            {
                hints.Add(new LlmHint
                {
                    code = "SYNTAX_DEGRADED",
                    message = note,
                    suggestion = "Rewrite without catch/throw: check conditions before the failing call, " +
                                 "or structure the script so the failure path is the return value."
                });
            }
            return hints;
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
            (
                "TMP_TEXT",
                new Regex(@"GetComponent\s*<\s*TMP_Text\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text is an abstract base class; GetComponent<TMP_Text>() returns null.",
                "Use TextMeshProUGUI (UGUI) or TextMeshPro (world-space 3D)"
            ),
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
            (
                "ARROW_FUNCTION",
                new Regex(@"=>", RegexOptions.Compiled),
                "UCMD does not support lambda expressions / arrow functions (including LINQ forms like x => x > 0).",
                "Use plain expressions or explicit loops; replace lambda-based LINQ filtering with for/foreach loops"
            ),
            // TRY_CATCH 规则已移除（2026-08）：try/catch/finally/throw 现在"解析接受 + 降级执行"——
            // try 块按普通块执行，catch/finally/throw 被丢弃（解析时有 Debug.LogWarning 提示），
            // 异常照常终止脚本。不再需要提示 AI 避免写 try-catch。
            (
                "CSHARP_FUNCTION_DEF",
                new Regex(@"\b(?:public|private|protected|internal|static)\s+[\w<>\[\],]+\s+\w+\s*\([^;{}]*\)\s*\{", RegexOptions.Compiled),
                "UCMD function declarations do not support access modifiers (public/private/static...).",
                "Just drop the modifier: return types and parameter types are supported, e.g. int GetCount() { ... } or function GetPath(t) { return t.name; }"
            ),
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
            (
                "SWITCH_STATEMENT",
                new Regex(@"\bswitch\b", RegexOptions.Compiled),
                "UCMD does not support switch statements.",
                "Use an if-else if-else chain instead"
            ),
            (
                "LOCK_STATEMENT",
                new Regex(@"\block\b", RegexOptions.Compiled),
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

            foreach (var (code, regex, message, suggestion) in Patterns)
            {
                if (regex.IsMatch(script))
                {
                    hints.Add(new LlmHint
                    {
                        code = code,
                        message = message,
                        suggestion = suggestion
                    });
                }
            }

            // LINQ_MISSING_USING（2026-10-13 System.* 收敛）：System.Linq 不再默认导入
            // （与真实 Unity C# 一致），扩展方法解析受 using 门控——.First()/.Count() 等
            // 没写 using 会解析失败。源码出现 LINQ 方法调用形态且无 using System.Linq 时
            // 预先提示（presence 触发在这里是对的：调用意图就写在源码里）
            if (!script.Contains("using System.Linq") &&
                LinqMethodCall.IsMatch(script))
            {
                hints.Add(new LlmHint
                {
                    code = "LINQ_MISSING_USING",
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
    }
}
