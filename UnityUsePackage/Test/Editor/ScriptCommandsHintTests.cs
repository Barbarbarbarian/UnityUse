#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor {
	/// <summary>
	/// ScriptCommands 的 llm_hints 填充时机测试：
	/// 语法错误（提前 return 路径）也必须返回 llm_hints——
	/// 那正是 LLM 最需要提示的场景。
	/// </summary>
	[TestFixture]
	public class ScriptCommandsHintTests {
		// NU-115 会话级抑制：本 fixture 多个测试断言同一 code（PARTIAL_RESULTS 等）的
		// 全文/suggestion——每个测试重置为"会话首次"，收尾恢复生产表
		[SetUp]
		public void ResetHintSession() => UnityUse.ScriptExecutor.HintPipeline.ResetSessionForTest();

		[TearDown]
		public void ClearHintSessionOverride() => UnityUse.ScriptExecutor.HintPipeline.ClearStateOverrideForTest();

		// 本套测试的脚本都是故意写错的：a51e363 起失败会落 Debug.LogError（get_logs 可见），
		// 不 Expect 会被 Unity 测试框架按未处理日志判失败。
		// LogScriptFailure 逐错误条目打日志：errorCount 个 Script failed 之后是文件形态的
		// 失败转储 Log（Copied failed script）——都要按序预期
		private static void ExpectFailureLogs(int errorCount)
		{
			try
			{
				for (int i = 0; i < errorCount; i++)
					LogAssert.Expect(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
				LogAssert.Expect(LogType.Log, new Regex(@"Copied failed script"));
			}
			catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
			{
				// AntlrTestRunner（反射直跑）没有 UTF 执行上下文，LogAssert.Expect 访问
				// LogScope.Current 时抛 "No log scope is available"（LogScope 是 internal，
				// 无法提前探测）——此时跳过注册；真实 TestRunnerApi 运行仍然生效
			}
		}

		// 单条 Script failed（路径校验类拒绝等只有一条错误的场景——这些失败在文件
		// 存在性检查之前，不会触发失败转储，别用带 Copied 预期的 ExpectFailureLogs）
		private static void ExpectFailureLog()
		{
			try
			{
				LogAssert.Expect(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			}
			catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
			{
				// AntlrTestRunner（反射直跑）没有 UTF 执行上下文，LogAssert.Expect 访问
				// LogScope.Current 时抛 "No log scope is available"（LogScope 是 internal，
				// 无法提前探测）——此时跳过注册；真实 TestRunnerApi 运行仍然生效
			}
		}

		private static string WriteTempScript(string name, string content)
		{
			var projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
			var path = Path.Combine(projectRoot, "Temp", name);
			File.WriteAllText(path, content);
			return $"Temp/{name}";
		}

		private static string ParamsJson(string scriptPath)
			=> "{\"script_path\":\"" + scriptPath + "\"}";

		[Test]
		public void ParseError_StillReturnsLlmHints()
		{
			// 2026-10 T2 批次：语句体 lambda 已合法（原 fixture 直接执行成功）——改用
			// 经典缺表达式解析错；LAMBDA_SYNTAX 定向提示已随合法化退役，断言收敛为
			// "解析失败仍返回（可能为空的）llm_hints 列表且 success=false"
			var path = WriteTempScript("hint_parse_error_test.ucmd", "var x = ;");

			var parameters = ParamsJson(path);
			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsFalse(result.success, "脚本应执行失败（缺初始化表达式）");
			Assert.IsNotNull(result.errors, "应有语法错误列表");
			Assert.IsTrue(result.errors!.Count > 0, "应有至少一个语法错误");
			Assert.IsNotNull(result.llm_hints, "语法错误时 llm_hints 不应为 null");
		}

		[Test]
		public void SwitchExpression_NowLegal_Executes_NoStaleHint()
		{
			// 2026-10 T2：switch 表达式（C# 8）已合法——直接执行成功，且不得出现已退役的
			// SWITCH_EXPRESSION"不支持"提示（合法脚本误报，SWITCH_STATEMENT 同款教训）
			var path = WriteTempScript("hint_switch_expr_test.ucmd",
				"var y = 1 switch { 1 => \"a\", _ => \"b\" };\nreturn y;");

			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsTrue(result.success, "switch 表达式应执行成功");
			Assert.AreEqual("a", result.data?.return_value?.ToString());
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "SWITCH_EXPRESSION",
				"switch 表达式已合法，退役提示不得再出现");
			CollectionAssert.DoesNotContain(codes, "SWITCH_STATEMENT");
		}

		[Test]
		public void ValidSwitchStatement_NoStaleSwitchHint()
		{
			// 合法 switch 语句：执行成功，且不得出现已删除的 SWITCH_STATEMENT 误报（冒烟反馈）
			var path = WriteTempScript("hint_switch_ok_test.ucmd",
				"var mode = 2;\n" +
				"switch (mode) {\n" +
				"    case 1: return \"one\";\n" +
				"    default: return \"other\";\n" +
				"}\n");

			var result = ScriptCommands.ExecuteScript(ParamsJson(path));
			Assert.IsTrue(result.success, "switch 语句应正常执行");
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "SWITCH_STATEMENT");
			CollectionAssert.DoesNotContain(codes, "SWITCH_EXPRESSION",
				"语句形态 'switch (expr) {' 不触发表达式形态提示");
		}

		[Test]
		public void AwaitKeyword_ParseError_ReturnsAwaitHint()
		{
			// await Foo() 解析必败（await 是合法标识符，事故形态是标识符后紧跟表达式）
			// → AWAIT_SYNTAX 定向提示（2026-10-25 上下文关键字批次）
			var path = WriteTempScript("hint_await_test.ucmd",
				"var r = await Something();\nreturn r;\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "await 事故形态应解析失败");
			CollectionAssert.Contains(result.llm_hints.Select(h => h.code).ToList(), "AWAIT_SYNTAX",
				"解析失败且源含 await 时应返回 AWAIT_SYNTAX 定向提示");
		}

		[Test]
		public void YieldIterator_ParseError_ReturnsYieldHint()
		{
			// yield return 解析必败（yield 是合法标识符）→ YIELD_SYNTAX
			var path = WriteTempScript("hint_yield_test.ucmd",
				"yield return 5;\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "yield return 应解析失败");
			CollectionAssert.Contains(result.llm_hints.Select(h => h.code).ToList(), "YIELD_SYNTAX",
				"解析失败且源含 yield return/break 时应返回 YIELD_SYNTAX 定向提示");
		}

		[Test]
		public void AsyncModifier_ParseError_ReturnsAsyncHint()
		{
			// async 修饰的函数声明解析必败（async 是合法标识符）→ ASYNC_SYNTAX
			var path = WriteTempScript("hint_async_test.ucmd",
				"async void Foo() { return; }\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "async 修饰应解析失败");
			CollectionAssert.Contains(result.llm_hints.Select(h => h.code).ToList(), "ASYNC_SYNTAX",
				"解析失败且源含 async 时应返回 ASYNC_SYNTAX 定向提示");
		}

		[Test]
		public void ContextualKeywordsAsIdentifiers_ValidScript_NoKeywordHints()
		{
			// await/async/yield/lock 是合法标识符（与 C# 上下文关键字语义一致）：
			// 合法用法不触发任何关键字提示；LOCK_STATEMENT 收窄后变量位也不触发。
			// 这是"词只在解析失败时提示"纪律的正向面
			var path = WriteTempScript("hint_identifiers_ok_test.ucmd",
				"var await = 1; var async = 2; var yield = 3; var lock = 4;\n" +
				"var door = new UnityEngine.GameObject(\"probe_identifiers\");\n" +
				"door.name = \"ok\";\n" +
				"var total = await + async + yield + lock;\n" +
				"UnityEngine.Object.DestroyImmediate(door);\n" +
				"return total;\n");

			var result = ScriptCommands.ExecuteScript(ParamsJson(path));
			Assert.IsTrue(result.success, "四个上下文关键字作标识符是合法脚本");
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "AWAIT_SYNTAX");
			CollectionAssert.DoesNotContain(codes, "ASYNC_SYNTAX");
			CollectionAssert.DoesNotContain(codes, "YIELD_SYNTAX");
			CollectionAssert.DoesNotContain(codes, "LOCK_STATEMENT");
		}

		[Test]
		public void ReflectionWriteError_ReturnsReflectionHint()
		{
			// 反射写（2026-09 起读侧放行，本测试改为写形态）：运行时守卫拦截 + REFLECTION_USAGE 提示。
			// 用 Vector3 声明字段——GameObject.m_Name 是 native 字段，托管 GetField 返回 null
			var path = WriteTempScript("hint_reflection_test.ucmd",
				"using System.Reflection;\n" +
				"var v = new Vector3(1, 2, 3);\n" +
				"var f = v.GetType().GetField(\"x\", BindingFlags.Public | BindingFlags.Instance);\n" +
				"f.SetValue(v, 5f);\n");

			var parameters = ParamsJson(path);
			ExpectFailureLog();
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsFalse(result.success);
			CollectionAssert.Contains(
				result.llm_hints.Select(h => h.code).ToList(),
				"REFLECTION_USAGE");
		}

		[Test]
		public void ModifierFunctionDef_Absorbed_Executes_NoHint()
		{
			// 2026-10 修饰词吸收批次：public/private/protected/internal/static 在函数与
			// 类型化声明位被解析丢弃——static string GetPath(...) 直接执行成功，且不得
			// 出现已退役的 CSHARP_FUNCTION_DEF 误报（合法脚本含该模式，无条件正则会误报）
			var path = WriteTempScript("hint_funcdef_absorbed_test.ucmd",
				"static string GetPath(Transform t) { return t.name; }\n" +
				"public int Calc(int n) { return n * 2; }\n" +
				"return Calc(21);\n");

			var parameters = ParamsJson(path);
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsTrue(result.success, "修饰词函数声明应被吸收并执行成功");
			Assert.AreEqual(42, int.Parse(result.data?.return_value?.ToString() ?? "0"));
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "CSHARP_FUNCTION_DEF",
				"吸收后合法脚本不得再触发已退役的修饰词提示");
		}

		[Test]
		public void SemanticModifier_StillRejected_WithAsyncHint()
		{
			// 语义词不吸收：async void Foo() 仍解析失败，ASYNC_SYNTAX 定向提示指路
			var path = WriteTempScript("hint_async_func_test.ucmd",
				"async void Foo() { print(1); }\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "async 修饰不应被吸收");
			CollectionAssert.Contains(result.llm_hints.Select(h => h.code).ToList(), "ASYNC_SYNTAX");
		}

		[Test]
		public void TypedFunctionDef_NoModifierHint()
		{
			// 无修饰符的类型化函数声明（含递归/嵌套定义）是合法 UCMD 且能执行成功；
			// 若命中 CSHARP_FUNCTION_DEF，agent 会误以为该写法不被支持而绕开它。
			var path = WriteTempScript("hint_typedfunc_ok_test.ucmd",
				"int Twice(int n) { return n * 2; }\n");

			var parameters = ParamsJson(path);
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsTrue(result.success, "类型化顶层函数应执行成功");
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "CSHARP_FUNCTION_DEF");
			// 成功执行无残留问题，不应出现 PARTIAL_RESULTS
			CollectionAssert.DoesNotContain(codes, "PARTIAL_RESULTS",
				"成功执行的脚本不应带部分成果清理提示");
		}

		[Test]
		public void ParseError_NoPartialResultsHint()
		{
			// 解析错误发生在执行开始前，不产生任何场景残留——PARTIAL_RESULTS 只属于运行期失败。
			// 2026-10 T2 批次：语句体 lambda 已合法（原 fixture 直接执行成功），换经典缺初始化错
			var path = WriteTempScript("hint_no_partial_on_parse.ucmd", "var x = ;\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "语法错误应执行失败");
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "PARTIAL_RESULTS",
				"解析错误未执行任何语句，不应提示清理部分成果");
		}

		[Test]
		public void RuntimeFailure_ReturnsPartialResultsHint()
		{
			// 运行期失败（执行已开始、无回滚承诺）：第二行才失败，第一行创建的对象留在场景中。
			// PARTIAL_RESULTS 应出现并给出清理指引（2026-10-07 部分成果提示批次）
			var path = WriteTempScript("hint_partial_results_test.ucmd",
				"var go = new GameObject(\"HintPartialProbe\");\n" +
				"var x = no_such_variable_xyz;\n");

			try
			{
				ExpectFailureLog();
				var result = ScriptCommands.ExecuteScript(ParamsJson(path));

				Assert.IsFalse(result.success, "未声明变量应导致运行期失败");
				var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
				CollectionAssert.Contains(codes, "PARTIAL_RESULTS", "运行期失败应带部分成果清理提示");
				var hint = result.llm_hints!.First(h => h.code == "PARTIAL_RESULTS");
				StringAssert.Contains("list_hierarchy", hint.suggestion, "清理指引应给出检查命令");
			}
			finally
			{
				// 清理脚本第一行创建的探针对象（运行期失败不回滚）
				var probe = UnityEngine.GameObject.Find("HintPartialProbe");
				if (probe != null) UnityEngine.Object.DestroyImmediate(probe);
			}
		}

		// ── 脚本路径沙箱 + delete_on_success 收紧（2026-10 安全第二轮 P1-1） ──

		private static string ProjectRoot()
			=> Directory.GetParent(Application.dataPath)!.FullName;

		[Test]
		public void ExecuteScript_AbsolutePathOutsideProject_Rejected()
		{
			// 工程根外的绝对路径此前直接放行（可加载任意文件 + delete_on_success 删任意文件）
			var driveRoot = Path.GetPathRoot(Path.GetFullPath("/"))!;
			var outside = (driveRoot + "unityuse_outside_sandbox_test.ucmd").Replace('\\', '/');

			ExpectFailureLog();
			var result = ScriptCommands.ExecuteScript("{\"script_path\":\"" + outside + "\"}");

			Assert.IsFalse(result.success, "工程外绝对路径应被拒绝");
			StringAssert.Contains("outside the Unity project", result.errors![0].message);
			// 报错必须自带所连工程标识（2026-10-07 串线排查）：多工程并开时 agent 才能看出
			// 是"路径不在当前配对的工程里"而不是"绝对路径不支持"
			StringAssert.Contains("The connected Unity project is", result.errors![0].message);
			StringAssert.Contains("root:", result.errors![0].message);
			StringAssert.Contains("re-pair", result.errors![0].message);
		}

		[Test]
		public void ExecuteScript_RelativePathTraversal_Rejected()
		{
			// "../" 出工程根：Combine 出的字符串仍以工程根开头，必须 GetFullPath 归一后再判边界
			ExpectFailureLog();
			var result = ScriptCommands.ExecuteScript(
				"{\"script_path\":\"../../../../../../outside_unityuse.ucmd\"}");

			Assert.IsFalse(result.success, "越出工程根的相对路径应被拒绝");
			StringAssert.Contains("outside the Unity project", result.errors![0].message);
		}

		[Test]
		public void ExecuteScript_DeleteOnSuccess_NonUcmd_RejectedAndKept()
		{
			// 非 .ucmd 文件不删也不执行；agent 被引导改用自己的文件工具（对用户可见）
			var rel = WriteTempScript("delete_guard_test.txt", "return 42;\n");
			var fullPath = Path.Combine(ProjectRoot(), "Temp", "delete_guard_test.txt");
			try
			{
				ExpectFailureLog();
				var result = ScriptCommands.ExecuteScript(
					"{\"script_path\":\"" + rel + "\",\"delete_on_success\":true}");

				Assert.IsFalse(result.success, "delete_on_success + 非 .ucmd 应被拒绝");
				StringAssert.Contains(".ucmd", result.errors![0].message);
				Assert.IsTrue(File.Exists(fullPath), "非 .ucmd 文件不得被删除");
			}
			finally
			{
				File.Delete(fullPath);
			}
		}

		[Test]
		public void ExecuteScript_DeleteOnSuccess_Ucmd_DeletedAfterSuccess()
		{
			var rel = WriteTempScript("delete_ok_test.ucmd", "return 42;\n");
			var fullPath = Path.Combine(ProjectRoot(), "Temp", "delete_ok_test.ucmd");

			var result = ScriptCommands.ExecuteScript(
				"{\"script_path\":\"" + rel + "\",\"delete_on_success\":true}");

			Assert.IsTrue(result.success, "正常流程不应被收紧破坏");
			Assert.IsFalse(File.Exists(fullPath), "成功执行后临时 .ucmd 应被删除");
		}

		[Test]
		public void NamedArguments_ParseError_ReturnsNamedArgumentsHint()
		{
			// Foo(x: 1) 解析必败（命名参数 1.0 冻结"不支持"，NU-71 裁决②）→ NAMED_ARGUMENTS；
			// 实参跨行形态一并锁定（锚 (?<=[(,]\s*) 的 \s* 跨换行）
			var path = WriteTempScript("hint_named_args_test.ucmd",
				"var t = FindObject(\"Player\");\n" +
				"SetPos(t,\n" +
				"    x: 1,\n" +
				"    y: 2);\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "命名参数应解析失败");
			CollectionAssert.Contains(result.llm_hints.Select(h => h.code).ToList(), "NAMED_ARGUMENTS",
				"解析失败且实参位含 name: 形态时应返回 NAMED_ARGUMENTS 定向提示");
		}

		[Test]
		public void LegalColonShapes_UnrelatedParseError_NoNamedArgumentsHint()
		{
			// 误报面锁定：解析因 2L（INT_SUFFIX）失败，脚本含全部合法冒号形态——
			// 匿名对象 name: 属性、三元 a : b、switch 的 case X:/default: 都不得触发
			// NAMED_ARGUMENTS（锚定实参位 + 掩码的双重防线）
			var path = WriteTempScript("hint_named_args_misfire_test.ucmd",
				"var o = new { name: \"x\", mode: 2 };\n" +
				"var r = mode > 1 ? o.name : \"fallback\";\n" +
				"switch (mode) { case 1: return \"one\"; default: return \"other\"; }\n" +
				"return 2L;\n");

			ExpectFailureLogs(1);
			var result = ScriptCommands.ExecuteScript(ParamsJson(path));

			Assert.IsFalse(result.success, "2L 应解析失败（INT_SUFFIX 事故形态）");
			var codes = result.llm_hints?.Select(h => h.code).ToList() ?? new List<string>();
			CollectionAssert.DoesNotContain(codes, "NAMED_ARGUMENTS",
				"匿名对象冒号属性/三元/switch case 不得误触发 NAMED_ARGUMENTS");
		}
	}
}
