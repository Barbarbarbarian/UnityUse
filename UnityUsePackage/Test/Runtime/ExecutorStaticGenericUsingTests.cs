using NUnit.Framework;

namespace UnityUse.Test {
	/// <summary>
	/// 静态 Unity API 泛型调用的 using 消费测试。
	///
	/// 回归背景：Object.FindObjectOfType&lt;T&gt;() / FindObjectsOfType&lt;T&gt;()（以及
	/// AssetDatabase.LoadAssetAtPath&lt;T&gt; 等）曾走单参 ReflectionHelper.ResolveType(typeArgument)，
	/// 不消费脚本 using，导致 using 正确的项目命名空间类型报 "Type not found"。
	/// 实例方法路径（UnityMethodInvoker）一直正确，本文件锁定静态路径与其一致。
	/// </summary>
	[TestFixture]
	public class ExecutorStaticGenericUsingTests {
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Executor_StaticGeneric_Using_ResolvesNamespacedType_FindObjectOfType() {
			var result = _testHelper.ExecuteScript(@"
using UnityUse.Test.Dummies;
var go = new GameObject(""t"");
go.AddComponent<DummyMonoBehaviour>();
var found = Object.FindObjectOfType<DummyMonoBehaviour>();
return found != null;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_StaticGeneric_Using_ResolvesNamespacedType_FindObjectsOfType() {
			var result = _testHelper.ExecuteScript(@"
using UnityUse.Test.Dummies;
var go = new GameObject(""t"");
go.AddComponent<DummyMonoBehaviour>();
var found = Object.FindObjectsOfType<DummyMonoBehaviour>();
return found.Length >= 1;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_StaticGeneric_UnityEngineType_WithoutUsing_Unaffected() {
			// UnityEngine 是默认导入命名空间：不写 using 也必须照常解析（回归约束）
			var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""t"");
go.AddComponent<LineRenderer>();
var found = Object.FindObjectsOfType<LineRenderer>();
return found.Length >= 1;
");
			Assert.IsTrue((bool)result);
		}

#if UNITY_EDITOR
		[Test]
		public void Executor_EditorType_WithoutUsing_ResolvesInEditor() {
			// UnityEditor 在编辑器下默认导入：不写 using 也必须照常解析（回归约束，Player 不编译本测试）。
			// 刻意用 AssetDatabase：它只能经默认导入的 UnityEditor 解析，能证明是默认 using 在起作用
			var result = _testHelper.ExecuteScript(@"
var path = AssetDatabase.GetAssetPath(null);
return path == """";
");
			Assert.IsTrue((bool)result);
		}
#endif

		[Test]
		public void Executor_StaticGeneric_BareTypeArgument_GuidedErrorMessage() {
			// 裸类型名实参（解析为 TypeReference）对原生静态方法不支持——报错必须直接指路
			// （2026-10 评测实测：通用重载明细会把 TypeReference 误配到 includeInactive: Boolean
			// 参数位，agent 从 GetComponent 的宽容行为归纳出"类型实参可裸点分"后踩坑且被误导）
			var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("var d = FindObjectOfType(GameObject);\nreturn d;"));
			StringAssert.Contains("expects a System.Type", ex.Message);
			StringAssert.Contains("FindObjectOfType<T>()", ex.Message);
			StringAssert.Contains("typeof", ex.Message);
			StringAssert.DoesNotContain("Available overloads", ex.Message, "不再输出误导性重载明细");
		}

		[Test]
		public void Executor_AddComponent_AcceptsRuntimeTypeInstance() {
			// AddComponent(Type) 与 C# 重载语义一致：接受运行时 System.Type 实例
			var result = _testHelper.ExecuteScript(@"
var t = System.Type.GetType(""UnityUse.Test.Dummies.DummyMonoBehaviour, UnityMcp.Runtime.Tests"");
var go = new GameObject(""t"");
var c = go.AddComponent(t);
return c != null;
");
			Assert.IsTrue((bool)result);
		}
	}
}
