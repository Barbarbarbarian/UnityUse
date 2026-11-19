using NUnit.Framework;

namespace UnityUse.Test {
	/// <summary>
	/// 2026-11-19 语法批次（run3f/g/h 反馈的低垂果实）执行层验证：
	/// - verbatim 字符串 @"..."（DEF-8）：无转义、""→"、跨行保留——Windows 路径免双反斜杠
	/// - 函数数组参数（DEF-11）：int[] xs 参数声明可解析、函数可调用
	/// corpus 已锁解析层（grammar-2026-11/），这里锁执行层的值与调用语义。
	/// </summary>
	[TestFixture]
	public class Grammar2026NovemberTests {
		private readonly TestHelper _testHelper = new();

		[Test]
		public void VerbatimString_WindowsPath_NoEscapeProcessing() {
			// @"C:\Assets\M.mat" —— 单反斜杠原样保留（普通字符串须双写）
			Assert.AreEqual("C:\\Assets\\M.mat",
				_testHelper.ExecuteScript("var p = @\"C:\\Assets\\M.mat\"; return p;"));
		}

		[Test]
		public void VerbatimString_EmbeddedQuotes_DoubleToSingle() {
			Assert.AreEqual("say \"hi\" now",
				_testHelper.ExecuteScript("return @\"say \"\"hi\"\" now\";"));
		}

		[Test]
		public void VerbatimString_BackslashNotEscape() {
			// @"a\nb" 是字面 a\nb（4 字符），不是换行——与 C# 语义一致
			Assert.AreEqual("a\\nb",
				_testHelper.ExecuteScript("return @\"a\\nb\";"));
		}

		[Test]
		public void PlainString_Unaffected() {
			Assert.AreEqual("C:\\Assets\\M.mat",
				_testHelper.ExecuteScript("return \"C:\\\\Assets\\\\M.mat\";"));
			Assert.AreEqual("line\n", _testHelper.ExecuteScript("return \"line\\n\";"));
		}

		[Test]
		public void FunctionArrayParameter_DeclaresAndCalls() {
			Assert.AreEqual(6, _testHelper.ExecuteScript(
				"int Sum(int[] xs) { var s = 0; foreach (var x in xs) { s = s + x; } return s; }\n" +
				"return Sum(new int[]{1, 2, 3});"));
		}

		[Test]
		public void FunctionArrayParameter_GenericArray() {
			Assert.AreEqual(2, _testHelper.ExecuteScript(
				"int Count(List<string>[] rows) { return rows.Length; }\n" +
				"var r = new List<string>[2];\n" +
				"return Count(r);"));
		}
	}
}
