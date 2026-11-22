using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// Unicode/转义解码测试（2026-10 起）。
	///
	/// 字符串/插值：解码在 AntlrAstBuilder.UnescapeStringToken / UnescapeInterpText
	/// （运行时层——词法 token 文本保留原始反斜杠），共享统一的 TryDecodeEscape；
	/// char 字面量：词法层扩展（UcmdLexer.g4 CHAR 规则）+ ParseCharLiteral（同走
	/// TryDecodeEscape）。三处解码点共享同一助手，行为一致由本文件的分路用例 +
	/// 末尾的双执行器一致性断言共同锁定。\U 不进 char 字面量（代理对塞不进单个
	/// char，C# 同样拒绝）；\x 在 char 里也进不了词法（'\\' . 吃掉 \x 后闭合引号
	/// 对不上，仍是词法错误，与 \U-in-char 同类）。
	///
	/// 宽松行为约定（未知/无效转义不报错，与本文件锁定）：
	/// - 普通字符串：吞反斜杠、余下原样（"\u12G4" → "u12G4"、"C:\Users\Public" 直接可用）
	/// - 插值字符串：与普通字符串同一映射（2026-10 对齐），另解码 }} → }；
	///   孤立 } 保持字面量（宽松扩展，C# 报错而 UCMD 接受）
	/// - char 字面量：'\u'（无十六进制位）仍走宽松回落得 'u'——既有行为不变
	/// </summary>
	[TestFixture]
	public class ExecutorUnicodeEscapeTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		// ── 普通字符串：\uXXXX（BMP）──

		[Test]
		public void String_U4_Bmp_Decodes()
		{
			// 反馈实测案例：度数符号/上标加号/约等号（此前输出 "45u00B0" 反斜杠被吞）
			var result = _testHelper.ExecuteScript("return \"45\\u00B0, H\\u207A, \\u2248 2.67\";");
			Assert.AreEqual("45\u00B0, H\u207A, \u2248 2.67", result);
		}

		[Test]
		public void String_U4_MixedCaseHex_Decodes()
		{
			// 十六进制大小写混用等价
			var result = _testHelper.ExecuteScript("return \"\\u00b0\\u00B0\";");
			Assert.AreEqual("\u00b0\u00B0", result);
		}

		[Test]
		public void String_U4_SurrogateCodeUnit_ProducesLoneSurrogate()
		{
			// C# 语义：\u 永远产出单个 UTF-16 码元，代理区码位得到孤立代理项（不报错）
			var result = _testHelper.ExecuteScript("return \"\\uD800\";");
			Assert.AreEqual("\uD800", result);
			Assert.AreEqual(1, ((string)result).Length);
		}

		// ── 普通字符串：\UXXXXXXXX（含 BMP 外）──

		[Test]
		public void String_U8_SupplementaryPlane_DecodesSurrogatePair()
		{
			var result = _testHelper.ExecuteScript("return \"\\U0001F600\";");
			Assert.AreEqual("\U0001F600", result);
			Assert.AreEqual(2, ((string)result).Length); // 代理对
		}

		[Test]
		public void String_U8_Bmp_Form_Decodes()
		{
			// \U 八位形式写 BMP 内码位，与 \u 四位等价
			var result = _testHelper.ExecuteScript("return \"\\U00002248\";");
			Assert.AreEqual("\u2248", result);
		}

		// ── 无效输入：维持宽松（不引入新报错路径）──

		[Test]
		public void String_InvalidHex_LenientFallback()
		{
			// 非十六进制 → 吞反斜杠、余下原样（既有未知转义行为）
			var result = _testHelper.ExecuteScript("return \"\\u12G4\";");
			Assert.AreEqual("u12G4", result);
		}

		[Test]
		public void String_TruncatedU_LenientFallback()
		{
			// 位数不足（后跟引号截断）→ 宽松回退
			var result = _testHelper.ExecuteScript("return \"\\u22\";");
			Assert.AreEqual("u22", result);
		}

		[Test]
		public void String_U8OutOfRangeOrSurrogate_LenientFallback()
		{
			// \U 超出 Unicode 标量范围 / 落在代理区 → 宽松回退（C# 编译期报错，UCMD 宽松对齐既有策略）
			Assert.AreEqual("U00110000", _testHelper.ExecuteScript("return \"\\U00110000\";"));
			Assert.AreEqual("U0000D800", _testHelper.ExecuteScript("return \"\\U0000D800\";"));
		}

		[Test]
		public void String_EscapedBackslash_ThenPlainU_NotUnicodeEscape()
		{
			// "\\u00B0"：先消费 \\ 得字面反斜杠，随后的 u00B0 是普通文本——顺序保证不误吞
			var result = _testHelper.ExecuteScript("return \"\\\\u00B0\";");
			Assert.AreEqual("\\u00B0", result);
			Assert.AreEqual(6, ((string)result).Length);
		}

		[Test]
		public void String_UnknownEscape_LenientBehaviorUnchanged()
		{
			// 既有宽松行为回归锁定：未知转义吞反斜杠（\q → q）
			Assert.AreEqual("q", _testHelper.ExecuteScript("return \"\\q\";"));
		}

		// ── 插值字符串：与普通字符串对齐 ──

		[Test]
		public void Interp_U4_Decodes()
		{
			var result = _testHelper.ExecuteScript("var d = 2.67; return $\"\\u2248 {d}\";");
			Assert.AreEqual("\u2248 2.67", result);
		}

		[Test]
		public void Interp_U8_Decodes_WithHole()
		{
			var result = _testHelper.ExecuteScript("return $\"\\U0001F600 {1 + 1}\";");
			Assert.AreEqual("\U0001F600 2", result);
		}

		[Test]
		public void Interp_EscapedQuote_StillWorks()
		{
			// 插值字符串既有 \" 解码回归（本批次未动该路径）
			var result = _testHelper.ExecuteScript("return $\"say \\\"hi\\\"\";");
			Assert.AreEqual("say \"hi\"", result);
		}

		[Test]
		public void Interp_Escapes_AlignedWithPlainStrings()
		{
			// 2026-10 对齐闭合：插值文本与普通字符串同一转义映射（此前 \n/\t 等连反斜杠
			// 原样保留为两字符——$"\n" 高频出现于日志插值，字面输出属高频踩坑）
			Assert.AreEqual("a\tb", _testHelper.ExecuteScript("return $\"a\\tb\";"));
			Assert.AreEqual("line1\nline2", _testHelper.ExecuteScript("return $\"line1\\nline2\";"));
			Assert.AreEqual("a\\b", _testHelper.ExecuteScript("return $\"a\\\\b\";"));
			Assert.AreEqual("a\rb", _testHelper.ExecuteScript("return $\"a\\rb\";"));
		}

		// ── char 字面量：\uXXXX（词法层扩展 + ParseCharLiteral 解码）──

		[Test]
		public void Char_U4_Decodes()
		{
			var result = _testHelper.ExecuteScript("return '\\u00B0';");
			Assert.AreEqual('\u00B0', result);
		}

		[Test]
		public void Char_U4_SurrogateCodeUnit_ProducesLoneSurrogate()
		{
			// C# 语义：\u 产出单个 UTF-16 码元，代理区码位得到孤立代理项
			var result = _testHelper.ExecuteScript("return '\\uD800';");
			Assert.AreEqual((char)0xD800, result);
		}

		[Test]
		public void Char_LenientBackslashU_StillYieldsU()
		{
			// '\u'（无十六进制位）：词法走旧的 '\\' . 备选，ParseCharLiteral 旧映射得 'u'——既有行为
			var result = _testHelper.ExecuteScript("return '\\u';");
			Assert.AreEqual('u', result);
		}

		[Test]
		public void Char_ExistingEscapes_Unchanged()
		{
			Assert.AreEqual('\n', _testHelper.ExecuteScript("return '\\n';"));
			Assert.AreEqual('\\', _testHelper.ExecuteScript("return '\\\\';"));
			Assert.AreEqual('°', _testHelper.ExecuteScript("return '°';"));
		}

		// ── C# 简单转义补齐（\a \b \f \v \0 \'）：普通串 / 插值 / char 三路 ──

		[Test]
		public void String_SimpleEscapes_Decode()
		{
			Assert.AreEqual("\a", _testHelper.ExecuteScript("return \"\\a\";"));
			Assert.AreEqual("\b", _testHelper.ExecuteScript("return \"\\b\";"));
			Assert.AreEqual("\f", _testHelper.ExecuteScript("return \"\\f\";"));
			Assert.AreEqual("\v", _testHelper.ExecuteScript("return \"\\v\";"));
			Assert.AreEqual("\0", _testHelper.ExecuteScript("return \"\\0\";"));
			Assert.AreEqual("'", _testHelper.ExecuteScript("return \"\\'\";"));
		}

		[Test]
		public void Interp_SimpleEscapes_Decode()
		{
			Assert.AreEqual("a\ab", _testHelper.ExecuteScript("return $\"a\\ab\";"));
			Assert.AreEqual("a\vb", _testHelper.ExecuteScript("return $\"a\\vb\";"));
			Assert.AreEqual("a\0b", _testHelper.ExecuteScript("return $\"a\\0b\";"));
		}

		[Test]
		public void Char_SimpleEscapes_Decode()
		{
			Assert.AreEqual('\a', _testHelper.ExecuteScript("return '\\a';"));
			Assert.AreEqual('\b', _testHelper.ExecuteScript("return '\\b';"));
			Assert.AreEqual('\f', _testHelper.ExecuteScript("return '\\f';"));
			Assert.AreEqual('\v', _testHelper.ExecuteScript("return '\\v';"));
			Assert.AreEqual('\0', _testHelper.ExecuteScript("return '\\0';"));
			Assert.AreEqual('\'', _testHelper.ExecuteScript("return '\\'';"));
		}

		// ── \x 变长转义（C# 语义：后跟 1-4 位十六进制、贪婪取最多 4 位 → 单个 char）──

		[Test]
		public void String_XEscape_Decodes()
		{
			Assert.AreEqual("\x1B", _testHelper.ExecuteScript("return \"\\x1B\";"));
			Assert.AreEqual("A", _testHelper.ExecuteScript("return \"\\x41\";"));
		}

		[Test]
		public void String_XEscape_GreedyUpToFourHexDigits()
		{
			// 贪婪取最多 4 位：1-4 位全吃、第 5 位（B）留在字面文本；后续非十六进制同理截断
			Assert.AreEqual("A\u1234B", _testHelper.ExecuteScript("return \"A\\x1234B\";"));
			Assert.AreEqual("\u12345", _testHelper.ExecuteScript("return \"\\x12345\";"));
		}

		[Test]
		public void String_XEscape_NoHexDigit_LenientFallback()
		{
			// \x 后没有十六进制位 → 非有效转义，落回宽松路径吞反斜杠（既有未知转义行为）
			Assert.AreEqual("xG", _testHelper.ExecuteScript("return \"\\xG\";"));
			Assert.AreEqual("x", _testHelper.ExecuteScript("return \"\\x\";"));
		}

		[Test]
		public void Interp_XEscape_Decodes()
		{
			Assert.AreEqual("a\x1Bz", _testHelper.ExecuteScript("return $\"a\\x1Bz\";"));
		}

		// ── 插值 }} 转义（C# 对齐；{{ 是词法层独立 token，}} 落在 INTERP_TEXT 内解码）──

		[Test]
		public void Interp_DoubleCloseBrace_AfterHole_DecodesToOne()
		{
			// 洞后紧跟 }}（ANTLR 最大 munch 保证 }} 落在同一 INTERP_TEXT token 内）；
			// 与 C# 同形同义：{ + 洞 + }
			var result = _testHelper.ExecuteScript("var x = \"v\"; return $\"{{{x}}}\";");
			Assert.AreEqual("{v}", result);
		}

		[Test]
		public void Interp_OddCloseBraces_PairThenLoneLiteral()
		{
			// 奇数个 }：}} 解出一个 }，剩余孤立 } 保持字面量
			//（$"{x}}}}" 洞收走第一个 }，尾部 }}} = 对转义 + 孤立字面量）
			var result = _testHelper.ExecuteScript("var x = \"v\"; return $\"{x}}}}\";");
			Assert.AreEqual("v}}", result);
		}

		[Test]
		public void Interp_DoubleCloseBrace_NoHole_DecodesToOne()
		{
			Assert.AreEqual("}", _testHelper.ExecuteScript("return $\"}}\";"));
		}

		[Test]
		public void Interp_LoneCloseBrace_StaysLiteral()
		{
			// 孤立 } 保持字面量（宽松扩展：C# 报错，UCMD 接受——只增不偏）
			Assert.AreEqual("a}b", _testHelper.ExecuteScript("return $\"a}b\";"));
			Assert.AreEqual("a\n}b", _testHelper.ExecuteScript("return $\"a\\n}b\";"));
		}

		// ── 回归：宽松行为保持不变 ──

		[Test]
		public void String_WindowsPath_LenientBehaviorUnchanged()
		{
			// "C:\Users\Public" 直接可用不报错——刻意的 LLM 友好设计（C# 反而报 CS1009）；
			// 宽松语义是吞反斜杠留字母（\U → U、\P → P），本断言锁定输出与改动前逐字符一致
			Assert.AreEqual("C:UsersPublic", _testHelper.ExecuteScript("return \"C:\\Users\\Public\";"));
		}

		// ── Executor 与 SteppableExecutor 一致性（共享 AST，防漂移断言）──

		[Test]
		public void UnicodeEscapes_ExecutorAndSteppable_ProduceIdenticalResults()
		{
			var corpus = new[]
			{
				"return \"45\\u00B0, \\u2248 2.67\";",
				"return \"\\U0001F600\\u00b0\";",
				"return '\\u00B0';",
				"return \"\\u12G4\\u22\";",
				"return $\"\\u2248 {1 + 2} \\U0001F600\";",
				"log(\"\\u00B0\"); return 1;",
				"return \"a\\x41z\\v\";",
				"return '\\a';",
				"var x = \"v\"; return $\"{{{x}}}\";",
			};

			foreach (var script in corpus)
			{
				var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(script);
				Assert.AreEqual(0, errors.Count, $"语料应可解析: {errors.FirstOrDefault()}");

				var executor = new Executor();
				var viaExecutor = executor.Execute(program!);

				var steppable = new SteppableExecutor();
				Assert.IsTrue(steppable.Initialize(script), "Steppable Initialize 失败");
				steppable.RunToCompletion();
				var viaSteppableValue = steppable.Context.Result.return_value;

				Assert.IsTrue(viaExecutor.success, $"Executor 失败: {viaExecutor.error?.message}");
				Assert.AreEqual(viaExecutor.result?.return_value, viaSteppableValue,
					$"两执行器结果分叉: {script}");
				Assert.AreEqual(viaExecutor.result?.output?.Count ?? 0,
					steppable.Context.Result.output?.Count ?? 0, $"输出行数分叉: {script}");
			}
		}
	}
}
