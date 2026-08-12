#nullable enable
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
			=> LogAssert.Expect(LogType.Error, new Regex(@"\[UCMD\] Script failed"));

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
		public void ReflectionError_ReturnsReflectionHint()
		{
			// 反射写法：运行时守卫拦截 + REFLECTION_USAGE 提示
			var path = WriteTempScript("hint_reflection_test.ucmd",
				"var go = new GameObject(\"H\");\n" +
				"var f = go.GetType().GetField(\"m_Name\");\n");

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
		public void TypedLocalFunctionDef_ReturnsFunctionHint()
		{
			// 无修饰符的 C# 式本地函数 string GetPath(t) { ... } 同样应命中提示。
			// （该写法可能被误解析为"类型化变量声明 + 括号表达式"而侥幸执行，
			//   因此只断言提示存在，不断言执行失败。）
			var path = WriteTempScript("hint_localfuncdef_test.ucmd",
				"string GetPath(Transform t) { return t.name; }\n");

			var parameters = ParamsJson(path);
			var result = ScriptCommands.ExecuteScript(parameters);

			CollectionAssert.Contains(
				result.llm_hints.Select(h => h.code).ToList(),
				"CSHARP_FUNCTION_DEF");
		}
	}
}
