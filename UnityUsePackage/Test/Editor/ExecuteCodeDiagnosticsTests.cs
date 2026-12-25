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
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// execute_code 的诊断质量（NU-90 / NU-92 / NU-99 三票的命令级回归），全部经
	/// ScriptCommands.ExecuteCode——与 execute_script / execute_stdin 同一执行核心：
	/// <list type="bullet">
	/// <item>行号坐标：带 @param 的脚本，响应里的位置必须相对调用方传入的代码（参数注入前导
	///   此前让 50 行的脚本报 Line 52）</item>
	/// <item>未闭合字符串：行尾漏引号的形态此前被静默接受，现在报错并带定向提示</item>
	/// <item>多字符 char 字面量：'<$' 此前报裸 Unexpected token，现在单条定向报错 + 提示</item>
	/// <item>泛型实例方法：裸调用给定向文案 + 位置；ConvertAll&lt;T&gt;(lambda) 可用</item>
	/// </list>
	/// </summary>
	[TestFixture]
	public class ExecuteCodeDiagnosticsTests
	{
		// NU-115 会话级抑制：本 fixture 断言 hint 全文（EXCEPTION_CAUGHT 的 L2/L5 等）
		// ——每个测试重置为"会话首次"，收尾恢复生产表
		[SetUp]
		public void ResetHintSession() => UnityUse.ScriptExecutor.HintPipeline.ResetSessionForTest();

		[TearDown]
		public void ClearHintSessionOverride() => UnityUse.ScriptExecutor.HintPipeline.ClearStateOverrideForTest();

		// 测试程序集不引用 Newtonsoft——自带最小 JSON 字符串转义（\ " \n \r）
		private static string JsonStr(string s) =>
			"\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";

		// LogAssert 需要 log scope——headless 反射 runner 没有时跳过注册（ExecuteCodeTests 同款）
		private static void ExpectLog(LogType type, Regex pattern) => ExpectLog(type, pattern, 1);

		// NU-150：一条失败脚本会按 result.errors.Count 逐条 LogScriptFailure——交互式 Test Runner
		// 的 LogAssert 对未 Expect 的 Error 判失败（无头 runner 不做 LogAssert 检查，AGENTS.md
		// 「TWO RUNNER DIVERGENCES」第 2 条），Expect 条数必须与将产生的错误条数一致
		private static void ExpectLog(LogType type, Regex pattern, int count)
		{
			for (var i = 0; i < count; i++)
			{
				try { LogAssert.Expect(type, pattern); }
				catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
			}
		}

		private static string ParamsJson(string code, string? argsJson = null)
		{
			var payload = "{\"code\":" + JsonStr(code);
			if (argsJson != null) payload += ",\"args\":" + argsJson;
			return payload + "}";
		}

		private static readonly Regex AuditLinePattern = new Regex(@"\[UCMD\] execute_code \(\d+ chars\):");
		private static readonly Regex ScriptFailedPattern = new Regex(@"\[UCMD\] Script failed");
		private static readonly Regex DumpedPattern = new Regex(@"Dumped failed inline code");

		// ── 行号坐标（NU-90）──

		[Test]
		public void ParamScript_ParseError_LineAndMessageRelativeToPassedCode()
		{
			ExpectLog(LogType.Error, ScriptFailedPattern);

			// 2 个带默认值的 @param → 注入前导 4 行（2 行注释 + 2 行声明）
			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"// @param radius : float = -1 \"Radius\"\n" +
				"// @param intensity : float = -1 \"Intensity\"\n" +
				"var a = 1\n" +
				"var b = 2;\n" +
				"return a;"));

			Assert.IsFalse(result.success);
			var error = result.errors![0];
			Assert.AreEqual(4, error.line, "错误定位在下一 token（第 4 行），注入前导不计入");
			StringAssert.Contains("Expected ';'", error.message);
			StringAssert.Contains("statement ends at line 3", error.message, "文案里内嵌的行号同样换算");
			Assert.AreEqual(0, result.line_offset, "已换算到调用方坐标——不再需要调用方减偏移");
		}

		[Test]
		public void ParamScript_RuntimeError_LineAndCodeContextRelativeToPassedCode()
		{
			ExpectLog(LogType.Error, ScriptFailedPattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"// @param radius : float = -1 \"Radius\"\n" +
				"var a = new int[1];\n" +
				"var x = a[5];\n" +
				"return x;"));

			Assert.IsFalse(result.success);
			var error = result.errors![0];
			Assert.AreEqual(3, error.line, "此前报 6（前导 3 行）");
			Assert.AreEqual(9, error.column);
			StringAssert.Contains(">   3 | var x = a[5];", error.code);
			StringAssert.Contains("    2 | var a = new int[1];", error.code, "上下文取调用方的原始脚本");
			StringAssert.DoesNotContain("Injected parameters", error.code, "不再把注入前导当成脚本内容展示");
			StringAssert.DoesNotContain("var radius", error.code);
			Assert.AreEqual(0, result.line_offset);
		}

		[Test]
		public void ParamScript_ExceptionCaughtHint_LinesRelativeToPassedCode()
		{
			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"// @param n : int = 1 \"N\"\n" +
				"try {\n" +
				"    var a = new int[1];\n" +
				"    var x = a[5];\n" +
				"} catch (Exception ex) {\n" +
				"    log(\"caught\");\n" +
				"}\n" +
				"return 1;"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			var hint = result.llm_hints.FirstOrDefault(h => h.code == "EXCEPTION_CAUGHT");
			Assert.IsNotNull(hint, "被 catch 的异常带 EXCEPTION_CAUGHT 提示");
			// 两处行号分别是 try 语句与 catch 子句所在行
			StringAssert.StartsWith("exception caught at L2 handled by catch at L5:", hint!.message,
				"此前报 L5 / L8（前导 3 行）");
		}

		[Test]
		public void RemapLinesToSource_CoversErrorsWarningsHints_AndZeroesTheOffset()
		{
			// 纯函数直测（慢语句警告难以在命令级稳定构造）
			var result = new ScriptCommands.ExecuteScriptResult
			{
				errors = new List<ScriptCommands.ExecuteScriptError>
				{
					new ScriptCommands.ExecuteScriptError { line = 52, column = 148, message = "Unexpected token: 'x'; statement ends at line 51" },
					new ScriptCommands.ExecuteScriptError { line = 3, column = 1, message = "preamble blowup", code = "ctx" },
					new ScriptCommands.ExecuteScriptError { line = -1, column = -1, message = "no position" },
				},
				data = new ScriptResultData(),
				line_offset = 7,
			};
			result.data.slow_statement_warnings.Add(new SlowStatementWarning { line = 45, column = 1, statement = "s" });
			result.llm_hints.Add(new LlmHint { code = "EXCEPTION_CAUGHT", line = 44, line2 = 47,
				message = "exception caught at L44 handled by catch at L47: layer L99 missing" });
			result.llm_hints.Add(new LlmHint { code = "OTHER", message = "L99 is not a script line" });

			ScriptCommands.RemapLinesToSource(result, "a\nb\nc", 7);

			Assert.AreEqual(45, result.errors![0].line);
			Assert.AreEqual("Unexpected token: 'x'; statement ends at line 44", result.errors[0].message);
			Assert.AreEqual(1, result.errors[1].line, "前导里的错误：调用方脚本没有对应行，指到第 1 行");
			StringAssert.StartsWith("[error in the injected @param preamble, not in your script] preamble blowup", result.errors[1].message);
			Assert.IsNull(result.errors[1].code, "前导错误没有可展示的脚本上下文");
			Assert.AreEqual(-1, result.errors[2].line, "无位置的报错保持原样");
			Assert.AreEqual(38, result.data!.slow_statement_warnings[0].line);
			// NU-115：位置是结构化字段（line/line2），换算按字段进行、文案按字段值重建
			Assert.AreEqual(37, result.llm_hints[0].line);
			Assert.AreEqual(40, result.llm_hints[0].line2);
			Assert.AreEqual("exception caught at L37 handled by catch at L40: layer L99 missing", result.llm_hints[0].message,
				"只换算两处行号引用，异常消息正文里的 L99 不是行号");
			Assert.AreEqual("L99 is not a script line", result.llm_hints[1].message, "无位置字段的提示文案不动");
			Assert.AreEqual(0, result.line_offset);
		}

		[Test]
		public void RemapLinesToSource_NoInjection_IsANoOp()
		{
			var result = new ScriptCommands.ExecuteScriptResult
			{
				errors = new List<ScriptCommands.ExecuteScriptError>
				{
					new ScriptCommands.ExecuteScriptError { line = 3, column = 9, message = "x" },
				},
			};

			ScriptCommands.RemapLinesToSource(result, "a\nb\nc", 0);

			Assert.AreEqual(3, result.errors![0].line);
		}

		// ── 未闭合字符串（NU-99）──

		[Test]
		public void UnterminatedString_QuoteLostAtLineEnd_NowFailsInsteadOfRunningSilently()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, ScriptFailedPattern);
			ExpectLog(LogType.Log, DumpedPattern);

			// 此前 ACCEPT 并按 log("hello") 执行——字符串吞到行尾（C# 是 CS1010）
			var result = ScriptCommands.ExecuteCode(ParamsJson("log(\"hello\n);\nreturn 1;"));

			Assert.IsFalse(result.success);
			var error = result.errors![0];
			Assert.AreEqual(1, error.line, "定位到起始引号，不是下一行");
			Assert.AreEqual(5, error.column);
			StringAssert.StartsWith("Unterminated string literal", error.message);
			Assert.AreEqual(1, result.errors.Count, "单条定向报错，不带语法级联");
			Assert.AreEqual("UNTERMINATED_STRING", result.llm_hints[0].code, "排最前：它是本次失败的直接原因");
		}

		[Test]
		public void ParamScript_UnterminatedString_LineRelativeToPassedCode()
		{
			// NU-90 原形的最小复刻：多行语句里的字符串被裸换行截断，脚本带 @param。
			// 此前报 Line 8（实际第 3 行 + 前导 4 行）+ Unexpected token: '";'
			ExpectLog(LogType.Error, ScriptFailedPattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"// @param radius : float = -1 \"Radius\"\n" +
				"// @param intensity : float = -1 \"Intensity\"\n" +
				"var s = \"line one\n" +
				"\";\n" +
				"return s;"));

			Assert.IsFalse(result.success);
			Assert.AreEqual(1, result.errors!.Count);
			Assert.AreEqual(3, result.errors[0].line);
			Assert.AreEqual(9, result.errors[0].column);
			StringAssert.StartsWith("Unterminated string literal", result.errors[0].message);
			Assert.AreEqual("UNTERMINATED_STRING", result.llm_hints[0].code);
		}

		// ── 多字符 char 字面量（NU-109）：词法层不可见形态的定向诊断 ──

		[Test]
		public void MultiCharLiteral_ParseFailure_TargetedHintInsertedFirst()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, ScriptFailedPattern);
			ExpectLog(LogType.Log, DumpedPattern);

			// run3i S4 原形：PPtr 类字段名 '<$' 应写字符串。此前报裸 "Unexpected token: '''" 无提示
			var result = ScriptCommands.ExecuteCode(ParamsJson("var c = '<$';\nreturn c;"));

			Assert.IsFalse(result.success);
			Assert.AreEqual(1, result.errors!.Count, "单条定向报错，不带动词法碎片引起的语法级联");
			StringAssert.StartsWith("Character literal '<$' has 2 characters", result.errors[0].message);
			Assert.AreEqual("MULTI_CHAR_LITERAL", result.llm_hints[0].code, "排最前：它是本次失败的直接原因");
		}

		// ── 数组泛型实参（NU-123）：解析失败的定向提示 + LINQ 误报抑制 ──

		[Test]
		public void ArrayGenericArg_ParseFailure_TargetedHint_SuppressesLinqNoise()
		{
			// 该输入确定性产生两条 ANTLR 解析错误（']' 与级联 ')'，见 NU-150）——
			// LogScriptFailure 逐条记 Error，Expect 条数必须对齐
			ExpectLog(LogType.Error, ScriptFailedPattern, 2);

			// names.Reverse() 是 List<T> 实例方法、并非 LINQ——presence 匹配对它误报，
			// 复刻 atp2 "无 LINQ 调用却挂 LINQ_MISSING_USING" 的现场
			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"var slots = new List<int[]>();\n" +
				"var names = new List<string>();\n" +
				"names.Reverse();\n" +
				"return slots;"));

			Assert.IsFalse(result.success);
			StringAssert.Contains("Unexpected token: ']'", result.errors![0].message);
			var targeted = result.llm_hints.FirstOrDefault(h => h.code == "ARRAY_GENERIC_ARGUMENT");
			Assert.IsNotNull(targeted, "解析失败 + 数组泛型实参形状 → 定向提示");
			StringAssert.Contains("generic type argument", targeted!.message);
			CollectionAssert.DoesNotContain(result.llm_hints.Select(h => h.code).ToList(), "LINQ_MISSING_USING",
				"该场景的 LINQ presence 提示属误报，必须抑制");
		}

		// ── 大内联代码传输成本提示（NU-155）：>8KB 挂 LARGE_INLINE_CODE，重试只重发路径 ──

		[Test]
		public void LargeInlineCode_Hint_RidesOnSuccess()
		{
			ExpectLog(LogType.Log, AuditLinePattern);

			// 注释行填充跨过 8KB 阈值；代码本身合法（解析零错误 → 不需要 LogAssert.Expect Error）
			var padding = "// " + new string('x', 80) + "\n";
			var code = string.Concat(System.Linq.Enumerable.Repeat(padding, (8 * 1024) / padding.Length + 1)) + "return 1;";
			Assert.Greater(code.Length, 8 * 1024, "填充必须跨过阈值");
			var result = ScriptCommands.ExecuteCode(ParamsJson(code));

			Assert.IsTrue(result.success);
			var large = result.llm_hints.FirstOrDefault(h => h.code == "LARGE_INLINE_CODE");
			Assert.IsNotNull(large, "超阈值内联代码必须挂传输成本提示");
			StringAssert.Contains("execute_script", large!.suggestion);
		}

		[Test]
		public void LargeInlineCode_ShortCode_NoHint()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			var result = ScriptCommands.ExecuteCode(ParamsJson("return 1;"));

			Assert.IsTrue(result.success);
			CollectionAssert.DoesNotContain(result.llm_hints.Select(h => h.code).ToList(), "LARGE_INLINE_CODE",
				"阈值以下的内联代码不挂提示");
		}

		// ── 编译台账警告（NU-138）：脚本跑在旧程序集上时披露真实原因 ──

		[Test]
		public void CompileFailedLedger_WarningHint_RidesOnSuccess()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = () =>
				new UnityUse.Editor.Utils.RefreshCompileNote.ScriptCompileVerdict
				{
					state = UnityUse.Editor.Utils.RefreshCompileNote.StateFailed,
					failed_assemblies = { "A.Foo", "B.Bar", "C.Baz" },
					first_error = "Assets\\x.cs(3,7): error CS0104: ambiguous 'Object'",
				};
			try
			{
				var result = ScriptCommands.ExecuteCode(ParamsJson("return 42;"));
				Assert.IsTrue(result.success, "脚本本身成功——hint 是增量披露，不改拒绝语义");
				var hint = result.llm_hints.FirstOrDefault(h => h.code == "COMPILE_FAILED");
				Assert.IsNotNull(hint, "台账 failed → COMPILE_FAILED hint");
				StringAssert.Contains("3 assemblies", hint!.message);
				StringAssert.Contains("stale dll rather than a typo", hint.message);
				StringAssert.Contains("CS0104", hint.message);
				StringAssert.Contains("get_logs --level=error", hint.suggestion);
			}
			finally { UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = null; }
		}

		[Test]
		public void StaleSourcesLedger_WarningHint_NamesAssemblies()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = () =>
				new UnityUse.Editor.Utils.RefreshCompileNote.ScriptCompileVerdict
				{
					state = UnityUse.Editor.Utils.RefreshCompileNote.StateStale,
					stale_assemblies = { "A.Foo", "B.Bar", "C.Baz", "D.Qux" },
				};
			try
			{
				var result = ScriptCommands.ExecuteCode(ParamsJson("return 1;"));
				var hint = result.llm_hints.FirstOrDefault(h => h.code == "STALE_SOURCES");
				Assert.IsNotNull(hint, "台账 stale → STALE_SOURCES hint");
				StringAssert.Contains("4 assemblies have sources newer than their dlls", hint!.message);
				StringAssert.Contains("(+1 more)", hint.message);
				StringAssert.Contains("refresh_assets", hint.suggestion);
			}
			finally { UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = null; }
		}

		[Test]
		public void CleanLedger_NoCompileHints()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			// NU-205：真实台账的状态取决于宿主工程的编译史——git worktree 新检出（mtime 全新、
			// 内容未变、Bee 不重编译）时台账如实报 stale，读真实台账的断言必败（同提交 5 轮
			// 3 过 2 败）。测"干净台账不加 hint"就喂一份干净的覆盖判定，不赌宿主状态；
			// 真实台账路径由活体编辑器的 refresh_assets 契约覆盖
			UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = () =>
				new UnityUse.Editor.Utils.RefreshCompileNote.ScriptCompileVerdict
				{
					state = UnityUse.Editor.Utils.RefreshCompileNote.StateUpToDate,
				};
			try
			{
				var result = ScriptCommands.ExecuteCode(ParamsJson("return 1;"));
				Assert.IsNull(result.llm_hints.FirstOrDefault(h => h.code == "COMPILE_FAILED"),
					"台账干净时不加编译警告");
				Assert.IsNull(result.llm_hints.FirstOrDefault(h => h.code == "STALE_SOURCES"));
			}
			finally { UnityUse.Editor.Commands.SceneCommands.BuildVerdictOverrideForTest = null; }
		}

		// ── 泛型实例方法（NU-92）──

		[Test]
		public void BareGenericInstanceMethod_GetsGuidanceAndACallSitePosition()
		{
			ExpectLog(LogType.Log, AuditLinePattern);
			ExpectLog(LogType.Error, ScriptFailedPattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"var paths = new List<string> { \"a/b.txt\" };\n" +
				"var r = paths.ConvertAll(p => p.Length);\n" +
				"return r;"));

			Assert.IsFalse(result.success);
			var error = result.errors![0];
			StringAssert.Contains("'ConvertAll' is a generic method: ConvertAll<TOutput>(Converter<String, TOutput>)", error.message);
			StringAssert.Contains("does not infer type arguments for generic instance methods", error.message);
			Assert.AreEqual(2, error.line, "此前 line/column 均为 -1");
			Assert.AreEqual(1, error.column);
			StringAssert.Contains(">   2 | var r = paths.ConvertAll(p => p.Length);", error.code);
		}

		[Test]
		public void ConvertAll_WithExplicitTypeArgument_Runs()
		{
			ExpectLog(LogType.Log, AuditLinePattern);

			var result = ScriptCommands.ExecuteCode(ParamsJson(
				"var paths = new List<string> { \"a/b.txt\", \"c/d.txt\" };\n" +
				"return paths.ConvertAll<string>(p => System.IO.Path.GetFileName(p));"));

			Assert.IsTrue(result.success, result.errors?.FirstOrDefault()?.message);
			var names = (List<string>)result.data!.return_value!;
			CollectionAssert.AreEqual(new[] { "b.txt", "d.txt" }, names);
		}
	}
}
