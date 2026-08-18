#nullable enable
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Test {
	/// <summary>
	/// 线程/阻塞调用的安全拦截测试。UCMD 在编辑器主线程解释执行，
	/// Thread.Sleep / Mutex.WaitOne 等会冻结编辑器，且协作式超时只在语句
	/// 边界检查、卡在单次调用内部时无法触发——所以必须在静态检查层拦下。
	/// 注意 SafetyChecker 运行在 ScriptRunner 层，TestHelper 直接用 Executor
	/// 会绕过它，这里直测 SafetyChecker + LlmHintChecker。
	/// </summary>
	[TestFixture]
	public class ThreadingSafetyTests {
		private static Program ParseOk(string source) {
			var (program, errors) = AntlrDriver.Parse(source);
			if (errors.Count > 0) Assert.Fail($"parse error: {errors[0]}");
			return program!;
		}

		[Test]
		public void ThreadSleep_FullyQualified_Blocked() {
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(ParseOk("System.Threading.Thread.Sleep(100);")));
			StringAssert.Contains("Thread", ex!.Message);
		}

		[Test]
		public void ThreadSleep_ShortNameWithUsing_Blocked() {
			// 短名 + using 的绕行路径——短名同样拦截
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(ParseOk("using System.Threading;\nThread.Sleep(100);")));
		}

		[Test]
		public void MutexConstructor_Blocked() {
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(ParseOk("var m = new System.Threading.Mutex(false);")));
		}

		[Test]
		public void MonitorWait_Blocked() {
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(ParseOk("System.Threading.Monitor.Wait(obj);")));
		}

		[Test]
		public void Task_FullyQualifiedBlocked_ShortNameAllowed() {
			// 全限定 Task 必拦（必是 BCL 的阻塞家族）；
			// 短名不拦——游戏项目常见任务系统自有类（GetComponent<Task>()）
			Assert.Throws<ScriptSafetyException>(() =>
				new SafetyChecker().Check(ParseOk("System.Threading.Tasks.Task.Delay(1000);")));
			Assert.DoesNotThrow(() =>
				new SafetyChecker().Check(ParseOk("Task.Delay(1000);")));
		}

		[Test]
		public void BenignScript_StillPasses() {
			Assert.DoesNotThrow(() =>
				new SafetyChecker().Check(ParseOk("var n = 1 + 2;\nlog(n);")));
		}

		[Test]
		public void LlmHint_ThreadSleep_ReturnsThreadingHint() {
			var hints = LlmHintChecker.Check("System.Threading.Thread.Sleep(500);");
			Assert.IsTrue(hints.Any(h => h.code == "THREADING_BLOCK"),
				"Thread.Sleep should produce a THREADING_BLOCK hint with the bash-sleep alternative");
		}
	}
}
