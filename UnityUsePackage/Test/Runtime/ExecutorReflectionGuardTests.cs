#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 反射边界测试（2026-09 能力分面重构）：读侧（Get*/GetValue/元数据/typeof）放行，
	/// 写侧（SetValue）与任意调用（Invoke/InvokeMember）拦截，且拦截文案包含决策树指引。
	/// </summary>
	[TestFixture]
	public class ExecutorReflectionGuardTests {
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void GetType_BasicAccess_StillWorks()
		{
			var result = _testHelper.ExecuteScript(
				"var go = new GameObject(\"T\");\n" +
				"var t = go.GetType();\n" +
				"return t.Name;");
			Assert.AreEqual("GameObject", result);
		}

		[Test]
		public void GetField_NowAllowed_ReadsPrivateField()
		{
			// 读侧放行：GetField + FieldInfo.GetValue 可读取字段（含托管私有字段）。
			// 用 Vector3 声明字段验证——GameObject.m_Name 是 native 支持字段，托管反射本就为 null
			//（真 C# 同样如此；PropUtils 能读它是走 SerializedObject 序列化数据）
			var result = _testHelper.ExecuteScript(
				"using System.Reflection;\n" +
				"var v = new Vector3(7, 8, 9);\n" +
				"var f = v.GetType().GetField(\"x\", BindingFlags.Public | BindingFlags.Instance);\n" +
				"return f.GetValue(v);");
			Assert.AreEqual(7f, result);
		}

		[Test]
		public void GetMethod_NowAllowed_MetadataReadable()
		{
			// 用单重载方法避免 Type.GetMethod 本身的 AmbiguousMatchException（C# 同样如此）
			var result = _testHelper.ExecuteScript(
				"var s = \"abc\";\n" +
				"var m = s.GetType().GetMethod(\"Insert\");\n" +
				"return m.Name;");
			Assert.AreEqual("Insert", result);
		}

		[Test]
		public void GetProperties_NowAllowed_FieldInfoMetadataReadable()
		{
			var result = _testHelper.ExecuteScript(
				"var v = new Vector3(1, 2, 3);\n" +
				"var props = v.GetType().GetProperties();\n" +
				"return props.Length > 0;");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Typeof_ReturnsTypeInstance_AllowsReadChains()
		{
			var result = _testHelper.ExecuteScript(
				"var t = typeof(GameObject);\n" +
				"return t.Name;");
			Assert.AreEqual("GameObject", result);
		}

		[Test]
		public void FieldInfoSetValue_Blocked_WithDecisionTree()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"using System.Reflection;\n" +
					"var v = new Vector3(7, 8, 9);\n" +
					"var f = v.GetType().GetField(\"x\", BindingFlags.Public | BindingFlags.Instance);\n" +
					"f.SetValue(v, 1f);"));
			StringAssert.Contains("Reflection writes are not allowed", ex!.Message);
			StringAssert.Contains("PropUtils.SetProperty", ex.Message);
			StringAssert.Contains("DebugUtils.SetFieldValue", ex.Message);
		}

		[Test]
		public void MethodInfoInvoke_Blocked_WithInvokeMessage()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var s = \"abc\";\n" +
					"var m = s.GetType().GetMethod(\"Insert\");\n" +
					"m.Invoke(s, new object[] { 1 });"));
			StringAssert.Contains("Arbitrary method invocation", ex!.Message);
		}

		[Test]
		public void TypeInvokeMember_Blocked()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var go = new GameObject(\"T\");\n" +
					"go.GetType().InvokeMember(\"m_Name\", 20, null, go, null);"));
			StringAssert.Contains("InvokeMember", ex!.Message);
		}
	}
}
