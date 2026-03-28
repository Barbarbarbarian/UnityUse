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
                "FUNCTION_DEFINITION",
                new Regex(@"\bfunction\s+\w+\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                "UCMD 脚本不支持函数定义",
                "直接编写执行语句，或将逻辑拆分为多个脚本文件"
            ),
            (
                "ARROW_FUNCTION",
                new Regex(@"=>\s*\{", RegexOptions.Compiled),
                "UCMD 脚本不支持 Lambda 表达式/箭头函数",
                "使用普通表达式或拆分为多个语句"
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
