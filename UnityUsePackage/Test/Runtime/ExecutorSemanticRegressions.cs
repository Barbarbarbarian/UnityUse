#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>
	/// 执行语义静默失败回归(2026-10 批次二):return 穿透 finally 被覆写、
	/// 非数值自增/构造实参静默零、索引器赋值静默丢弃、构造回退丢实参、
	/// context_object_path 静默回退选中物、编译期降级备注通道。
	/// </summary>
	[TestFixture]
	public class ExecutorSemanticRegressions
	{
		private readonly TestHelper _testHelper = new TestHelper();

		// ── return 穿透 finally:值随 ReturnException 走,不再被 finally 内表达式覆写 ──

		[Test]
		public void ReturnThroughFinally_FunctionKeepsValue()
		{
			var r = _testHelper.ExecuteScript(
				"int Get() {\n" +
				"    try { return 42; } finally { Debug.Log(\"cleanup\"); }\n" +
				"}\n" +
				"return Get();");
			Assert.AreEqual(42, r);
		}

		[Test]
		public void ReturnThroughFinally_TopLevelKeepsValue()
		{
			var r = _testHelper.ExecuteScript(
				"try { return 7; } finally { Debug.Log(\"x\"); }\n" +
				"return 8;");
			Assert.AreEqual(7, r);
		}

		// ── 自增守卫:非数值类型报错,不再静默清零成 1 ──

		[Test]
		public void Increment_NonNumeric_ThrowsInsteadOfZeroing()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var c = 'a';\nc++;\nreturn c;"));
			StringAssert.Contains("Cannot apply '++'", ex!.Message);
		}

		[Test]
		public void Increment_Int_StillWorks()
		{
			Assert.AreEqual(6, _testHelper.ExecuteScript("var i = 5;\ni++;\nreturn i;"));
		}

		// ── Vector/Color 构造实参守卫:非数值不再静默折 0 ──

		[Test]
		public void VectorCtor_NonNumericArg_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var v = new Vector3(1, \"oops\", 0);\nreturn v;"));
			StringAssert.Contains("Cannot convert argument", ex!.Message);
		}

		[Test]
		public void VectorCtor_NumericArgs_StillWorks()
		{
			var r = _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nreturn v.y;");
			Assert.AreEqual(2f, r);
		}

		// ── 索引器赋值兜底:与读路径对称,不再静默丢弃 ──

		[Test]
		public void IndexerAssign_UnsupportedTarget_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var s = \"abc\";\ns[0] = 'a';\nreturn s;"));
			StringAssert.Contains("does not support indexer assignment", ex!.Message);
		}

		// ── 构造守卫:实参不匹配不再静默回退无参构造 ──

		[Test]
		public void Constructor_NoMatchingOverload_ThrowsInsteadOfDefaultInstance()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var c = new Color32(300, 0, 0, 255);\nreturn c;"));
			StringAssert.Contains("No matching constructor", ex!.Message);
		}

		// ── context_object_path:未命中显式报错,不再静默操作编辑器选中物 ──

		[Test]
		public void ContextObjectPath_NotFound_ThrowsInsteadOfFallingBackToSelection()
		{
			var (program, errors) = AntlrDriver.Parse("return gameObject.name;");
			Assert.AreEqual(0, errors.Count);
			var result = new Executor().Execute(program!, null, "No/Such/Object_12345");
			Assert.IsFalse(result.success);
			StringAssert.Contains("context_object_path", result.error!.message);
		}

		// ── 编译期降级备注通道:catch/throw 丢弃随 Program.CompilerNotes 带出 ──

		[Test]
		public void CompilerNotes_TryCatchAndThrow_CollectedIntoProgram()
		{
			var (program, errors) = AntlrDriver.Parse(
				"try { print(1); } catch { print(2); }\nthrow new System.Exception();");
			Assert.AreEqual(0, errors.Count);
			Assert.AreEqual(2, program!.CompilerNotes.Count,
				"catch 降级与 throw 丢弃各产生一条备注");
		}
	}
}
