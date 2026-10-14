#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>
	/// try-catch 真语义（2026-10；2026-08~2026-10 为"catch 丢弃、finally 真实"的降级）：
	/// - catch 按子句顺序匹配（无参全匹配；类型 as-is 命中或经 InnerException 链命中——
	///   agent 写 catch (InvalidOperationException) 期望匹配被包裹的内层真实异常）
	/// - 绑定策略：as-is 命中绑 ex 本身，Inner 链命中绑内层异常
	/// - 控制流信号（return/break/continue）穿透 try 不被 catch 吞（异常过滤器）
	/// - throw expr 要求 Exception 实例；裸 throw; 仅 catch 内合法（重抛当前）
	/// - 观测：每个被捕获异常写 Debug.Log + EXCEPTION_CAUGHT 运行期 hint
	/// </summary>
	[TestFixture]
	public class ExecutorTryCatchTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region 基本捕捉与绑定

		[Test]
		public void Catch_BareForm_ExecutesHandler()
		{
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Exception(\"boom\"); } catch { return \"caught\"; }\nreturn \"no\";");
			Assert.AreEqual("caught", result);
		}

		[Test]
		public void Catch_TypedWithVar_BindsMessage()
		{
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Exception(\"boom\"); } catch (System.Exception ex) { return ex.Message; }");
			Assert.AreEqual("boom", result);
		}

		[Test]
		public void Catch_TypedNoVar_Matches()
		{
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Exception(\"x\"); } catch (System.Exception) { return \"typed\"; }");
			Assert.AreEqual("typed", result);
		}

		[Test]
		public void Catch_InnerExceptionChain_MatchesDeclaredType()
		{
			// 反射调用异常常以包裹形态到达（TargetInvocationException 等）：
			// 声明内层类型应命中，且绑定的是内层异常本体
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Reflection.TargetInvocationException(new System.InvalidOperationException(\"inner\")); } " +
				"catch (System.InvalidOperationException ex) { return ex.Message; }");
			Assert.AreEqual("inner", result);
		}

		[Test]
		public void Catch_TypeMismatch_FallsToLaterClause()
		{
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Exception(\"a\"); } " +
				"catch (System.InvalidOperationException) { return \"wrong\"; } " +
				"catch { return \"fallback\"; }");
			Assert.AreEqual("fallback", result);
		}

		[Test]
		public void Catch_NoMatch_PropagatesAndTerminates()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"try { throw new System.Exception(\"unhandled\"); } catch (System.InvalidOperationException) { return \"no\"; }\nreturn \"unreachable\";"));
			StringAssert.Contains("unhandled", ex!.Message);
		}

		[Test]
		public void Catch_RawClrException_Catchable()
		{
			// 裸 .NET 异常（Convert.ToInt32 抛 FormatException）同样可捕。
			// 注：Dictionary 的非泛型 IDictionary 索引器缺 key 返回 null 不抛（.NET 行为），
			// 不能用它造异常
			var result = _testHelper.ExecuteScript(
				"try { var v = Convert.ToInt32(\"nope\"); return \"no:\" + v; } catch { return \"caught-format\"; }");
			Assert.AreEqual("caught-format", result);
		}

		[Test]
		public void Catch_UnresolvableType_ReportsAtThrowTime()
		{
			// catch 类型惰性解析：无异常时不触发，异常到达时报解析错误
			Assert.AreEqual("ok", _testHelper.ExecuteScript(
				"try { print(\"quiet\"); } catch (NoSuchTypeEver) { print(\"x\"); }\nreturn \"ok\";"));
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"try { throw new System.Exception(\"e\"); } catch (NoSuchTypeEver) { return \"no\"; }"));
			StringAssert.Contains("Cannot resolve catch type", ex!.Message);
		}

		#endregion

		#region 控制流穿透（信号不被吞）

		[Test]
		public void ControlFlow_ReturnThroughTry_NotSwallowedByCatch()
		{
			// THE 防坑回归：裸 catch 若吞掉 ReturnException，try { return; } catch {} 会丢返回值
			var result = _testHelper.ExecuteScript(
				"try { return \"ret\"; } catch { return \"swallowed\"; }");
			Assert.AreEqual("ret", result);
		}

		[Test]
		public void ControlFlow_BreakContinueThroughTry_NotSwallowed()
		{
			var result = _testHelper.ExecuteScript(@"
var sum = 0;
foreach (var i in new int[] { 1, 2, 3 }) {
    try {
        if (i == 1) { continue; }
        if (i == 2) { break; }
        sum = 99;
    } catch { sum = -1; }
}
return sum;");
			Assert.AreEqual(0, result, "continue/break 应穿透 try，不得被 catch 当异常吞掉");
		}

		[Test]
		public void ControlFlow_ReturnFromCatchHandler_Propagates()
		{
			var result = _testHelper.ExecuteScript(
				"try { throw new System.Exception(\"x\"); } catch { return \"from-handler\"; }\nreturn \"after\";");
			Assert.AreEqual("from-handler", result);
		}

		#endregion

		#region finally 与嵌套

		[Test]
		public void Finally_RunsOnCaughtPath()
		{
			var result = _testHelper.ExecuteScript(
				"var log = new List<string>();\n" +
				"try { throw new System.Exception(\"x\"); } catch { log.Add(\"catch\"); } finally { log.Add(\"finally\"); }\n" +
				"return string.Join(\",\", log);");
			Assert.AreEqual("catch,finally", result);
		}

		[Test]
		public void NestedTry_InnerNoMatch_OuterCatches()
		{
			var result = _testHelper.ExecuteScript(
				"try { try { throw new System.Exception(\"deep\"); } catch (System.InvalidOperationException) { return \"inner\"; } } " +
				"catch (System.Exception ex) { return \"outer:\" + ex.Message; }");
			Assert.AreEqual("outer:deep", result);
		}

		[Test]
		public void HandlerThrow_NotRecaughtBySameTry_OuterCatches()
		{
			var result = _testHelper.ExecuteScript(
				"try { try { throw new System.Exception(\"first\"); } catch { throw new System.Exception(\"second\"); } } " +
				"catch (System.Exception ex) { return ex.Message; }");
			Assert.AreEqual("second", result);
		}

		#endregion

		#region throw 语句

		[Test]
		public void ThrowBare_RethrowsToOuterCatch()
		{
			var result = _testHelper.ExecuteScript(
				"try { try { throw new System.Exception(\"re\"); } catch { throw; } } " +
				"catch (System.Exception ex2) { return ex2.Message; }");
			Assert.AreEqual("re", result);
		}

		[Test]
		public void ThrowBare_OutsideCatch_IsRuntimeError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("throw;\nreturn 1;"));
			StringAssert.Contains("only valid inside a catch block", ex!.Message);
		}

		[Test]
		public void ThrowNonException_IsRuntimeError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("throw \"not an exception\";"));
			StringAssert.Contains("exception instance", ex!.Message);
		}

		#endregion

		#region 观测性

		[Test]
		public void CaughtException_EmitsRuntimeHint()
		{
			var (program, errors) = AntlrDriver.Parse(
				"try { throw new System.Exception(\"observed\"); } catch { print(\"handled\"); }");
			Assert.AreEqual(0, errors.Count);
			var executor = new Executor();
			var result = executor.Execute(program!);
			Assert.IsTrue(result.success, "脚本应经 catch 恢复成功");
			Assert.IsNotNull(executor.LastContext);
			var hint = executor.LastContext!.RuntimeHints.Find(h => h.code == "EXCEPTION_CAUGHT");
			Assert.IsNotNull(hint, "被捕获异常应产生 EXCEPTION_CAUGHT 运行期 hint");
			StringAssert.Contains("observed", hint!.message);
		}

		#endregion
	}
}
