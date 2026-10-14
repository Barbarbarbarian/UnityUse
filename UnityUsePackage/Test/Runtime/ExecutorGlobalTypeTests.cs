using NUnit.Framework;

namespace UnityUse.Test {
	/// <summary>
	/// 全局命名空间类型（无 namespace 声明）的短名解析测试。
	///
	/// 验证 #1 方案 A：ReflectionHelper.ResolveType 对无 namespace 的类型
	/// （如 GlobalNamespaceDummy）按短名兜底解析，使 GetComponent<T>() 等
	/// 能直接使用，与 C# 语义一致。
	/// </summary>
	[TestFixture]
	public class ExecutorGlobalTypeTests {
		private readonly TestHelper _testHelper = new TestHelper();

		#region 短名实例化

		[Test]
		public void Executor_GlobalType_ShortName_Instantiate() {
			// 无 namespace 的类型按短名直接 new
			var result = _testHelper.ExecuteScript("new GlobalNamespaceDummy();");
			Assert.IsNotNull(result);
			Assert.IsInstanceOf<global::GlobalNamespaceDummy>(result);
		}

		[Test]
		public void Executor_GlobalType_ShortName_AccessField() {
			// 短名实例化后访问公共字段
			var result = _testHelper.ExecuteScript("var d = new GlobalNamespaceDummy(); d.Label;");
			Assert.AreEqual("Global", result);
		}

		[Test]
		public void Executor_GlobalType_ShortName_InvokeMethod() {
			// 短名实例化后调用方法
			var result = _testHelper.ExecuteScript("var d = new GlobalNamespaceDummy(); d.Greet(\"World\");");
			Assert.AreEqual("Hello, World", result);
		}

		[Test]
		public void Executor_GlobalType_MultipleTypes_Resolved() {
			// 多个全局类型都能解析
			var result = _testHelper.ExecuteScript("var h = new GlobalHelper(); h.Compute(21);");
			Assert.AreEqual(42, result);
		}

		#endregion

		#region 核心类型优先级

		[Test]
		public void Executor_GlobalType_DefaultImport_ResolvesVector3() {
			// 核心短名表（CoreTypeNames）已于 2026-10-14 移除：裸 Vector3 现在经
			// 默认导入 UnityEngine 解析（usings 组合），不再是核心表直达。
			// "全局类型压过 using 导入"的 C# 语义实证见 ExecutorUsingOnlyResolutionTests。
			var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3);");
			Assert.IsInstanceOf<UnityEngine.Vector3>(result);
			var vec = (UnityEngine.Vector3)result;
			Assert.AreEqual(1f, vec.x, 0.001f);
			Assert.AreEqual(2f, vec.y, 0.001f);
			Assert.AreEqual(3f, vec.z, 0.001f);
		}

		#endregion

		#region AddComponent / GetComponent 场景（用户实际踩坑路径）

		[Test]
		public void Executor_GlobalType_AddComponent_GenericSyntax() {
			// 模拟用户实战场景：GetComponent<QuitButton>() 报"无法解析类型"
			// 验证全局类型现在可以通过泛型语法添加。
			// 注：GlobalNamespaceDummy 不是 MonoBehaviour，不能 AddComponent，
			// 用 GameObject 本身验证泛型语法 + 全局兜底不影响正常 Component 路径。
			var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var cam = go.AddComponent<Camera>();
cam;
");
			Assert.IsNotNull(result);
			Assert.IsInstanceOf<UnityEngine.Camera>(result);
		}

		#endregion
	}
}
