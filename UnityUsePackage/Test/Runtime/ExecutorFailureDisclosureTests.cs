#nullable enable
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 失败披露（D4-a，2026-10-29 评测）：脚本中途失败时，最后创建的对象经
	/// RuntimeHints 以 LAST_CREATED_OBJECTS 暴露（ScriptCommands 负责汇入 llm_hints，
	/// 本测试直接锁定执行器层的产生与内容）。
	/// </summary>
	[TestFixture]
	public class ExecutorFailureDisclosureTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Failure_CarriesLastCreatedObjectsHint()
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
				"var g = new GameObject(\"HintProbe\"); throw new System.Exception(\"boom\");");
			Assert.AreEqual(0, errors.Count, "parse must be clean");

			var executor = new Executor();
			var result = executor.Execute(program!);
			Assert.IsFalse(result.success, "script must fail");

			var codes = executor.LastContext!.RuntimeHints.Select(h => h.code).ToList();
			Assert.Contains("LAST_CREATED_OBJECTS", codes);
			var hint = executor.LastContext.RuntimeHints.First(h => h.code == "LAST_CREATED_OBJECTS");
			StringAssert.Contains("HintProbe", hint.message, "hint must name the last created object");

			// 失败不回滚：探针对象留存，清理掉
			var probe = UnityEngine.GameObject.Find("HintProbe");
			if (probe != null) UnityEngine.Object.DestroyImmediate(probe);
		}

		[Test]
		public void Failure_NoCreations_NoHint()
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(
				"throw new System.Exception(\"boom\");");
			Assert.AreEqual(0, errors.Count, "parse must be clean");

			var executor = new Executor();
			var result = executor.Execute(program!);
			Assert.IsFalse(result.success, "script must fail");
			Assert.IsFalse(executor.LastContext!.RuntimeHints.Any(h => h.code == "LAST_CREATED_OBJECTS"),
				"no creations — no hint");
		}
	}
}
