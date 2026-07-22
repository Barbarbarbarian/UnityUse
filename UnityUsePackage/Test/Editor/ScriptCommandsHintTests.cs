#nullable enable
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor {
	/// <summary>
	/// ScriptCommands 的 llm_hints 填充时机测试：
	/// 语法错误（提前 return 路径）也必须返回 llm_hints——
	/// 那正是 LLM 最需要提示的场景。
	/// </summary>
	[TestFixture]
	public class ScriptCommandsHintTests {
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
			var result = ScriptCommands.ExecuteScript(parameters);

			Assert.IsFalse(result.success);
			CollectionAssert.Contains(
				result.llm_hints.Select(h => h.code).ToList(),
				"REFLECTION_USAGE");
		}
	}
}
