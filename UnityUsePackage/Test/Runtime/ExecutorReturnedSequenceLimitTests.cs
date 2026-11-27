#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.Test
{
	/// <summary>
	/// 返回值里的序列长度上限（NU-100 的后续裁决）。
	///
	/// 上限对"显式列表"也生效：返回值里每个会被序列化成 JSON 数组的东西——数组、List、HashSet 等
	/// 有长度的集合，任意嵌套深度——元素数不超过 MaxReturnedSequenceLength（控制面板可调，默认 100）。
	/// 只拦惰性序列的隐式实体化，一个 .ToList() 就绕过去了；大结果照样撑爆 agent 上下文。
	/// 超限：脚本报错、整个返回值不回传，指路分页 / 收窄 / 请用户调高，不截断。
	/// 不计：字典（JSON 对象）、字符串、不带脚本 lambda 的惰性序列（没有长度，不枚举查不了）。
	/// </summary>
	[TestFixture]
	public class ExecutorReturnedSequenceLimitTests
	{
		private static (ScriptResult result, Executor executor) Run(string source)
		{
			var (program, errors) = AntlrDriver.Parse(source);
			Assert.AreEqual(0, errors.Count, errors.Count > 0 ? errors[0].ToString() : null);
			var executor = new Executor();
			return (executor.Execute(program!), executor);
		}

		private static List<int> AsInts(object? value) =>
			((IEnumerable)value!).Cast<object?>().Select(System.Convert.ToInt32).ToList();

		private static string AssertWithheld(ScriptResult result)
		{
			var stub = result.result!.return_value as string;
			Assert.IsNotNull(stub, "整个返回值不回传（否则失败响应自己就把超限的序列带出去了），实际类型: " +
				result.result.return_value?.GetType().Name);
			StringAssert.Contains("return value withheld", stub!);
			return stub!;
		}

		// ── 超限：报错、整个返回值不回传 ──

		[Test]
		public void ExplicitList_OverTheLimit_FailsAndWithholdsTheValue()
		{
			var (result, _) = Run(@"
using System.Linq;
var big = new List<int>();
for (var i = 0; i < 500; i++) big.Add(i);
return big;");

			Assert.IsFalse(result.success);
			Assert.AreEqual(5, result.error!.line, "位置=产出返回值的 return 语句（第 5 行）");
			StringAssert.Contains("List`1 with 500 elements, above the returned-sequence limit of 100", result.error.message);
			StringAssert.Contains("nothing was returned", result.error.message);
			StringAssert.Contains(".Skip(n).Take(100).ToList()", result.error.message);
			StringAssert.Contains("'Max Returned Sequence' in Tools > NovaUnityUse > Control Panel", result.error.message);
			StringAssert.Contains("returned-sequence limit of 100 elements", AssertWithheld(result));
		}

		[Test]
		public void Array_ByteArray_AndHashSet_OverTheLimit_AllFail()
		{
			// 凡是会被序列化成 JSON 数组的都算——byte[] 也是数组
			var (array, _) = Run("return new int[500];");
			Assert.IsFalse(array.success);
			StringAssert.Contains("Int32[] with 500 elements, above the returned-sequence limit of 100", array.error!.message);
			AssertWithheld(array);

			var (bytes, _) = Run("return new byte[500];");
			Assert.IsFalse(bytes.success);
			StringAssert.Contains("Byte[] with 500 elements", bytes.error!.message);

			var (set, _) = Run(@"
var set = new HashSet<int>();
for (var i = 0; i < 500; i++) set.Add(i);
return set;");
			Assert.IsFalse(set.success);
			StringAssert.Contains("HashSet`1 with 500 elements", set.error!.message);
		}

		[Test]
		public void Nested_InObjectLiteral_OverTheLimit_Fails()
		{
			var (result, _) = Run(@"
using System.Linq;
return new { ok = true, data = Enumerable.Range(0, 300).ToArray() };");

			Assert.IsFalse(result.success);
			StringAssert.Contains("Int32[] with 300 elements", result.error!.message);
			AssertWithheld(result);
		}

		[Test]
		public void ExactlyAtTheLimit_IsReturned()
		{
			var (result, _) = Run(@"
using System.Linq;
return Enumerable.Range(0, 100).ToList();");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(100, AsInts(result.result!.return_value).Count);
		}

		// ── 不计的形态 ──

		[Test]
		public void Dictionary_IsAnObjectNotASequence_AndIsNotLimited()
		{
			var (result, _) = Run(@"
var d = new Dictionary<string, int>();
for (var i = 0; i < 300; i++) d[""k"" + i] = i;
return d;");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(300, ((Dictionary<string, int>)result.result!.return_value!).Count);
		}

		[Test]
		public void LongString_IsNotASequence()
		{
			var (result, _) = Run("return new string('x', 5000);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(5000, ((string)result.result!.return_value!).Length);
		}

		[Test]
		public void LazySequenceWithoutScriptLambda_IsNotCounted()
		{
			// Enumerable.Range 的产物没有长度、也不依赖脚本：不枚举查不了，保持现状（响应大小上限仍兜底）
			var (result, _) = Run(@"
using System.Linq;
return Enumerable.Range(0, 500);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(500, AsInts(result.result!.return_value).Count);
		}

		// ── 上限来自设置 ──

		[Test]
		public void Limit_IsReadFromTheContext_ForExplicitAndImplicit()
		{
			// 控制面板的设置经 ExecutorSettings.ApplyToContext 写进 context——这里直接注入同一属性
			ExecutorBase.OnContextInitialized = context => context.MaxReturnedSequenceLength = 3;
			try
			{
				var (explicitResult, _) = Run("return new List<int> { 1, 2, 3, 4, 5 };");
				Assert.IsFalse(explicitResult.success);
				StringAssert.Contains("above the returned-sequence limit of 3", explicitResult.error!.message);
				StringAssert.Contains(".Skip(n).Take(3).ToList()", explicitResult.error.message);

				var (lazyResult, _) = Run(@"
using System.Linq;
return new List<int> { 1, 2, 3, 4, 5 }.Select(x => x);");
				Assert.IsFalse(lazyResult.success);
				StringAssert.Contains("more than 3 elements (stopped at 4; first: 1, 2, 3)", lazyResult.error!.message);

				var (okResult, executor) = Run(@"
using System.Linq;
return new List<int> { 1, 2, 3 }.Select(x => x * 10);");
				Assert.IsTrue(okResult.success, okResult.error?.message);
				var hint = executor.LastContext?.RuntimeHints.FirstOrDefault(h => h.code == LazyResultMaterializer.HintCode);
				Assert.IsNotNull(hint);
				StringAssert.Contains("limited to 3 elements", hint!.suggestion);
			}
			finally
			{
				ExecutorBase.OnContextInitialized = null;
			}
		}

		// ── 失败路径 ──

		[Test]
		public void FailurePath_WithholdsAnOversizedExplicitValue()
		{
			// 脚本已失败，return_value 是最后一条语句级表达式的值——此处是一个超限的显式列表。
			// 不能再报一次错：整个不回传，真实错误照常送达
			var (result, _) = Run(@"
using System.Linq;
var big = Enumerable.Range(0, 300).ToList();
big;
var a = new int[1];
var y = a[5];
return y;");

			Assert.IsFalse(result.success);
			StringAssert.Contains("Index", result.error!.message, "真实错误送达");
			AssertWithheld(result);
		}
	}
}
