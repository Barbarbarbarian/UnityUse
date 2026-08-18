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
        public string code;

        /// <summary>
        /// 警告信息
        /// </summary>
        public string message;

        /// <summary>
        /// 建议修正方式
        /// </summary>
        public string suggestion;
    }

    /// <summary>
    /// LLM 常见错误模式检查器
    /// 扫描脚本中常见的 LLM 生成错误，返回提示信息
    /// </summary>
    public static class LlmHintChecker
    {
        /// <summary>
        /// 已知的 LLM 错误模式（正则预编译）
        /// </summary>
        private static readonly (string Code, Regex Regex, string Message, string Suggestion)[] Patterns =
        {
            (
                "REFLECTION_USAGE",
                new Regex(@"GetType\s*\(\s*\)\s*\.\s*Get(Field|Property|Method)|BindingFlags|System\.Reflection|\.(SetValue|GetValue)\s*\(", RegexOptions.Compiled),
                "UCMD 不支持反射（GetField/GetProperty/SetValue/BindingFlags 等）",
                "访问私有/序列化字段请改用 PropUtils.GetProperty(obj, \"fieldName\") / PropUtils.SetProperty(obj, \"fieldName\", value)（Editor，支持 Undo）；只读查看用 log(DebugUtils.Dump(obj))"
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
            (
                "TRY_CATCH",
                new Regex(@"\b(try|catch|finally|throw)\b", RegexOptions.Compiled),
                "UCMD 脚本不支持 try-catch/throw 异常处理",
                "提前用 if 判断避免异常路径；错误会直接终止脚本并返回错误信息"
            ),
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
            (
                "GAMEOBJECT_FIND_INACTIVE",
                new Regex(@"\bGameObject\.Find\s*\(", RegexOptions.Compiled),
                "GameObject.Find 找不到 inactive（未激活）物体",
                "查找 inactive 物体：用 find_objects 工具（默认 include_inactive=true），或脚本中用 Object.FindObjectsOfType<GameObject>(true)"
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

            return hints;
        }
    }
}
