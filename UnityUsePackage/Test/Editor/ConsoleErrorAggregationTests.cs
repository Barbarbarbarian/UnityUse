#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;
using UnityEngine.TestTools;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-58（run3j-CLI S2）：同文本控制台错误曾全量原样回传——261 条重复把单条
    /// execute_script 结果灌到 20KB+（全库 92% 会话命中污染模式）。现在
    /// unity_console_errors 聚合：同文本合并 "(×N)"、按首现顺序封顶 10 条 +
    /// 溢出行指向 get_logs。锁定三层：纯聚合函数、溢出封顶、端到端（脚本真实
    /// 触发 12 条同文本 LogError → 结果里聚合为 1 条）。
    /// </summary>
    [TestFixture]
    public class ConsoleErrorAggregationTests
    {
        // 12 条 LogAssert 逐条 Expect 太啰嗦——短路管制 + TearDown 恢复
        //（与 AddComponentDuplicateSkipTests 同款守卫；无日志作用域的反射 runner 吞掉）
        public static void TolerateProbeLogs()
        {
            try { LogAssert.ignoreFailingMessages = true; }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
        }

        [TearDown]
        public void RestoreLogPolicing()
        {
            try { LogAssert.ignoreFailingMessages = false; }
            catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
        }

        private static string WriteTempScript(string name, string content)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            var path = Path.Combine(projectRoot, "Temp", name);
            File.WriteAllText(path, content);
            return $"Temp/{name}";
        }

        [Test]
        public void Aggregate_IdenticalRepeated_CollapsesToCountedEntry()
        {
            var input = Enumerable.Repeat("type is not a supported int value", 261).ToList();
            var agg = ScriptCommands.AggregateConsoleErrors(input);
            Assert.AreEqual(1, agg.Count, "261 条同文本应聚合为 1 条");
            StringAssert.Contains("×261", agg[0]);
        }

        [Test]
        public void Aggregate_MoreThan10Distinct_CapsWithOverflowLine()
        {
            var input = Enumerable.Range(0, 13).Select(i => $"err-{i}").ToList();
            input.AddRange(Enumerable.Repeat("err-0", 41)); // err-0 首现 → ×42
            var agg = ScriptCommands.AggregateConsoleErrors(input);
            Assert.AreEqual(11, agg.Count, "10 条封顶 + 1 行溢出");
            StringAssert.Contains("(×42)", agg[0]);
            StringAssert.Contains("3 more distinct", agg[10]);
            StringAssert.Contains("get_logs", agg[10], "溢出行必须指向全量读取通道");
        }

        [Test]
        public void Aggregate_SingleOccurrence_Unchanged()
        {
            var agg = ScriptCommands.AggregateConsoleErrors(new List<string> { "boom" });
            Assert.AreEqual(1, agg.Count);
            Assert.AreEqual("boom", agg[0], "单条出现的消息保持原样——聚合语义无损");
        }

        [Test]
        public void ExecuteScript_TwelveIdenticalLogErrors_ResultCarriesOneAggregatedEntry()
        {
            TolerateProbeLogs();
            var path = WriteTempScript("nu58_aggregate_test.ucmd",
                "for (var i = 0; i < 12; i++) { Debug.LogError(\"NU58-PROBE same message\"); }\n" +
                "return \"done\";");
            var result = ScriptCommands.ExecuteScript("{\"script_path\":\"" + path + "\"}");
            Assert.IsTrue(result.success, "脚本本身跑完（LogError 不中断脚本）");
            var errs = result.data?.unity_console_errors;
            Assert.IsNotNull(errs, "执行窗口内的 LogError 必须被捕获");
            Assert.AreEqual(1, errs!.Count, "12 条同文本应聚合为 1 条");
            StringAssert.Contains("×12", errs[0]);
        }

        // ── NU-121：失败的真实原因可能只以 Warning 记录——失败结果必须披露 ──

        [Test]
        public void ExecuteScript_FailingScriptWithWarning_HintCarriesWarning()
        {
            TolerateProbeLogs();
            var path = WriteTempScript("nu121_warn_failure.ucmd",
                "warn(\"NU121-PROBE font face load failed\");\n" +
                "var go = (GameObject)null;\n" +
                "return go.name;");
            var result = ScriptCommands.ExecuteScript("{\"script_path\":\"" + path + "\"}");
            Assert.IsFalse(result.success, "脚本在 warn 之后失败（null 引用）");
            var hint = result.llm_hints?.Find(h => h.code == "CONSOLE_WARNINGS");
            Assert.IsNotNull(hint, "失败 + 执行窗口内有 Warning → 必须有 CONSOLE_WARNINGS 提示");
            StringAssert.Contains("Unity console warning", hint!.message);
            StringAssert.Contains("NU121-PROBE font face load failed", hint.message, "首条随提示携带");
            StringAssert.Contains("get_logs --level=warning", hint.suggestion);
        }

        [Test]
        public void ExecuteScript_SuccessfulScriptWithWarning_NoHint()
        {
            TolerateProbeLogs();
            var path = WriteTempScript("nu121_warn_success.ucmd",
                "warn(\"NU121-PROBE benign warning\");\n" +
                "return \"ok\";");
            var result = ScriptCommands.ExecuteScript("{\"script_path\":\"" + path + "\"}");
            Assert.IsTrue(result.success);
            Assert.IsNull(result.llm_hints?.Find(h => h.code == "CONSOLE_WARNINGS"),
                "NU-121 范围是失败输出——脚本成功时 Warning 不触发提示");
        }
    }
}
#endif
