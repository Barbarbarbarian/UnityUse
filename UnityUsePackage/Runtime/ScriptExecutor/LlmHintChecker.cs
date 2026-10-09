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
                "反射读已放行（GetFields/GetField/GetValue/typeof 等），但 SetValue 写、InvokeMember 任意调用、Assembly 装载会被拦截",
                "字段/属性写入走指定写通道：Unity 对象+序列化字段 → PropUtils.SetProperty(obj, \"fieldName\", value)（Editor，Undo+持久化）；纯 C# 对象/非序列化字段/Player → DebugUtils.SetFieldValue(obj, \"fieldName\", value)；Assembly.Load 禁止"
            ),
            (
                "TMP_TEXT",
                new Regex(@"GetComponent\s*<\s*TMP_Text\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text 是抽象基类，GetComponent<TMP_Text>() 会返回 null",
                "使用 TextMeshProUGUI (UGUI) 或 TextMeshPro (世界空间 3D)"
            ),
            (
                "ADD_COMPONENT_TMP_TEXT",
                new Regex(@"AddComponent\s*<\s*TMP_Text\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text 是抽象基类，无法使用 AddComponent",
                "使用 AddComponent<TextMeshProUGUI>() 或 AddComponent<TextMeshPro>()"
            ),
            (
                "NEW_TMP_TEXT",
                new Regex(@"\bnew\s+TMP_Text\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "TMP_Text 是抽象基类，无法实例化",
                "使用 new GameObject().AddComponent<TextMeshProUGUI>()"
            ),
            (
                "ARROW_FUNCTION",
                new Regex(@"=>", RegexOptions.Compiled),
                "UCMD 脚本不支持 Lambda 表达式/箭头函数（包括 LINQ 的 x => x > 0 形式）",
                "使用普通表达式或显式循环；LINQ 方法如需条件筛选请用 for/foreach 循环代替"
            ),
            // TRY_CATCH 规则已移除（2026-08）：try/catch/finally/throw 现在"解析接受 + 降级执行"——
            // try 块按普通块执行，catch/finally/throw 被丢弃（解析时有 Debug.LogWarning 提示），
            // 异常照常终止脚本。不再需要提示 AI 避免写 try-catch。
            (
                "CSHARP_FUNCTION_DEF",
                new Regex(@"\b(?:public|private|protected|internal|static)\s+[\w<>\[\],]+\s+\w+\s*\([^;{}]*\)\s*\{", RegexOptions.Compiled),
                "UCMD 函数声明不支持访问修饰符（public/private/static 等）",
                "去掉修饰符即可：返回类型和参数类型都支持，如 int GetCount() { ... } 或 function GetPath(t) { return t.name; }"
            ),
            (
                "THREADING_BLOCK",
                new Regex(@"Thread\.Sleep\s*\(|SpinWait\.SpinUntil|Monitor\.Wait\s*\(|\.WaitOne\s*\(|Task\.Delay\s*\(|new\s+(?:System\.Threading\.)?(?:Mutex|Semaphore|AutoResetEvent|ManualResetEvent|EventWaitHandle)\b", RegexOptions.Compiled),
                "UCMD 在编辑器主线程解释执行，Thread.Sleep 等阻塞调用会冻结整个编辑器（协作式超时在语句边界检查，卡在单次调用内部时无法触发，连日志都打不出）",
                "等待请拆分多次调用：UnityUse execute_script a.ucmd; sleep 5; UnityUse execute_script b.ucmd —— Bash sleep 期间编辑器照常运行、帧照常推进，且每次 CLI 调用都会泵帧；等条件满足用 Agent 侧轮询（get_object / get_logs）"
            ),
            // HINT-GAMEOBJECT_FIND 不在静态表里：按实际查找名字面量插值，见 Check() 的特判
            (
                "DOMAIN_RELOAD",
                // 单条字面量（避免 Roslyn 对 @"..." + 多行连接的行为分歧——
                // 曾实测部分段在 Unity 编译产物里静默丢失，见 2026-08 调试记录）
                new Regex(
                    @"isPlaying\s*=\s*(?:true|false)|isPlayingOrWillChangePlaymode\s*=\s*|AssetDatabase\.(?:ImportAsset|Refresh|SaveAssets|MoveAsset|DeleteAsset)\s*\(|CompilationPipeline\.RequestScriptCompilation\s*\(|EditorBuildSettings\.scenes\s*=|ProjectSettings\.Save\s*\(|Client\.(?:Add|Remove|Embed|Reset)\s*\(|PlayerSettings\.[\w.]+\s*=",
                    RegexOptions.Compiled),
                "检测到域重载触发操作：脚本中的 isPlaying 赋值、AssetDatabase 导入/保存、CompilationPipeline、包管理/PlayerSettings 修改都可能触发 Unity 域重载（重新编译）",
                "域重载会中止本次 execute_script 调用（后续行不执行、调用可能看似挂起）。播放态切换请用 play_mode 工具（立即返回 stub、域重载后安全续跑；确认用 --wait 或 get_logs 'play mode changed'）；资产导入等操作建议拆分多次调用，并用 refresh_assets 返回的时间戳 + get_logs(since:) 收集新编译错误"
            ),
            (
                "SWITCH_STATEMENT",
                new Regex(@"\bswitch\b", RegexOptions.Compiled),
                "UCMD 脚本不支持 switch 语句",
                "使用 if-else if-else 链代替"
            ),
            (
                "LOCK_STATEMENT",
                new Regex(@"\block\b", RegexOptions.Compiled),
                "UCMD 脚本不支持 lock 语句",
                "UCMD 脚本单线程执行，无需同步锁"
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

            // HINT-GAMEOBJECT_FIND（2026-10-09 改写）：Find 落空两大成因合并诊断（不存在 / 未激活），
            // 按字面量实参内插实际查找名——评测中 agent 单轮可见 15+ 次，文案保持两行。
            // 注意：GameObject.Find(name, true) 双参重载不存在（2026-10-09 BioMed 实测），
            // 文案与补救只允许已验证可行的两条路：find_objects 含 inactive；
            // Object.FindObjectsOfType<GameObject>(true) 按名过滤；transform.Find(路径)。
            var findLiteral = GameObjectFindLiteral.Match(script);
            if (findLiteral.Success)
            {
                var name = findLiteral.Groups[1].Value;
                hints.Add(new LlmHint
                {
                    code = "HINT-GAMEOBJECT_FIND",
                    message = $"未找到 \"{name}\"：不存在或未激活（Find 不检索未激活物体）。",
                    suggestion = $"find_objects 含 inactive；脚本内 Object.FindObjectsOfType<GameObject>(true) 按名过滤，或 transform.Find(\"{name}\")"
                });
            }
            else if (GameObjectFindAny.IsMatch(script))
            {
                // 非字面量实参（变量/拼接）：无法内插名字，出通用形态
                hints.Add(new LlmHint
                {
                    code = "HINT-GAMEOBJECT_FIND",
                    message = "未找到目标物体：不存在或未激活（Find 不检索未激活物体）。",
                    suggestion = "find_objects 含 inactive；脚本内 Object.FindObjectsOfType<GameObject>(true) 按名过滤，或 transform.Find(路径)"
                });
            }

            return hints;
        }

        private static readonly Regex GameObjectFindLiteral =
            new Regex(@"\bGameObject\.Find\s*\(\s*""([^""]*)""", RegexOptions.Compiled);

        private static readonly Regex GameObjectFindAny =
            new Regex(@"\bGameObject\.Find\s*\(", RegexOptions.Compiled);
    }
}
