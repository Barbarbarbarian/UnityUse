#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 反射能力边界测试（2026-09 能力分面重构）——补充 ExecutorReflectionGuardTests 之外的面：
	/// - Assembly 装载双层拦截（SafetyChecker 静态层 + 运行时守卫的绕行形态 typeof(X).Assembly.Load）
	/// - DebugUtils 写失败显式抛错（不再静默返回 false）
	/// </summary>
	[TestFixture]
	public class ExecutorReflectionBoundaryTests {
		private readonly TestHelper _testHelper = new TestHelper();

		#region Assembly 装载拦截

		[Test]
		public void AssemblyLoad_FullName_BlockedBySafetyChecker()
		{
			// 静态层：`System.Reflection.Assembly.Load(...)` 文本直接拦截
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(AstFor(
					"var a = System.Reflection.Assembly.Load(\"Foo\");")));
		}

		[Test]
		public void AssemblyLoad_ViaTypeAssembly_BlockedAtRuntime()
		{
			// 绕行形态：typeof(X).Assembly 取到的实例在运行时守卫被拦（静态层看不到这个文本形态）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var asm = typeof(GameObject).Assembly;\n" +
					"var a = asm.Load(\"SomeAssembly\");\n" +
					"return a;"));
			StringAssert.Contains("Arbitrary method invocation", ex!.Message);
		}

		private static UnityUse.ScriptExecutor.Ast.Program AstFor(string source)
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			Assert.AreEqual(0, errors.Count, $"parse errors: {errors.Count}");
			return program!;
		}

		#endregion

		#region DebugUtils 写失败显式抛错

		[Test]
		public void DebugUtils_SetFieldValue_MissingField_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var v = new Vector3(1, 2, 3);\n" +
					"return UnityUse.Runtime.DebugUtils.SetFieldValue(v, \"no_such_field\", 1);"));
			StringAssert.Contains("not found", ex!.Message);
			StringAssert.Contains("GetFieldNames", ex.Message);
		}

		[Test]
		public void DebugUtils_SetFieldValue_TypeMismatch_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var v = new Vector3(1, 2, 3);\n" +
					"return UnityUse.Runtime.DebugUtils.SetFieldValue(v, \"x\", \"not a float\");"));
			StringAssert.Contains("failed to set", ex!.Message);
		}

		[Test]
		public void DebugUtils_SetPropertyValue_NoSetter_Throws()
		{
			// 只读属性（Vector3.normalized 无 setter）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var v = new Vector3(1, 2, 3);\n" +
					"return UnityUse.Runtime.DebugUtils.SetPropertyValue(v, \"normalized\", v);"));
			StringAssert.Contains("no setter", ex!.Message);
		}

		#endregion

		#region 运行时类型守卫（2026-10 安全下沉）

		[Test]
		public void TypeAlias_ProcessStart_BlockedAtRuntime()
		{
			// 静态层盲区：成员访问链不重建全名（`var P = System.Diagnostics.Process` 通过静态检查），
			// 必须由运行时漏斗按实际解析出的 Type 拦截
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var P = System.Diagnostics.Process;\n" +
					"P.GetCurrentProcess();"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void TypeAlias_ActivatorCreateInstance_BlockedAtRuntime()
		{
			// getType() 无过滤返回任意 Type + 类型别名 Activator —— 第二逃逸通道
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var t = getType(\"System.Net.WebClient\");\n" +
					"var A = System.Activator;\n" +
					"A.CreateInstance(t);"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void FileInfo_New_BlockedBySafetyChecker()
		{
			// System.IO 实例句柄类型的文本形态：静态层早拦（带行列号）
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(AstFor(
					"var fi = new System.IO.FileInfo(\"Assets/x.txt\");")));
		}

		[Test]
		public void IoWhitelist_FileRead_StillAllowed()
		{
			// 只读白名单不应被新守卫误伤（System.IO.File 是静态漏斗的放行例外）
			var r = _testHelper.ExecuteScript("return System.IO.File.Exists(\"Assets\");");
			Assert.IsInstanceOf<bool>(r);
		}

		[Test]
		public void IoWhitelist_PureStringPathHelpers_StillAllowed()
		{
			// Path 是纯字符串操作（无 I/O 能力），保持放行
			var r = _testHelper.ExecuteScript("return System.IO.Path.Combine(\"a\", \"b\");");
			Assert.IsNotNull(r);
		}

		[Test]
		public void IoSandbox_PrefixSiblingDirectory_Blocked()
		{
			// 目录边界：../Sibling 不应因无分隔符的前缀匹配（StartsWith("...Proj")）混进沙箱
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"return System.IO.File.Exists(\"../ProjSecrets/x.txt\");"));
			StringAssert.Contains("outside allowed directories", ex!.Message);
		}

		#endregion
	}
}
