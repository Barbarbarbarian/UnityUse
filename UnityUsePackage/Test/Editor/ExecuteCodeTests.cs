#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// execute_code（内联 UCMD 执行，2026-10）命令级测试：与 execute_script 共享
	/// ExecuteScriptCore——同一执行器/对象上限/PARTIAL_RESULTS/错误格式（行号相对传入代码）。
	/// CLI 的 --code / --code-b64 / execute_stdin 三形态在 CLI 侧汇聚为同一个 code 参数，
	/// 一致性由"同 code 同结果"在 Unity 侧锚定（三形态的 CLI 端到端验证见 BioMed 实测）。
	/// </summary>
	[TestFixture]
	public class ExecuteCodeTests
	{
		// 测试程序集不引用 Newtonsoft——自带最小 JSON 字符串转义（\ " \n \r）
		private static string JsonStr(string s) =>
			"\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";

		// 测试框架的 LogAssert 需要 log scope——AntlrTestRunner（headless 自定义 runner）无
		// log scope 会抛 InvalidOperationException；防御性包裹，两边兼容（ExecutorConsistencyTests 同款）
		private static void ExpectLog(LogType type, Regex pattern)
		{
			try { LogAssert.Expect(type, pattern); }
			catch (InvalidOperationException) { /* 无 log scope（自定义 runner）——不需要日志断言 */ }
		}

		// 审计行格式锚点：实现为 "[UCMD] execute_code (N chars):\n<echo>"（c4bf49c 起即带括号——
		// 测试正则曾写 \d+ chars: 无括号形态，与实现从诞生起就不匹配；headless 反射 runner
		// 不执行 LogAssert 而一直"绿"，真实 TestRunner 下 6 例全挂（2026-10-09 修复）
		private static readonly Regex AuditLinePattern = new Regex(@"\[UCMD\] execute_code \(\d+ chars\):");

		private static string ParamsJson(string code, string? argsJson = null)
		{
			var payload = "{\"code\":" + JsonStr(code);
			if (argsJson != null) payload += ",\"args\":" + argsJson;
			return payload + "}";
		}

		private static int CountOccurrences(string text, string substring)
		{
			var count = 0;
			for (var i = text.IndexOf(substring); i >= 0; i = text.IndexOf(substring, i + substring.Length))
				count++;
			return count;
		}

		[Test]
		public void ExecuteCode_SimpleLog_SucceedsAndEchoesAuditLine()
		{
			// 审计回显是内联模式的唯一审计线（成功/失败都回显）
			ExpectLog(LogType.Log, AuditLinePattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson("log(\"ok-code\");"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			Assert.IsNotNull(result.data);
			CollectionAssert.Contains(result.data!.output, "ok-code");
			Assert.IsNull(result.script_path, "内联形态没有脚本路径");
		}

		[Test]
		public void ExecuteCode_MissingCode_Rejected()
		{
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			var result = ScriptCommands.ExecuteCode("{}");

			Assert.IsFalse(result.success);
			StringAssert.Contains("code is required", result.errors![0].message);
		}

		[Test]
		public void ExecuteCode_ParseError_LineRelativeToPassedCode()
		{
			// 严格分号模式下第 2 行缺分号——报错行号必须相对传入代码（无文件行偏移可言）
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			var result = ScriptCommands.ExecuteCode(ParamsJson("var a = 1;\nvar b = 2\nlog(a);"));

			Assert.IsFalse(result.success);
			// CS1002 语义：错误定位在下一 token（第 3 行的 log），消息注明真因行（第 2 行语句缺分号）
			Assert.AreEqual(3, result.errors![0].line, "行号相对传入代码（下一 token 位置）");
			StringAssert.Contains("Expected ';'", result.errors[0].message);
			StringAssert.Contains("statement ends at line 2", result.errors[0].message);
		}

		[Test]
		public void ExecuteCode_RuntimeError_CarriesPartialResultsHint()
		{
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			var result = ScriptCommands.ExecuteCode(ParamsJson("var x = 1;\nreturn nope + 1;"));

			Assert.IsFalse(result.success);
			Assert.IsTrue(result.errors!.Count > 0);
			Assert.IsNotNull(result.llm_hints.FirstOrDefault(h => h.code == "PARTIAL_RESULTS"),
				"运行期失败必须带 PARTIAL_RESULTS 提示（与 execute_script 同语义）");
		}

		[Test]
		public void ExecuteCode_ObjectCreateLimit_EnforcedInline()
		{
			// 对象创建上限（512）对内联代码同样生效——与文件形态同一执行器
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			ScriptCommands.ExecuteScriptResult result = null!;
			try
			{
				result = ScriptCommands.ExecuteCode(ParamsJson(
					"var root = new GameObject(\"XC_OBJLIMIT_ROOT\");\n" +
					"for (var i = 0; i < 520; i++) {\n" +
					"    var go = new GameObject(\"XC_OBJLIMIT_\" + i);\n" +
					"    go.transform.SetParent(root.transform, false);\n" +
					"}\n" +
					"log(\"should not reach\");"));
			}
			finally
			{
				// 失败不回滚（PARTIAL_RESULTS 语义）——测试自己清理半成品
				foreach (var go in UnityEngine.Object.FindObjectsOfType<GameObject>())
					if (go.name.StartsWith("XC_OBJLIMIT"))
						UnityEngine.Object.DestroyImmediate(go);
			}

			Assert.IsFalse(result.success);
			StringAssert.Contains("Object creation limit exceeded", result.errors![0].message);
			Assert.IsEmpty(result.data?.output ?? new List<string>(), "不应执行到 log");

			// 2026-10-12：限流报错携带最近 3 个创建对象（洪水止点定位；objects 列表超 200 条
			// 即丢弃后续条目，故由环形缓冲独立留底）。512 上限下 root + 0..510 号子物体全部落成，
			// 最近三个 = XC_OBJLIMIT_508/509/510（旧→新）
			var msg = result.errors[0].message;
			StringAssert.Contains("Last 3 created objects", msg);
			StringAssert.Contains("XC_OBJLIMIT_510", msg, "最新的创建对象名");
			Assert.Less(msg.IndexOf("XC_OBJLIMIT_509"), msg.IndexOf("XC_OBJLIMIT_510"),
				"最近创建按时间序排列（旧→新）");
			StringAssert.DoesNotContain("XC_OBJLIMIT_ROOT", msg.Substring(msg.IndexOf("Last 3")),
				"根对象名不在最近三个里（远早于限流点）——只留最后 3 个");
		}

		[Test]
		public void ExecuteCode_ComponentCreateLimit_ReportsLastComponents()
		{
			// 2026-10-12：纯组件洪水触发限流——"最近创建"缓冲必须覆盖 AddComponent（组件也计数），
			// 否则报错缺失洪水指纹、误导 agent 去找不存在的 GameObject 洪水。
			// host(1) + 520 次 AddComponent：限流点前 511 个 BoxCollider 落成，最近三个全是组件
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			ScriptCommands.ExecuteScriptResult result = null!;
			try
			{
				result = ScriptCommands.ExecuteCode(ParamsJson(
					"var host = new GameObject(\"XC_COMPFLOOD_HOST\");\n" +
					"for (var i = 0; i < 520; i++) {\n" +
					"    host.AddComponent<BoxCollider>();\n" +
					"}\n" +
					"log(\"should not reach\");"));
			}
			finally
			{
				foreach (var go in UnityEngine.Object.FindObjectsOfType<GameObject>())
					if (go.name.StartsWith("XC_COMPFLOOD"))
						UnityEngine.Object.DestroyImmediate(go);
			}

			Assert.IsFalse(result.success);
			var msg = result.errors![0].message;
			StringAssert.Contains("Object creation limit exceeded", msg);
			StringAssert.Contains("Last 3 created objects", msg);
			StringAssert.Contains("BoxCollider on XC_COMPFLOOD_HOST", msg,
				"组件洪水指纹：组件类型 on 目标名（id 后缀）");
			// 组件条目把最早创建的 host 顶出 3 槽窗口——最近三个应全为组件条目
			var tail = msg.Substring(msg.IndexOf("Last 3"));
			Assert.AreEqual(3, CountOccurrences(tail, "BoxCollider on XC_COMPFLOOD_HOST"),
				"最近三个应全为组件条目：" + tail);
		}

		[Test]
		public void ExecuteCode_ArgsInjection_Works()
		{
			ExpectLog(LogType.Log, AuditLinePattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"// @param n : int\nreturn n + 1;",
				"{\"n\":41}"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			Assert.AreEqual(42, result.data!.return_value);
		}

		[Test]
		public void ExecuteCode_Failure_DumpsCodeToTempWithHint()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			ExpectLog(LogType.Log, new Regex(@"Dumped failed inline code"));

			const string code = "var x = 1;\nreturn nope + 1;";
			var result = ScriptCommands.ExecuteCode(ParamsJson(code));

			Assert.IsFalse(result.success);
			var hint = result.llm_hints.FirstOrDefault(h => h.code == "CODE_DUMPED_TO_FILE");
			Assert.IsNotNull(hint, "失败必须带 CODE_DUMPED_TO_FILE 提示（告知转储路径）");
			StringAssert.Contains("Temp/last_error_code.ucmd", hint!.message);
			StringAssert.Contains("execute_script", hint.suggestion ?? "", "指引 agent 经 execute_script 重跑");
			StringAssert.Contains("escaping", hint.suggestion ?? "", "含转义错误的选型建议（改走文件/b64/stdin）");

			// 转储内容 = 原样传入代码（未含参数注入——agent 拿到的就是它发来的）
			var root = System.IO.Directory.GetParent(Application.dataPath)!.FullName;
			var dumped = System.IO.Path.Combine(root, "Temp", "last_error_code.ucmd");
			Assert.IsTrue(System.IO.File.Exists(dumped), "转储文件应存在");
			Assert.AreEqual(code, System.IO.File.ReadAllText(dumped), "转储内容=原样代码");
		}

		[Test]
		public void ExecuteCode_Success_DoesNotDump()
		{
			ExpectLog(LogType.Log, AuditLinePattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson("log(\"fine\");"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			Assert.IsNull(result.llm_hints.FirstOrDefault(h => h.code == "CODE_DUMPED_TO_FILE"),
				"成功不应触发转储提示");
		}

		[Test]
		public void ExecuteCode_FailureKeepsPrintedOutput()
		{
			// 2026-10 评测：侦察脚本打印半份发现后崩溃，已打印的 log() 曾随失败全丢——
			// 失败结果必须携带失败前累积的输出（ScriptResult.Fail 现在带 data）
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"log(\"line1\");\nlog(\"line2\");\nnope_crash_here();"));

			Assert.IsFalse(result.success);
			Assert.IsNotNull(result.data, "失败结果应携带 data（已累积输出）");
			CollectionAssert.AreEqual(new[] { "line1", "line2" }, result.data!.output,
				"失败前已打印的 log() 输出必须保留");
		}

		[Test]
		public void ExecuteCode_SameCodeAsFileForm_SameResult()
		{
			// 三形态一致性的 Unity 侧锚点：同一段代码，内联 vs 文件，返回值与输出一致
			ExpectLog(LogType.Log, AuditLinePattern);

			const string script = "var a = 2;\nvar b = 3;\nlog(\"prod=\" + (a * b));\nreturn a * b;";

			var viaCode = ScriptCommands.ExecuteCode(ParamsJson(script));

			var tempPath = $"Temp/xc_equiv_{System.Guid.NewGuid():N}.ucmd";
			var fullPath = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), tempPath);
			System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
			System.IO.File.WriteAllText(fullPath, script);
			ScriptCommands.ExecuteScriptResult viaFile = null!;
			try
			{
				viaFile = ScriptCommands.ExecuteScript("{\"script_path\":" + JsonStr(tempPath) + "}");
			}
			finally
			{
				System.IO.File.Delete(fullPath);
			}

			Assert.IsTrue(viaCode.success, viaCode.errors?.FirstOrDefault()?.message);
			Assert.IsTrue(viaFile.success, viaFile.errors?.FirstOrDefault()?.message);
			Assert.AreEqual(viaFile.data!.return_value, viaCode.data!.return_value);
			CollectionAssert.AreEqual(viaFile.data.output, viaCode.data.output);
		}
	}
}
