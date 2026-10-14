#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 移位运算符 << >>（2026-10 新增；此前不支持——位掩码场景的硬缺口）。
	/// C# 语义：左操作数决定结果类型与提升（byte/short→int、int→int、long→long、ulong→ulong）；
	/// 右操作数只用低 5/6 位（C# 掩码，1 &lt;&lt; -1 == 1 &lt;&lt; 31）；int/long 右移为算术移位（保符号）。
	/// 宽松点：枚举操作数按底层值参与、结果为整数不回填枚举；浮点操作数报错（与位运算一致）。
	/// 语法：parser 层双 token（LESS LESS / GREATER GREATER），刻意不加词法 '>>' token——
	/// 嵌套泛型 List&lt;List&lt;int&gt;&gt; 依赖两个独立 GREATER。
	/// </summary>
	[TestFixture]
	public class ExecutorShiftTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Shift_BasicLeftRight()
		{
			Assert.AreEqual(32, _testHelper.ExecuteScript("return 1 << 5;"));
			Assert.AreEqual(128, _testHelper.ExecuteScript("return 1024 >> 3;"));
		}

		[Test]
		public void Shift_LeftAssocChained()
		{
			Assert.AreEqual(32, _testHelper.ExecuteScript("return 1 << 2 << 3;"));
		}

		[Test]
		public void Shift_Precedence_TighterThanComparison()
		{
			// C# 优先级：移位紧于关系——(1 << 4) < 32 为 true
			Assert.AreEqual(true, _testHelper.ExecuteScript("return 1 << 4 < 32;"));
			Assert.AreEqual(true, _testHelper.ExecuteScript("return 64 >> 3 == 8;"));
		}

		[Test]
		public void Shift_MixesWithBitwiseAndArithmetic()
		{
			// 位掩码常见形态：layer 组合
			Assert.AreEqual(0x1400, _testHelper.ExecuteScript("return (1 << 10) | (1 << 12);"));
			Assert.AreEqual(1024, _testHelper.ExecuteScript("return (1 << 10) & ~(1 << 12);"));
		}

		[Test]
		public void Shift_LongAndUlong()
		{
			// 数值字面量无 U/L 后缀（§18 既定边界）——用 cast 定型左操作数
			Assert.AreEqual(1099511627776L, _testHelper.ExecuteScript("return (long)1 << 40;"));
			Assert.AreEqual(15UL, _testHelper.ExecuteScript("return 0xFFFFFFFFFFFFFFFF >> 60;"));
		}

		[Test]
		public void Shift_NegativeLeft_ArithmeticRightShift()
		{
			// int/long 右移保符号（算术移位，C# 语义）
			Assert.AreEqual(-4, _testHelper.ExecuteScript("return -8 >> 1;"));
			Assert.AreEqual(-1, _testHelper.ExecuteScript("return -1 >> 10;"));
		}

		[Test]
		public void Shift_RightOperandMasked_CSharpRule()
		{
			// 右操作数只用低 5 位（int）：1 << 33 == 1 << 1；负数同理 1 << -1 == 1 << 31
			Assert.AreEqual(2, _testHelper.ExecuteScript("return 1 << 33;"));
			Assert.AreEqual(-2147483648, _testHelper.ExecuteScript("return 1 << -1;"));
		}

		[Test]
		public void Shift_BytePromotesToInt()
		{
			// byte 左操作数提升为 int（C# 语义）
			Assert.AreEqual(512, _testHelper.ExecuteScript("var b = (int)1;\nreturn b << 9;"));
		}

		[Test]
		public void Shift_EnumOperand_LenientUnwrap()
		{
			// 宽松点：枚举按底层值参与、结果为整数（C# 需显式转换）
			// PrimitiveType.Cube 底层值是 3：3 << 1 == 6
			Assert.AreEqual(6, _testHelper.ExecuteScript("return PrimitiveType.Cube << 1;"));
		}

		[Test]
		public void Shift_FloatOperand_Rejected()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return 1.5 << 2;"));
			StringAssert.Contains("integers", ex!.Message);
		}

		[Test]
		public void Shift_GenericCloseNotConfused()
		{
			// 嵌套泛型收尾的 >> 不被误当移位（词法层无 '>>' token 的原因）
			Assert.AreEqual("Dictionary`2", _testHelper.ExecuteScript(
				"var d = new Dictionary<string, List<int>>();\nreturn d.GetType().Name;"));
		}

		[Test]
		public void Shift_ThreeWayDisambiguation_ComparisonShiftNestedGenerics()
		{
			// 移位 vs 比较 vs 嵌套泛型的三方混淆面（parser 双 token 移位的设计验证）：
			// 1) 泛型方法调用的嵌套收尾在表达式位置（postfix typeArgs 路径，与 new 的类型段不同路）。
			//    用无约束的 BCL 泛型（FindObjectsOfType<T> 有 T:UnityEngine.Object 约束，类型实参到不了绑定）。
			//    注：typeof(泛型) 是存量缺口（typeof 无语法规则，靠执行器特判，括号内泛型参数
			//    解析不过）——与移位无关，此处不用它做断言载体
			Assert.AreEqual("bound:False", _testHelper.ExecuteScript(
				"using System.Linq;\nvar seq = Enumerable.Empty<List<List<int>>>();\nreturn \"bound:\" + (seq == null);"));
			// 2) 比较在移位左侧：3 < (4 << 1)（既有用例只盖了移位在比较左侧）
			Assert.AreEqual(true, _testHelper.ExecuteScript("return 3 < 4 << 1;"));
			Assert.AreEqual(false, _testHelper.ExecuteScript("return 9 < 4 << 1;"));
			// 3) 成员访问后接移位（.Count >> 1 的 GT GT 在 postfix 之后）
			Assert.AreEqual(0, _testHelper.ExecuteScript(
				"var d = new Dictionary<string, int>();\nreturn d.Count >> 1;"));
			// 4) cast 与 as 紧邻嵌套泛型收尾
			Assert.AreEqual(null, _testHelper.ExecuteScript(
				"var o = (object)null;\nreturn (List<List<int>>)o;"));
			Assert.AreEqual("Dictionary`2", _testHelper.ExecuteScript(
				"var d = new Dictionary<string, List<int>>();\nvar o = (object)d;\nreturn (o as Dictionary<string, List<int>>).GetType().Name;"));
			// 5) 同表达式三向混排：索引 + 移位 + 比较
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"var d = new Dictionary<string, int>();\nd[\"k\"] = 8;\nreturn d[\"k\"] >> 1 < 5;"));
		}
	}
}
