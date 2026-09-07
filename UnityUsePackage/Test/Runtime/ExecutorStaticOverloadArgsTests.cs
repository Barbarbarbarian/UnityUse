using NUnit.Framework;

namespace UnityUse.Test {
	/// <summary>
	/// 静态 Unity API 拦截器的实参透传测试。
	///
	/// 回归背景：Object.FindObjectOfType&lt;T&gt;(bool)、Object.Instantiate 的多参重载
	/// 曾在拦截器里静默丢弃实参（includeInactive 固定 false、position/rotation/parent
	/// 丢弃导致实例落到原点）。断言用对象名而非绝对数量，避免同场景其他测试的
	/// 遗留对象造成偶发失败。
	/// </summary>
	[TestFixture]
	public class ExecutorStaticOverloadArgsTests {
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Executor_FindObjectOfType_IncludeInactive_ArgIsConsumed() {
			var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""t-inactive"");
go.AddComponent<BoxCollider>();
go.SetActive(false);
var activeOnly = Object.FindObjectOfType<BoxCollider>();
var includeInactive = Object.FindObjectOfType<BoxCollider>(true);
return includeInactive != null
    && includeInactive.gameObject.name == ""t-inactive""
    && (activeOnly == null || activeOnly.gameObject.name != ""t-inactive"");
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_FindObjectsOfType_IncludeInactive_ArgIsConsumed() {
			var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""t-inactive"");
go.AddComponent<BoxCollider>();
go.SetActive(false);
var activeOnly = Object.FindObjectOfType<BoxCollider>();
var all = Object.FindObjectsOfType<BoxCollider>(true);
var hit = false;
foreach (var c in all) {
    if (c.gameObject.name == ""t-inactive"") { hit = true; }
}
return hit && (activeOnly == null || activeOnly.gameObject.name != ""t-inactive"");
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Instantiate_PositionRotation_ArgsAreConsumed() {
			var result = _testHelper.ExecuteScript(@"
var src = new GameObject(""t-src"");
var clone = Object.Instantiate(src, new Vector3(5, 6, 7), Quaternion.identity);
var p = clone.transform.position;
return p.x == 5f && p.y == 6f && p.z == 7f;
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Instantiate_Parent_ArgIsConsumed() {
			var result = _testHelper.ExecuteScript(@"
var src = new GameObject(""t-src"");
var parent = new GameObject(""t-parent"");
var child = Object.Instantiate(src, parent.transform);
return child.transform.parent != null && child.transform.parent.name == ""t-parent"";
");
			Assert.IsTrue((bool)result);
		}

		[Test]
		public void Executor_Instantiate_WorldPositionStays_ArgsAreConsumed() {
			var result = _testHelper.ExecuteScript(@"
var parent = new GameObject(""t-parent"");
parent.transform.position = new Vector3(10, 0, 0);
var src = new GameObject(""t-src"");
var child = Object.Instantiate(src, parent.transform, false);
return child.transform.parent != null && child.transform.parent.name == ""t-parent"";
");
			Assert.IsTrue((bool)result);
		}
	}
}
