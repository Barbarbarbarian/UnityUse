using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 脚本值的类型绑定：带类型的声明、赋值、foreach 元素、数组元素按 C# 的隐式转换规则绑定，
	/// 兼容即转换。C# 基线全部经 csc（.NET 10）逐条编译核实（NU-106 / NU-112）。
	/// </summary>
	[TestFixture]
	public class ExecutorNumericBindingTests {
		private readonly TestHelper _testHelper = new TestHelper();

		// ── 宽化不再只校验：声明 float f = 1 之后 f 必须真的是 Single（NU-112）──

		[Test]
		public void Declaration_Widening_IsMaterialized_Float() {
			// 此前 f 里存的是 Int32：f / 2 整除得 0（C# 0.5）
			var result = _testHelper.ExecuteScript("float f = 1;\nreturn f.GetType().Name + \":\" + (f / 2);");
			Assert.AreEqual("Single:0.5", result);
		}

		[Test]
		public void Declaration_Widening_IsMaterialized_Double() {
			var result = _testHelper.ExecuteScript("double d = 1;\nreturn d.GetType().Name + \":\" + (d / 2);");
			Assert.AreEqual("Double:0.5", result);
		}

		[Test]
		public void Declaration_Widening_IsMaterialized_Long_NoIntOverflow() {
			// 此前 l 是 Int32：l + 1 回绕成 -2147483648
			var result = _testHelper.ExecuteScript("long l = 2147483647;\nreturn (l + 1) + \" \" + l.GetType().Name;");
			Assert.AreEqual("2147483648 Int64", result);
		}

		[Test]
		public void Declaration_Widening_FromIntReturningFunction() {
			var result = _testHelper.ExecuteScript(
				"function I() { return 3; }\nfloat f = I();\nreturn f.GetType().Name + \":\" + (f / 2);");
			Assert.AreEqual("Single:1.5", result);
		}

		[Test]
		public void Declaration_Widening_FullImplicitTable() {
			// C# 的隐式数值转换表：byte→int、short→long、char→int、uint→long 此前都被拒
			var result = _testHelper.ExecuteScript(
				"byte b = 2; int i = b; short s = 3; long l = s; char c = 'a'; int code = c; uint u = 1; long l2 = u;\n" +
				"return i + \"/\" + l + \"/\" + code + \"/\" + l2 + \"/\" + i.GetType().Name + \"/\" + l.GetType().Name;");
			Assert.AreEqual("2/3/97/1/Int32/Int64", result);
		}

		[Test]
		public void Assignment_Widening_IsMaterialized() {
			Assert.AreEqual("Single:0.5", _testHelper.ExecuteScript(
				"float f = 1.5f;\nf = 1;\nreturn f.GetType().Name + \":\" + (f / 2);"));
			Assert.AreEqual("1.5", _testHelper.ExecuteScript("double d = 0.5;\nd = 3;\nreturn (d / 2) + \"\";"));
		}

		[Test]
		public void CompoundAssignment_Increment_KeepDeclaredType() {
			Assert.AreEqual("Single:2", _testHelper.ExecuteScript("float f = 1;\nf++;\nreturn f.GetType().Name + \":\" + f;"));
			Assert.AreEqual("Single:4", _testHelper.ExecuteScript("float f = 1;\nf += 1;\nreturn f.GetType().Name + \":\" + (f + f);"));
		}

		[Test]
		public void CompoundAssignment_TruncatesLikeCSharp() {
			// C# 的复合赋值只在右操作数能隐式转换到左边类型时才把结果转回：byte b = 255; b += 1 得 0
			Assert.AreEqual((byte)0, _testHelper.ExecuteScript("byte b = 255;\nb += 1;\nreturn b;"));
			Assert.AreEqual(2f, _testHelper.ExecuteScript("float f = 1;\nf += 1;\nreturn f;"));
			Assert.AreEqual(2.6, _testHelper.ExecuteScript("double d = 1;\nd += 1.6;\nreturn d;"));

			// int i = 1; i += 1.6 在 C# 报 CS0266（右操作数 double 不能隐式转 int）——不是"一律转回"
			var rejected = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("int i = 1;\ni += 1.6;\nreturn i;"));
			StringAssert.Contains("'Double' to 'Int32'", rejected!.Message);
			StringAssert.Contains("CS0266", rejected.Message);
		}

		[Test]
		public void ForLoop_FloatVariable_IsSingle() {
			var result = _testHelper.ExecuteScript(
				"var t = \"\";\nfor (float i = 0; i < 1; i++) { t = i.GetType().Name; }\nreturn t;");
			Assert.AreEqual("Single", result);
		}

		[Test]
		public void ForEach_TypedNumeric_IsMaterialized() {
			var result = _testHelper.ExecuteScript(
				"var r = \"\";\nforeach (float x in new int[] { 1, 3 }) { r = r + (x / 2) + \" \"; }\nreturn r;");
			Assert.AreEqual("0.5 1.5 ", result);
		}

		[Test]
		public void FloatVariable_AsIndex_NowRejected_LikeCSharp() {
			// 行为变更的刻意面：此前 float f = 1 的 f 其实是 Int32，a[f] 碰巧能用；C# 不允许 float 下标
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("float f = 1;\nvar a = new int[3];\nreturn a[f];"));
			StringAssert.Contains("must be an int", ex!.Message);
		}

		// ── 常量表达式隐式转换：范围内的 int 常量可绑定到窄整型（NU-106）──

		[Test]
		public void Declaration_IntegralConstant_BindsToNarrowTypes() {
			var result = _testHelper.ExecuteScript(
				"byte b = 2; short s = 2; sbyte a = 1; ushort c = 2; uint d = 3; ulong e = 4;\n" +
				"return b.GetType().Name + b + \" \" + s.GetType().Name + s + \" \" + a.GetType().Name + a + \" \" + " +
				"c.GetType().Name + c + \" \" + d.GetType().Name + d + \" \" + e.GetType().Name + e;");
			Assert.AreEqual("Byte2 Int162 SByte1 UInt162 UInt323 UInt644", result);
		}

		[Test]
		public void Declaration_ConstantExpression_Folds() {
			Assert.AreEqual((byte)5, _testHelper.ExecuteScript("byte b = 2 + 3;\nreturn b;"));
			Assert.AreEqual((short)-3, _testHelper.ExecuteScript("short s = -(1 + 2);\nreturn s;"));
		}

		[Test]
		public void Declaration_ConstantOutOfRange_NamedLikeCS0031() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("byte b = 300;\nreturn b;"));
			StringAssert.Contains("Constant value '300' cannot be converted to a 'Byte' in declaration of 'b'", ex!.Message);
			StringAssert.Contains("0..255", ex.Message);
			StringAssert.Contains("CS0031", ex.Message);

			var negative = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("byte b = -1;\nreturn b;"));
			StringAssert.Contains("Constant value '-1' cannot be converted to a 'Byte'", negative!.Message);
		}

		[Test]
		public void Declaration_NonConstantInt_StillRejected_WithHonestWording() {
			// C# 对 byte b = x（非常量）同样拒绝（CS0266）；文案不再声称"C# rejects this"一概而论
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var x = 2;\nbyte b = x;\nreturn b;"));
			StringAssert.Contains("Cannot implicitly convert 'Int32' to 'Byte' in declaration of 'b'", ex!.Message);
			StringAssert.Contains("only when it is a constant expression in range", ex.Message);
			StringAssert.Contains("CS0266", ex.Message);
			StringAssert.DoesNotContain("CS0029", ex.Message);
		}

		[Test]
		public void Declaration_IntToChar_Rejected_CSharpHasNoConversionEither() {
			// char 不在常量表达式隐式转换的目标里：char c = 65 在 C# 报 CS0266（csc 实测）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("char c = 65;\nreturn c;"));
			StringAssert.Contains("Cannot implicitly convert 'Int32' to 'Char'", ex!.Message);
			StringAssert.Contains("CS0266", ex.Message);
		}

		[Test]
		public void Declaration_DoubleToFloat_SuggestsFSuffix() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("float f = 1.5;\nreturn f;"));
			StringAssert.Contains("Cannot implicitly convert 'Double' to 'Single'", ex!.Message);
			StringAssert.Contains("f suffix", ex.Message);
			StringAssert.Contains("CS0664", ex.Message);
		}

		[Test]
		public void Declaration_NonNumericMismatch_StillCitesCS0029() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("string s = \"a\";\ns = 42;\nreturn s;"));
			StringAssert.Contains("Cannot implicitly convert 'Int32' to 'String'", ex!.Message);
			StringAssert.Contains("CS0029", ex.Message);
		}

		[Test]
		public void Assignment_ConstantToNarrowType() {
			Assert.AreEqual((byte)3, _testHelper.ExecuteScript("byte b = 0;\nb = 3;\nreturn b;"));

			var nonConstant = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var x = 3;\nbyte b = 0;\nb = x;\nreturn b;"));
			StringAssert.Contains("only when it is a constant expression in range", nonConstant!.Message);

			var outOfRange = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("byte b = 0;\nb = 300;\nreturn b;"));
			StringAssert.Contains("Constant value '300' cannot be converted to a 'Byte'", outOfRange!.Message);
		}

		[Test]
		public void CompoundAssignment_OnNarrowType_WrapsUnchecked() {
			// byte b = 255; b += 1 在 C# 得 0（x op= y 显式转回，unchecked）
			Assert.AreEqual((byte)0, _testHelper.ExecuteScript("byte b = 255;\nb += 1;\nreturn b;"));
			Assert.AreEqual((byte)0, _testHelper.ExecuteScript("byte b = 255;\nb++;\nreturn b;"));
			Assert.AreEqual("0/Byte:1", _testHelper.ExecuteScript("byte b = 0;\nvar old = b++;\nreturn old + \"/\" + b.GetType().Name + \":\" + b;"));

			// 右操作数不是常量、也不是可隐式转到 byte 的类型：C# 拒绝（byte b = 0; b += x 报 CS0266）
			var nonConstant = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var x = 1;\nbyte b = 0;\nb += x;\nreturn b;"));
			StringAssert.Contains("'Int32' to 'Byte' in this compound assignment", nonConstant!.Message);
			StringAssert.Contains("CS0266", nonConstant.Message);

			// 常量越界
			var outOfRange = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("byte b = 0;\nb += 300;\nreturn b;"));
			StringAssert.Contains("Constant value '300' cannot be converted to a 'Byte'", outOfRange!.Message);
		}

		[Test]
		public void ArrayInitializer_IntegralConstants() {
			var result = _testHelper.ExecuteScript(
				"var a = new byte[] { 1, 2, 3 };\nreturn a.Length + \":\" + a[1].GetType().Name + \":\" + a[1];");
			Assert.AreEqual("3:Byte:2", result);
			Assert.AreEqual((sbyte)-1, _testHelper.ExecuteScript("var a = new sbyte[] { -1 };\nreturn a[0];"));
			Assert.AreEqual((ushort)65535, _testHelper.ExecuteScript("var a = new ushort[] { 65535 };\nreturn a[0];"));
		}

		[Test]
		public void ArrayInitializer_Failures_AreNamedNotRaw() {
			// 此前是裸异常 "Cannot assign value to array index 0: not a widening conversion / Parameter name: value"
			var outOfRange = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new byte[] { 300 };\nreturn a.Length;"));
			StringAssert.Contains("Constant value '300' cannot be converted to a 'Byte' for element 0 of the array", outOfRange!.Message);

			var notConstant = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new char[] { 65 };\nreturn a.Length;"));
			StringAssert.Contains("for element 0 of the array", notConstant!.Message);
			StringAssert.Contains("CS0266", notConstant.Message);
			StringAssert.DoesNotContain("not a widening conversion", notConstant.Message);

			var doubleToByte = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new byte[] { 1.0 };\nreturn a.Length;"));
			StringAssert.Contains("Cannot implicitly convert 'Double' to 'Byte'", doubleToByte!.Message);
			StringAssert.Contains("No implicit numeric conversion exists in C# either", doubleToByte.Message);
			StringAssert.DoesNotContain("constant expression", doubleToByte.Message);

			var doubleToFloat = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new float[] { 1.5 };\nreturn a.Length;"));
			StringAssert.Contains("f suffix", doubleToFloat!.Message);
		}

		[Test]
		public void ArrayElementAssignment_BindsToElementType() {
			Assert.AreEqual((byte)1, _testHelper.ExecuteScript("var a = new byte[2];\na[0] = 1;\nreturn a[0];"));
			Assert.AreEqual((byte)2, _testHelper.ExecuteScript("var a = new byte[2];\na[0] += 1;\na[0]++;\nreturn a[0];"));

			var outOfRange = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new byte[2];\na[1] = 300;\nreturn a[1];"));
			StringAssert.Contains("for element 1 of the collection", outOfRange!.Message);

			var nonConstant = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new byte[2];\nvar x = 1;\na[0] = x;\nreturn a[0];"));
			StringAssert.Contains("only when it is a constant expression in range", nonConstant!.Message);

			// 复合赋值同一条 C# 规则：常量可以，int 变量不行
			Assert.AreEqual((byte)1, _testHelper.ExecuteScript("var a = new byte[2];\na[0] += 1;\nreturn a[0];"));
			var compound = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new byte[2];\nvar x = 1;\na[0] += x;\nreturn a[0];"));
			StringAssert.Contains("'Int32' to 'Byte' in this compound assignment", compound!.Message);
		}

		[Test]
		public void ListElementAssignment_BindsToElementType() {
			var result = _testHelper.ExecuteScript("var l = new List<byte>();\nl.Add(1);\nl[0] = 2;\nreturn l[0].GetType().Name + \":\" + l[0];");
			Assert.AreEqual("Byte:2", result);
		}

		// ── Unity 数学类型的运算符只有 float 版本：报错点破 f 后缀 ──

		[Test]
		public void FloatOnlyOperator_SuggestsFSuffix() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nreturn v * 1.5;"));
			StringAssert.Contains("Cannot apply operator '*' to 'Vector3' and 'Double'", ex!.Message);
			StringAssert.Contains("f suffix", ex.Message);
			StringAssert.Contains("CS0019", ex.Message);

			Assert.AreEqual(3f, _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nreturn (v * 1.5f).y;"));
			Assert.AreEqual(4f, _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nreturn (v * 2).y;"));
		}
	}
}
