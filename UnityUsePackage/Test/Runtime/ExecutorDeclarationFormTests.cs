#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 声明形态扩展的运行时锁定：const/readonly 修饰词吸收（NU-107）与 for 循环变量的
	/// 通用类型声明（NU-113）。两者都只在语法/绑定层变化——吸收=丢弃修饰词（不引入编译期
	/// 常量/只读语义，与 public/static 批次同口径）；for 变量类型绑定走 TryBindToDeclaredType，
	/// for (long i = 0; ...) 产出真正的 Int64。short/byte 用例刻意避开 ++/复合赋值窄化路径
	/// （那是 NU-112 的既有语义，不是本票的关注面）。
	/// </summary>
	[TestFixture]
	public class ExecutorDeclarationFormTests
	{
		private readonly TestHelper _testHelper = new();

		// ── NU-107：const/readonly 在声明位被吸收 ──

		[Test]
		public void ConstModifier_Absorbed_VariableBehavesNormally()
		{
			// 吸收=按普通变量处理：可再赋值（与 C# const 的刻意差异，不引入常量语义）
			var result = _testHelper.ExecuteScript(
				"const int cols = 30, rows = 9;\nvar total = cols * rows;\ncols = cols + 1;\nreturn total + cols;");
			Assert.AreEqual(301, result); // 270 + 31
		}

		[Test]
		public void ReadonlyModifier_Absorbed_MultiTypedDeclarations()
		{
			var result = _testHelper.ExecuteScript(
				"readonly float scale = 0.5f;\nconst List<string> names = new List<string>();\n" +
				"names.Add(\"a\");\nreturn names.Count * scale;");
			Assert.AreEqual(0.5f, result);
		}

		[Test]
		public void Const_RemainsLegalIdentifier()
		{
			// 位置吸收不进关键字表：var const = 5 仍合法（public/private 批次同款口径）
			var result = _testHelper.ExecuteScript("var const = 5;\nreturn const + 1;");
			Assert.AreEqual(6, result);
		}

		// ── NU-113：for 循环变量的通用类型 ──

		[Test]
		public void ForLoop_LongVariable_HoldsRealInt64()
		{
			// 此前语法层就报 Unexpected token: 'i'（forVarDecl 只认 var/int/float）。
			// TryBindToDeclaredType 语义：int 常量在范围内可绑定到 long，持有真 Int64
			var result = _testHelper.ExecuteScript(
				"long total = 0;\nfor (long i = 0; i < 3; i++) { total = total + i; }\nreturn total;");
			Assert.AreEqual(3L, result);
			Assert.AreEqual(typeof(long), result!.GetType(), "必须是真正的 Int64（绑定转换），不是隐藏的 Int32");
		}

		[Test]
		public void ForLoop_EdgeNumericTypes_HoldTrueRuntimeTypes()
		{
			// short/byte：声明+初始化后装进 List<object> 取回（不经声明位绑定/窄化路径，
			// var 持有者会按 C# 语义把值洗成 Int32）。double 可安全迭代（double+double 无窄化）
			var box = _testHelper.ExecuteScript(
				"var box = new List<object>();\nfor (short s = 7; true; ) { box.Add(s); break; }\nreturn box[0];");
			Assert.AreEqual(typeof(short), box!.GetType());
			Assert.AreEqual(7, box);

			box = _testHelper.ExecuteScript(
				"var box = new List<object>();\nfor (byte b = 9; true; ) { box.Add(b); break; }\nreturn box[0];");
			Assert.AreEqual(typeof(byte), box!.GetType());
			Assert.AreEqual(9, box);

			var last = _testHelper.ExecuteScript(
				"double last = -1.0;\nfor (double d = 0.0; d < 1.0; d = d + 0.5) { last = d; }\nreturn last;");
			Assert.AreEqual(typeof(double), last!.GetType());
			Assert.AreEqual(0.5, last);
		}

		[Test]
		public void ForLoop_DottedAndGenericTypes_Accepted()
		{
			// 点分类型 + null 初值；泛型集合声明——均为 NU-113 前不可解析的 for 头形态
			Assert.AreEqual(1, _testHelper.ExecuteScript(
				"var seen = 0;\nfor (UnityEngine.GameObject go = null; seen < 1; seen = seen + 1) { }\nreturn seen;"));
			Assert.AreEqual(1, _testHelper.ExecuteScript(
				"var count = 0;\nfor (List<int> xs = new List<int>(); count < 1; count = count + 1) { }\nreturn count;"));
		}

		[Test]
		public void ForLoop_UnresolvableType_RuntimeTypeNotFound()
		{
			// 不可解析类型：解析通过（语法面已放开），运行期按既有 type-not-found 报错并指路
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("for (NoSuch.TypeAnywhere i = 0; i < 3; i++) { }\nreturn 1;"));
			StringAssert.Contains("NoSuch.TypeAnywhere", ex!.Message);
		}

		[Test]
		public void ForLoop_ExpressionInitRouting_Unchanged()
		{
			// 赋值 init / 空 init / 带 && 的条件原样路由（谓词换 IsForVarDeclAhead 后的回归锁）
			Assert.AreEqual(3, _testHelper.ExecuteScript(
				"var n = 0;\nfor (n = 1; n < 3; n++) { }\nreturn n;"));
			Assert.AreEqual(2, _testHelper.ExecuteScript(
				"var n = 0;\nfor (var m = 0; n < 2 && n >= 0; n++) { n = n + 1; }\nreturn n;"));
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"var ok = false;\nfor (;;) { ok = true; break; }\nreturn ok;"));
		}
	}
}
