#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// do-while（2026-10 新增；此前不支持）：先体后条件——体至少执行一次。
	/// 作用域/限流/信号处理与 while 同款（体级作用域、Break 退出、Continue 回条件判断）。
	/// SteppableExecutor 中整块原子执行（while 有步进帧；do-while 首迭代"先体后条件"
	/// 与帧机的条件前置检查不合）。
	/// </summary>
	[TestFixture]
	public class ExecutorDoWhileTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void DoWhile_BodyRunsAtLeastOnce_EvenWhenFalse()
		{
			Assert.AreEqual(1, _testHelper.ExecuteScript(
				"var once = 0;\ndo { once = once + 1; } while (false);\nreturn once;"));
			// 对照：while(false) 一次都不跑
			Assert.AreEqual(0, _testHelper.ExecuteScript(
				"var once = 0;\nwhile (false) { once = once + 1; }\nreturn once;"));
		}

		[Test]
		public void DoWhile_LoopsUntilConditionFalse()
		{
			Assert.AreEqual(3, _testHelper.ExecuteScript(
				"var i = 0;\ndo { i = i + 1; } while (i < 3);\nreturn i;"));
		}

		[Test]
		public void DoWhile_Break_Exits()
		{
			Assert.AreEqual(2, _testHelper.ExecuteScript(
				"var n = 5;\ndo { n = n - 1; if (n == 2) { break; } } while (n > 0);\nreturn n;"));
		}

		[Test]
		public void DoWhile_Continue_ReturnsToCondition()
		{
			// continue 只跳过当轮后续语句（n==1 轮跳过 after 自增），循环按条件走满三轮
			var result = _testHelper.ExecuteScript(
				"var n = 0;\nvar after = 0;\ndo { n = n + 1; if (n == 1) { continue; } after = after + 1; } while (n < 3);\nreturn n * 10 + after;");
			Assert.AreEqual(32, result, "n 走满 3 轮，after 仅 2 次（continue 跳过 n==1 轮的后续语句）");
		}

		[Test]
		public void DoWhile_NonBlockBody_SingleStatement()
		{
			Assert.AreEqual(2, _testHelper.ExecuteScript(
				"var k = 0;\ndo k = k + 1; while (k < 2);\nreturn k;"));
		}

		[Test]
		public void DoWhile_Return_ThroughLoop()
		{
			Assert.AreEqual(7, _testHelper.ExecuteScript(
				"var k = 0;\ndo { k = k + 1; return 7; } while (k < 5);"));
		}

		[Test]
		public void DoWhile_BodyScope_PerIteration()
		{
			// 体级作用域：迭代间不泄漏（与 while 同款）
			Assert.AreEqual(3, _testHelper.ExecuteScript(@"
var count = 0;
var i = 0;
do {
    var local = i;
    count = count + 1;
    i = i + 1;
} while (i < 3);
return count;"));
		}
	}
}
