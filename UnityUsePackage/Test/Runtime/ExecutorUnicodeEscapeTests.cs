using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// Unicode 转义（\uXXXX / \UXXXXXXXX）解码测试（2026-10）。
	///
	/// 字符串/插值：解码在 AntlrAstBuilder.UnescapeStringToken / UnescapeInterpText
	/// （运行时层——词法 token 文本保留原始反斜杠）。char 字面量 '\u00B0'：词法层扩展
	/// （UcmdLexer.g4 CHAR 规则 2026-10 新增 '\\u' + 4 hex 备选）+ ParseCharLiteral 解码；
	/// \U 不进 char 字面量（代理对塞不进单个 char，C# 同样拒绝）。Executor 与
	/// SteppableExecutor 共享同一 AST，一致性由本文件末尾的双跑断言锁定。
	///
	/// 宽松行为约定（未知/无效转义不报错，与本文件锁定）：
	/// - 普通字符串：吞反斜杠、余下原样（"\u12G4" → "u12G4"）——既有行为不变
	/// - 插值字符串：除 \" 与 \u/\U 外连反斜杠原样保留（$"a\tb" → "a\tb"）——既有行为不变
	/// - char 字面量：'\u'（无十六进制位）仍走旧映射得 'u'——既有行为不变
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
