#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	// 对象创建上限护栏：默认值与报错文案契约的回归约束。
	// 默认 512 取自城堡/关卡搭建类真实工作流（README 使用案例）的对象量级；
	// 失控防线仍是超时 + 循环计数，对象上限为第三层纵深防御。
	public class ExecutorExecutionLimitTests {
		private TestHelper _testHelper = null!;

		[SetUp]
		public void SetUp() {
			_testHelper = new TestHelper();
		}

		[TearDown]
		public void TearDown() {
			ExecutorBase.OnContextInitialized = null;
		}

		[Test]
		public void ExecutionContext_DefaultObjectCreateLimit_Is512() {
			Assert.AreEqual(512, new ExecutionContext().MaxObjectCreateCount);
		}

		[Test]
		public void Executor_ObjectCreateLimit_Exceeded_MessageCarriesLimitAndTwoRemediations() {
			// 注入小上限模拟撞墙：报错必须带当前上限值，并给出两条出路——
			// 请求用户在 Control Panel 提额，或分批执行（本工具的用户是"人类派活的 agent"）
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var a = new GameObject(""LimitProbeA"");
var b = new GameObject(""LimitProbeB"");
var c = new GameObject(""LimitProbeC"");
var d = new GameObject(""LimitProbeD"");
", configureContext: ctx => ctx.MaxObjectCreateCount = 3));
			StringAssert.Contains("max 3", ex!.Message);
			StringAssert.Contains("Control Panel", ex.Message);
			StringAssert.Contains("multiple", ex.Message);

			// 清理已创建的 3 个对象（第 4 个被拒绝，未创建）
			_testHelper.ExecuteScript(@"
Object.DestroyImmediate(GameObject.Find(""LimitProbeA""));
Object.DestroyImmediate(GameObject.Find(""LimitProbeB""));
Object.DestroyImmediate(GameObject.Find(""LimitProbeC""));
");
		}
	}
}
