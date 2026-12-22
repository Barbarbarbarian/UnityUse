using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>
	/// 多字符 char 字面量的定向诊断（NU-109，NU-99 同款手法）。
	///
	/// 机制：'ab' 不匹配 CHAR 规则（char 只装得下一个字符），开引号落成 UNKNOWN '\''，
	/// 中间内容按普通 token 词法，语法层只能报裸 "Unexpected token: '"'"。AntlrDriver
	/// 在 token 流上判定（同行 UNKNOWN '\'' … ≥2 字符 … UNKNOWN '\''）→ 单条定向报错
	/// + MULTI_CHAR_LITERAL llm_hint。C# 同样拒绝（CS1012）——这是诊断问题不是接受面问题。
	/// 高频现场：PPtr&lt;T&gt; 类泛型字段名要写 "&lt;$"（字符串），不是多字符 char。
	/// </summary>
	[TestFixture]
	public class ExecutorMultiCharLiteralTests
	{
		private static AntlrParseError OnlyError(string source)
		{
			var (program, errors) = AntlrDriver.Parse(source);
			Assert.IsNull(program);
			Assert.AreEqual(1, errors.Count,
				"只报一条定向错误，不带动词法碎片引起的语法级联: " + string.Join(" | ", errors));
			Assert.IsTrue(errors[0].MultiCharLiteral, "定向标记（调用方据此追加 llm_hint）");
			return errors[0];
		}

		private static void ParsesClean(string source)
		{
			var (program, errors) = AntlrDriver.Parse(source);
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		[Test]
		public void MultiChar_AnglePair_SingleTargetedErrorAtOpeningQuote()
		{
			// NU-109 原形（run3i S4）：PPtr 字段名 '<$'。此前报裸 Unexpected token: '''
			var e = OnlyError("var c = '<$';");
			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(9, e.Column, "开引号所在列（不是闭引号也不是下一 token）");
			StringAssert.StartsWith("Character literal '<$' has 2 characters", e.Message);
			StringAssert.Contains("use a string literal", e.Message);
			StringAssert.DoesNotContain("Unexpected token", e.Message);
		}

		[Test]
		public void MultiChar_PlainLetters_SameDiagnosis()
		{
			var e = OnlyError("var d = 'ab';\nreturn d;");
			Assert.AreEqual(1, e.Line);
			StringAssert.StartsWith("Character literal 'ab' has 2 characters", e.Message);
		}

		[Test]
		public void SingleChar_AndEscapeForms_StillParse()
		{
			ParsesClean("var c = 'x';\nreturn c;");
			ParsesClean("var nl = '\\n';\nreturn nl;");
			ParsesClean("var q = '\\'';\nreturn q;");
			ParsesClean("var deg = '\\u00B0';\nreturn deg;");
		}

		[Test]
		public void ApostropheInsideStringLiteral_Unaffected()
		{
			// 字符串里的 ' 在 STRING token 内部，不构成 UNKNOWN '\'' 配对形态
			ParsesClean("var s = \"it's fine\";\nreturn s;");
			ParsesClean("log(\"a'b\");\nreturn 1;");
		}

		[Test]
		public void EmptyCharLiteral_KeepsExistingErrorPath()
		{
			// ''（0 字符）不属本诊断（C# 的 CS1056 另有文案），只保证不误报多字符
			var (program, errors) = AntlrDriver.Parse("var c = '';");
			Assert.IsNull(program);
			Assert.IsFalse(errors.Count > 0 && errors[0].MultiCharLiteral, "空字面量不得报成多字符");
		}
	}
}
