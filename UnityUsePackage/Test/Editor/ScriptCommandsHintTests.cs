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
		// 本套测试的脚本都是故意写错的：a51e363 起失败会落 Debug.LogError（get_logs 可见），
		// 不 Expect 会被 Unity 测试框架按未处理日志判失败
		private static void ExpectFailureLog()
		{
			try
			{
				LogAssert.Expect(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
			}
			catch (System.InvalidOperationException)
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
			// '=>' 既是语法错误（UCMD 不支持 lambda），又命中 ARROW_FUNCTION 提示
			var path = WriteTempScript("hint_parse_error_test.ucmd", "var f = (x) => x + 1;\n");

			var parameters = ParamsJson(path);
			ExpectFailureLog();
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsFalse(result.success, "脚本应执行失败（语法错误）");
			Assert.IsNotNull(result.errors, "应有语法错误列表");
			Assert.IsTrue(result.errors!.Count > 0, "应有至少一个语法错误");
			Assert.IsNotNull(result.llm_hints, "语法错误时 llm_hints 不应为 null");
			CollectionAssert.Contains(
				result.llm_hints.Select(h => h.code).ToList(),
				"ARROW_FUNCTION",
				"语法错误时也应返回 llm_hints");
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
		public void CSharpStyleFunctionDef_ReturnsFunctionHint()
		{
			// agent 反馈：写 C# 式函数声明 static string GetPath(Transform t) { ... } 得到
			// 难以理解的解析错误。应提示改用 UCMD 的 function 语法。
			var path = WriteTempScript("hint_funcdef_test.ucmd",
				"static string GetPath(Transform t) { return t.name; }\n");

			var parameters = ParamsJson(path);
			ExpectFailureLog();
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsFalse(result.success, "C# 式函数声明应执行失败");
			CollectionAssert.Contains(
				result.llm_hints.Select(h => h.code).ToList(),
				"CSHARP_FUNCTION_DEF");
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
		}
	}
}
