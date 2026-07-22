#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 反射调用守卫测试：脚本中的反射意图应被拦截，
	/// 且错误信息必须包含 PropUtils 替代方案指引（而不是误导性的 NRE）。
	/// </summary>
	[TestFixture]
	public class ExecutorReflectionGuardTests {
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void GetType_BasicAccess_StillWorks()
		{
			// GetType() 本身及基本只读属性不受影响
			var result = _testHelper.ExecuteScript(
				"var go = new GameObject(\"T\");\n" +
				"var t = go.GetType();\n" +
				"return t.Name;");
			Assert.AreEqual("GameObject", result);
		}

		[Test]
		public void GetField_Blocked_WithGuidance()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var go = new GameObject(\"T\");\n" +
					"var f = go.GetType().GetField(\"m_Name\");\n" +
					"return f;"));
			StringAssert.Contains("Reflection is not supported", ex!.Message);
			StringAssert.Contains("PropUtils.SetProperty", ex.Message);
		}

		[Test]
		public void GetMethod_Blocked_WithGuidance()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var s = \"abc\";\n" +
					"var m = s.GetType().GetMethod(\"Substring\");\n" +
					"return m;"));
			StringAssert.Contains("Reflection is not supported", ex!.Message);
			StringAssert.Contains("PropUtils", ex.Message);
		}

		[Test]
		public void GetProperties_Blocked_WithGuidance()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var v = new Vector3(1, 2, 3);\n" +
					"var props = v.GetType().GetProperties();\n" +
					"return props;"));
			StringAssert.Contains("Reflection is not supported", ex!.Message);
		}
	}
}
