using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>
	/// 未闭合字符串字面量的定向诊断（NU-99）。
	///
	/// 机制：词法器对缺闭合引号是容忍的（STRING 规则的 '"'? 可选），语法分析器看到的是
	/// 合法 token，此前只能报"后面的 token 不对"——而那往往是下一行的闭合引号或 EOF
	///（`Unexpected token: '";'`），行尾漏引号的形态甚至整段被静默接受。现在 AntlrDriver
	/// 在 token 流上判定：首个未闭合字符串 → 单条定向报错（位置=字面量起始），其后的
	/// 语法报错全部丢弃（引号配对已翻转，都是回声）。
	///
	/// 背景：NU-90 的报告者正是从"多行语句报 Unexpected token"反推出"UCMD 语句不支持
	/// 跨行续写"——实际失败的是字符串里的裸换行，语句跨行一直合法（见 corpus e78）。
	/// 与 C# 对齐：同一输入 CS1010（常量中有换行符），同样拒绝。
	/// </summary>
	[TestFixture]
	public class ExecutorUnterminatedStringTests
	{
		/// <summary>断言"恰好一条定向报错"并返回它。</summary>
		private static AntlrParseError OnlyError(string source)
		{
			var (program, errors) = AntlrDriver.Parse(source);
			Assert.IsNull(program);
			Assert.AreEqual(1, errors.Count,
				"只报一条——首个未闭合之后的报错都是引号配对翻转的回声: " + string.Join(" | ", errors));
			Assert.IsTrue(errors[0].UnterminatedString, "定向标记（调用方据此追加 llm_hint）");
			return errors[0];
		}

		private static void ParsesClean(string source)
		{
			var (program, errors) = AntlrDriver.Parse(source);
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		// ── 常规字符串：位置=起始引号，单条 ──

		[Test]
		public void RawLineBreakInsideString_InBlock_SingleErrorAtOpeningQuote()
		{
			// NU-90 原形（块内语句）。此前报 3 条：'";' ×2 + Expected ';' after '"'，全落在引号末尾，
			// 且点名的 token 是下一行的闭合引号
			var e = OnlyError("foreach (var x in items) {\n    info += \"a\" + \"\n\";\n}");

			Assert.AreEqual(2, e.Line, "起始引号所在行，不是下一行");
			Assert.AreEqual(19, e.Column, "起始引号所在列");
			StringAssert.StartsWith("Unterminated string literal", e.Message);
			StringAssert.Contains("cannot contain a line break", e.Message);
			StringAssert.DoesNotContain("Unexpected token", e.Message, "不再是通用语法报错");
			StringAssert.DoesNotContain("<EOF>", e.Message);
		}

		[Test]
		public void RawLineBreakInsideString_TopLevel_SingleErrorAtOpeningQuote()
		{
			// 顶层语句此前报在下一行行首（L2:1 Unexpected token: '";' (expected ',' or ';')）
			var e = OnlyError("var s = \"line one\n\";\nreturn s;");

			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(9, e.Column);
			StringAssert.StartsWith("Unterminated string literal", e.Message);
		}

		[Test]
		public void MissingClosingQuote_AtEof_ReportsAtQuoteNotAtEof()
		{
			// 此前报 L2:1 Unexpected token: '<EOF>'——文件只有 1 行
			var e = OnlyError("var bad = \"unterminated");

			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(11, e.Column);
			StringAssert.StartsWith("Unterminated string literal", e.Message);
		}

		[Test]
		public void EscapedQuoteAtLineEnd_IsNotAClosingQuote()
		{
			// "abc\" ← \" 是转义引号，字符串仍然没闭合
			var e = OnlyError("var s = \"abc\\");

			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(9, e.Column);
			StringAssert.StartsWith("Unterminated string literal", e.Message);
		}

		[Test]
		public void EarlierSyntaxError_IsSupersededByUnterminatedString()
		{
			// 未闭合字符串之后的引号配对不可信——即便前面另有真语法错误，也先只报字符串
			//（修完重跑会看到另一处），总好过把回声和真错误混在一起
			var e = OnlyError("var = 1;\nvar s = \"oops");

			Assert.AreEqual(2, e.Line);
			StringAssert.StartsWith("Unterminated string literal", e.Message);
		}

		// ── 逐字 / 插值字符串 ──

		[Test]
		public void UnterminatedVerbatimString_ReportsAtTheAtSign()
		{
			// @"..." 未闭合时整条词法规则不匹配：'@' 落成 UNKNOWN，其后的引号成为未闭合 STRING
			var e = OnlyError("var p = @\"C:\\Assets\nreturn p;");

			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(9, e.Column, "位置是 @，不是其后的引号");
			StringAssert.StartsWith("Unterminated verbatim string literal", e.Message);
		}

		[Test]
		public void UnterminatedInterpolatedString_ReportsAtTheDollarQuote()
		{
			// $" 没有 INTERP_END 配对（词法器停在 InterpMode 直到 EOF）；此前报 L3:1 Unexpected token: '<EOF>'
			var e = OnlyError("var u = $\"never closed\nreturn u;");

			Assert.AreEqual(1, e.Line);
			Assert.AreEqual(9, e.Column);
			StringAssert.StartsWith("Unterminated interpolated string literal", e.Message);
		}

		// ── 无误报：合法形态不受影响 ──

		[Test]
		public void VerbatimString_MaySpanLines()
		{
			ParsesClean("var v = @\"raw\ntext with \"\"quotes\"\" and a \\n that stays\";\nreturn v;");
		}

		[Test]
		public void InterpolatedString_MaySpanLines()
		{
			ParsesClean("var t = $\"start\nend {1 + 1} tail\";\nreturn t;");
		}

		[Test]
		public void NestedInterpolation_WithStringsInsideHoles_ParsesClean()
		{
			// 洞里的常规字符串照常闭合校验；嵌套 $" 各自有 INTERP_END
			ParsesClean("var names = new List<string> { \"a\", \"b\" };\n" +
				"var t = $\"{names[0]} and {$\"{names[1]}!\"}\";\n" +
				"return t;");
		}

		[Test]
		public void QuotesInCharLiteralsAndComments_DoNotTrip()
		{
			ParsesClean("var c = '\"'; // \"unterminated inside a comment\n" +
				"/* \" and inside a block comment */\n" +
				"var s = \"escaped \\\" quote\";\n" +
				"return c + s.Length;");
		}

		// ── 提示 ──

		[Test]
		public void Hint_StatesThatStatementsMaySpanLines()
		{
			// 文案必须带"语句可以跨行"——缺这句 agent 会从"多行语句报错"反推出续行不支持
			var hint = LlmHintChecker.UnterminatedStringHint();

			Assert.AreEqual("UNTERMINATED_STRING", hint.code);
			StringAssert.Contains("Statements themselves MAY span lines", hint.suggestion);
			StringAssert.Contains("@\"...\"", hint.suggestion, "多行文本的替代写法");
			StringAssert.Contains("\\n", hint.suggestion, "字符串内换行的写法");
		}
	}
}
