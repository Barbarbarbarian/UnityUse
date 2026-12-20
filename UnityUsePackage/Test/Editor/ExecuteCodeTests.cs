#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;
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
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { /* 无 log scope（自定义 runner）——不需要日志断言 */ }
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
        public void ExecuteCode_PlaySceneWrite_DisclosesSessionOnlyEvenOnFailure()
        {
            var go = new GameObject("PlayNoticeTarget");
            try
            {
                PropUtils.PlayModeOverrideForTest = true;
                ExpectLog(LogType.Log, AuditLinePattern);
                var result = ScriptCommands.ExecuteCode(ParamsJson(
                    "var go = GameObject.Find(\"PlayNoticeTarget\"); PropUtils.SetProperty(go, \"name\", \"ChangedInPlay\");"));
                Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
                Assert.IsTrue(result.play_session_only);
                StringAssert.Contains("not saved to the scene asset", result.persistence_note);

                // 故意失败的调用（未声明变量）必产三连日志：审计行 → Script failed(Error)
                // → Dumped 转储。真实 TestRunner 的 LogAssert 警察对 Unhandled Error 一律
                // 判败（UHB 2026-11-17 全量唯一败因）；清单与顺序同 PartialResults_OnDirtyScene
                ExpectLog(LogType.Log, AuditLinePattern);
                ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed L\d+: Use of undeclared variable"));
                ExpectLog(LogType.Log, new Regex(@"Dumped failed inline code"));
                var failed = ScriptCommands.ExecuteCode(ParamsJson(
                    "var go = GameObject.Find(\"ChangedInPlay\"); PropUtils.SetProperty(go, \"name\", \"ChangedAgain\"); return missingName;"));
                Assert.IsFalse(failed.success);
                Assert.IsTrue(failed.play_session_only, "写入后失败仍保留 session-only 提示");
            }
            finally
            {
                PropUtils.PlayModeOverrideForTest = null;
                PropUtils.BeginPlayWriteCapture();
                PropUtils.ConsumePlaySceneWrite();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ExecuteCode_EditSceneWrite_HasNoPlayNotice()
        {
            var go = new GameObject("EditNoticeTarget");
            try
            {
                PropUtils.PlayModeOverrideForTest = false;
                var result = ScriptCommands.ExecuteCode(ParamsJson(
                    "var go = GameObject.Find(\"EditNoticeTarget\"); PropUtils.SetProperty(go, \"name\", \"ChangedInEdit\");"));
                Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
                Assert.IsFalse(result.play_session_only);
                Assert.IsNull(result.persistence_note);
            }
            finally
            {
                PropUtils.PlayModeOverrideForTest = null;
                UnityEngine.Object.DestroyImmediate(go);
            }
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

		// ── 2026-10-12 评测缺陷修复批（枚举直赋/Shader.name/Find hint 运行期化/裸 File） ──

		[Test]
		public void ExecuteCode_EnumDirectAssignment_AppliesAndReadsBack()
		{
			// 评测 P1：lampLight.type = LightType.X 静默失效。根因是 PropUtils 把装箱枚举的
			// 原始值写进 enumValueIndex（序号）——LightType 含别名成员序号表非恒等。
			// Disc(原始值 4) 是分歧点：修复前写成了序号 4 对应的成员。读侧同步返回装箱枚举。
			ExpectLog(LogType.Log, AuditLinePattern);

			Light light = null!;
			try
			{
				var result = ScriptCommands.ExecuteCode(ParamsJson(
					"var host = new GameObject(\"XC_ENUMHOST\");\n" +
					"var l = host.AddComponent<Light>();\n" +
					"l.type = LightType.Disc;\n" +
					"return l.type;\n"));
				Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);

				foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
					if (l.gameObject.name == "XC_ENUMHOST") { light = l; break; }

				Assert.IsNotNull(light, "探针 Light 应存在");
				Assert.AreEqual(LightType.Disc, light.type,
					"引擎侧实际生效值（此前序号/原始值错位写成了别的成员或不变）");
				Assert.AreEqual(LightType.Disc, result.data!.return_value,
					"脚本回读应为装箱枚举本体（D17 后不再退化为裸 int；更早版本返回序号）");
			}
			finally
			{
				if (light != null) UnityEngine.Object.DestroyImmediate(light.gameObject);
			}
		}

		[Test]
		public void ExecuteCode_ShaderName_ReflectsRealName()
		{
			// 评测 P2（三面独立复现）：shader.name 读回空串——序列化通道把 name 劫持到
			// 资产对象的空 m_Name，绕过了 native Object.name 反射。Object 本体成员现走反射。
			ExpectLog(LogType.Log, AuditLinePattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"var sh = Shader.Find(\"Sprites/Default\");\n" +
				"return sh.name;\n"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			Assert.AreEqual("Sprites/Default", result.data!.return_value as string,
				$"shader.name 应返回真实声明名（此前为空串）");
		}

		[Test]
		public void ExecuteCode_FindHit_NoHint_FindMiss_HintWithRuntimeName()
		{
			// HINT-GAMEOBJECT_FIND 运行期化（评测：presence 预扫导致常驻误报）：
			// 命中 → 无提示；落空 → 提示携带实际查找名；无 Find 脚本 → 无提示
			ExpectLog(LogType.Log, AuditLinePattern);

			UnityEngine.GameObject probe = new UnityEngine.GameObject("XC_FINDHIT");
			try
			{
				var hit = ScriptCommands.ExecuteCode(ParamsJson("return GameObject.Find(\"XC_FINDHIT\") != null;"));
				Assert.IsTrue(hit.success);
				CollectionAssert.DoesNotContain(
					(hit.llm_hints ?? new List<LlmHint>()).Select(h => h.code).ToList(),
					HintCodes.GameObjectFind, "Find 命中不应挂提示（常驻误报的根因）");

				var miss = ScriptCommands.ExecuteCode(ParamsJson("return GameObject.Find(\"NoSuchXYZ_123\");"));
				Assert.IsTrue(miss.success, "Find 落空本身不是脚本错误（返回 null）");
				var hint = (miss.llm_hints ?? new List<LlmHint>()).FirstOrDefault(h => h.code == HintCodes.GameObjectFind);
				Assert.IsNotNull(hint, "落空应挂运行期提示");
				StringAssert.Contains("\"NoSuchXYZ_123\"", hint!.message, "内插实际查找名");
				StringAssert.Contains("FindObjectsOfType<GameObject>(true)", hint.suggestion ?? "");
				Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(
					(hint.message ?? "") + (hint.suggestion ?? ""), @"Find\s*\([^)]*,\s*true\)"),
					"文案不得出现不存在的 Find(…, true) 双参形式");

				var findFree = ScriptCommands.ExecuteCode(ParamsJson("return 1 + 1;"));
				Assert.IsTrue(findFree.success);
				CollectionAssert.DoesNotContain(
					(findFree.llm_hints ?? new List<LlmHint>()).Select(h => h.code).ToList(),
					HintCodes.GameObjectFind, "无 Find 调用的脚本不应挂提示");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(probe);
			}
		}

		[Test]
		public void ExecuteCode_BareFile_AmbiguityListsCandidatesAndIoNote()
		{
			// System.* 收敛（2026-10-13）：System.IO 不默认导入（防遮蔽用户项目的 Path/File 类）。
			// 裸 File 仍歧义报错，但候选清单必须列出（含 System.IO.File）并明示全限定可用
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[UCMD\] Script failed"));

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"return File.ReadAllText(\"ProjectSettings/ProjectVersion.txt\");"));

			Assert.IsFalse(result.success, "裸 File 应保持歧义拒绝（多候选短名）");
			var msg = result.errors![0].message;
			StringAssert.Contains("ambiguous", msg);
			StringAssert.Contains("System.IO.File", msg, "候选清单含 System.IO.File");
			StringAssert.Contains("System.IO.File.ReadAllText", msg, "明示全限定 IO 白名单可用");
		}

		[Test]
		public void ExecuteCode_LinqWithoutUsing_FailsWithGuidance_WithUsing_Works()
		{
			// System.* 收敛：System.Linq 不再默认导入（BREAKING）。两道网：
			// 1) 静态 LINQ_MISSING_USING hint；2) 方法未找到错误直接给 using 正字法
			ExpectLog(LogType.Log, AuditLinePattern);
			// 无 using 段是刻意失败：Script failed（逐错误一条）+ 内联失败转储都要预期，
			// 否则真实 TestRunner 的 LogAssert 管控判未处理日志（headless 无此管控）
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			ExpectLog(LogType.Log, new Regex(@"Dumped failed inline code"));

			var hint = ScriptCommands.ExecuteCode(ParamsJson(
				"var arr = new int[] { 3, 1, 2 };\nreturn arr.First();"));
			Assert.IsFalse(hint.success, "缺 using 的 LINQ 调用应解析失败");
			StringAssert.Contains("using System.Linq;", hint.errors![0].message,
				"错误应直接给出 using 建议（最后一道网）");
			CollectionAssert.Contains(
				(hint.llm_hints ?? new List<LlmHint>()).Select(h => h.code).ToList(),
				"LINQ_MISSING_USING", "静态预扫应同时挂 LINQ 缺 using 提示");

			ExpectLog(LogType.Log, AuditLinePattern);
			var ok = ScriptCommands.ExecuteCode(ParamsJson(
				"using System.Linq;\nvar arr = new int[] { 3, 1, 2 };\nreturn arr.First();"));
			Assert.IsTrue(ok.success, ok.errors?.FirstOrDefault()?.message);
			Assert.AreEqual(3, ok.data!.return_value, "显式 using 下 LINQ 扩展方法照常工作");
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
			StringAssert.Contains("OVERWRITES", hint.message, "覆盖语义显式说明（2026-10-30 消费侧：'还在不在'不再靠猜）");

			// 转储内容 = 原样传入代码（未含参数注入——agent 拿到的就是它发来的）
			var root = System.IO.Directory.GetParent(Application.dataPath)!.FullName;
			var dumped = System.IO.Path.Combine(root, "Temp", "last_error_code.ucmd");
			Assert.IsTrue(System.IO.File.Exists(dumped), "转储文件应存在");
			Assert.AreEqual(code, System.IO.File.ReadAllText(dumped), "转储内容=原样代码");
		}

		[Test]
		public void ExecuteCode_ShreddedTransport_ForkHint_AdvisesTransportSwitch()
		{
			// 2026-10-30 消费侧复盘：--code 失败主因是 shell 转义撕裂（奇数引号 = 高置信特征），
			// 此时"编辑转储再跑"是死路（改残骸没用、重发再碎）——提示语应分岔为换传输方式。
			// 措辞是排序建议不是禁令，并保留假阳性逃生口（读转储、完整则照常编辑）
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			ExpectLog(LogType.Log, new Regex(@"Dumped failed inline code"));

			// 奇数个双引号：模拟 shell 吃掉了一个引号的残骸（必然 parse 失败）
			var result = ScriptCommands.ExecuteCode(ParamsJson("var s = \"unterminated;"));

			Assert.IsFalse(result.success);
			var hint = result.llm_hints.FirstOrDefault(h => h.code == "CODE_DUMPED_TO_FILE");
			Assert.IsNotNull(hint, "撕裂路径同样要有转储提示");
			StringAssert.Contains("TRANSPORT", hint!.suggestion ?? "", "撕裂路径主建议=换传输方式");
			StringAssert.Contains("--code-b64", hint.suggestion ?? "");
			StringAssert.Contains("READ the dump", hint.suggestion ?? "", "假阳性逃生口：先读转储再决定");
		}

		[Test]
		public void ShreddedHeuristic_KnownFalsePositive_CharLiteralAndComment()
		{
			// 假阳性清单（措辞已内置逃生口）：char 字面量 '"'、注释内引号——代码其实完整到达；
			// 判据只切换措辞不拦截任何路径，假阳性的代价仅是建议多绕一轮
			Assert.IsTrue(ScriptCommands.LooksShellShredded("var c = '\"';"));
			Assert.IsTrue(ScriptCommands.LooksShellShredded("// she said \"hello\nvar x = 1;"));
			Assert.IsFalse(ScriptCommands.LooksShellShredded("log(\"a\"); log(\"b\");"));
			Assert.IsFalse(ScriptCommands.LooksShellShredded("var x = 1;"));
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
