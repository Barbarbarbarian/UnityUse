using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// D12（2026-10 基准 nova-MCP T1）：字符串值中出现 "=>" 等形态误报 ARROW_FUNCTION——
	/// 字面量与注释的内容不是代码。Check 现先经 MaskLiteralsAndComments 掩码（字符串/插值/
	/// 字符字面量 + 行/块注释）再扫全部模式；真代码形态照常触发。
	/// </summary>
	[TestFixture]
	public class LlmHintLiteralMaskingTests
	{
		private static string Codes(string script) =>
			string.Join(",", LlmHintChecker.Check(script).Select(h => h.code));

		[Test]
		public void ArrowInsideStringLiteral_NoHint()
		{
			// 基准现场：字符串值里的 "=>"
			var codes = Codes("var desc = \"map x => x + 1\";\nlog(desc);\nreturn 1;");
			StringAssert.DoesNotContain("ARROW_FUNCTION", codes);
		}

		[Test]
		public void ArrowInInterpolatedString_NoHint()
		{
			var codes = Codes("var k = \"k\";\nlog($\"selector {k} => value\");\nreturn 1;");
			StringAssert.DoesNotContain("ARROW_FUNCTION", codes);
		}

		[Test]
		public void ArrowInComment_NoHint()
		{
			var codes = Codes("// rewrite as x => x * 2 later\nreturn 1;");
			StringAssert.DoesNotContain("ARROW_FUNCTION", codes);
		}

		[Test]
		public void ValidLambda_NoArrowHint()
		{
			// 2026-10 lambda 批次：表达式体 lambda 合法，Check() 不再对 '=>' 无条件提示
			//（定向的 LAMBDA_SYNTAX 在解析失败路径，由 ScriptCommands 追加）
			var codes = Codes("var f = arr.Where(x => x > 1);\nreturn 1;");
			StringAssert.DoesNotContain("ARROW_FUNCTION", codes);
		}

		[Test]
		public void ReflectionPatternInString_NoHint()
		{
			var codes = Codes("log(\"blocked: .SetValue(obj, name, value)\");\nreturn 1;");
			StringAssert.DoesNotContain("REFLECTION_USAGE", codes);
		}

		[Test]
		public void LinqCallInString_NoMissingUsingHint()
		{
			// .First( 出现在字符串值里不应触发 LINQ_MISSING_USING；真调用仍触发
			StringAssert.DoesNotContain("LINQ_MISSING_USING",
				Codes("var s = \"call .First() to take one\";\nlog(s);\nreturn 1;"));
			StringAssert.Contains("LINQ_MISSING_USING",
				Codes("var a = new int[] { 1 };\nreturn a.First();"));
		}

		[Test]
		public void EscapedQuoteInsideString_DoesNotLeak()
		{
			// 转义引号后的 "=>" 仍在字面量内，不得泄漏成代码
			var codes = Codes("var s = \"he said \\\"hi\\\" => ok\";\nreturn s.Length;");
			StringAssert.DoesNotContain("ARROW_FUNCTION", codes);
		}

		[Test]
		public void AccessModifierExampleInComment_NoFunctionDefHint()
		{
			// 注释里写 C# 示例（含访问修饰符）不触发 CSHARP_FUNCTION_DEF
			var codes = Codes("// reference: public void Setup() { ... }\nreturn 1;");
			StringAssert.DoesNotContain("CSHARP_FUNCTION_DEF", codes);
		}
	}
}
