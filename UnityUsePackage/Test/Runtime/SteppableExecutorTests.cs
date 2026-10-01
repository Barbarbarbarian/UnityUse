#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// SteppableExecutor 控制流逃逸回归测试（2026-10）：
	/// try 块/函数体等原子执行区内部抛出的 break/continue/return 此前会触发
	/// Step() 的无限重入（栈溢出——StackOverflowException 不可捕获，整个编辑器进程崩溃）
	/// 或裸异常名误报。信号异常（IsSignal）与逃逸异常在此分流处理。
	/// </summary>
	[TestFixture]
	public class SteppableExecutorTests
	{
		private static StepResult RunToCompletion(SteppableExecutor exec, int maxSteps)
		{
			var steps = 0;
			StepResult last;
			do
			{
				last = exec.Step();
				steps++;
			} while (!last.IsComplete && steps < maxSteps);

			Assert.IsTrue(last.IsComplete,
				$"script did not complete within {maxSteps} steps (runaway re-execution of the same statement)");
			return last;
		}

		[Test]
		public void Step_BreakInsideTry_CompletesInsteadOfStackOverflow()
		{
			var exec = new SteppableExecutor();
			Assert.IsTrue(exec.Initialize(
				"var c = 0;\n" +
				"while (c < 3) {\n" +
				"    c = c + 1;\n" +
				"    try { break; } finally { }\n" +
				"}\n" +
				"return c;"));

			var last = RunToCompletion(exec, 200);

			Assert.IsFalse(last.HasError, last.ErrorMessage);
			Assert.AreEqual(1, last.ReturnValue); // break 在第一次自增后退出循环
		}

		[Test]
		public void Step_ContinueInsideTry_Completes()
		{
			var exec = new SteppableExecutor();
			Assert.IsTrue(exec.Initialize(
				"var c = 0;\n" +
				"var s = 0;\n" +
				"while (c < 3) {\n" +
				"    c = c + 1;\n" +
				"    if (c == 2) { try { continue; } finally { } }\n" +
				"    s = s + c;\n" +
				"}\n" +
				"return s;"));

			var last = RunToCompletion(exec, 300);

			Assert.IsFalse(last.HasError, last.ErrorMessage);
			// c=1 累加、c=2 continue 跳过、c=3 累加 → s = 4
			Assert.AreEqual(4, last.ReturnValue);
		}

		[Test]
		public void Step_ReturnInsideTry_CompletesWithReturnValue()
		{
			var exec = new SteppableExecutor();
			Assert.IsTrue(exec.Initialize(
				"try { return 7; } finally { }\n" +
				"return 8;"));

			var last = RunToCompletion(exec, 100);

			Assert.IsFalse(last.HasError, last.ErrorMessage);
			Assert.AreEqual(7, last.ReturnValue);
		}

		[Test]
		public void Step_BreakInFunctionCalledFromLoop_CompletesWithoutReentry()
		{
			// 函数体也是原子执行区：体内 break 逃逸后由 Step 的逃逸处理路由到外层循环
			var exec = new SteppableExecutor();
			Assert.IsTrue(exec.Initialize(
				"void bail() { break; }\n" +
				"var c = 0;\n" +
				"while (c < 5) {\n" +
				"    c = c + 1;\n" +
				"    bail();\n" +
				"}\n" +
				"return c;"));

			var last = RunToCompletion(exec, 200);

			Assert.IsFalse(last.HasError, last.ErrorMessage);
			Assert.AreEqual(1, last.ReturnValue); // 第一次迭代内 break 逃逸 → 退出循环
		}
	}
}
