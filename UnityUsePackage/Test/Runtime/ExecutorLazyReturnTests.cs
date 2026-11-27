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
	/// 返回边界上的惰性序列实体化（NU-100）。
	///
	/// `return xs.Select(f)` 的值是建在脚本 lambda 上的惰性迭代器。此前它原样进响应，序列化时才
	/// 枚举——此时脚本已结束、闩锁已关，整个响应塌成兜底信封，而脚本其实成功了。现在脚本收尾、
	/// 闩锁关闭之前，从 return_value 可达的登记序列被枚举成列表并原地替换。
	///
	/// 边界（风险最小化，用户裁决）：只动"沾了 lambda"的登记序列；只走数组 / IList / 字典
	///（匿名对象就是字典），不进 POCO；元素类型取序列声明的，不推断；隐式上限 100，超过报脚本级
	/// 错误并指路分页，不截断；成功才枚举，失败路径换占位说明；不可达的查询不枚举（同 C#）。
	/// </summary>
	[TestFixture]
	public class ExecutorLazyReturnTests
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

		private static LlmHint? Hint(Executor executor) =>
			executor.LastContext?.RuntimeHints.FirstOrDefault(h => h.code == LazyResultMaterializer.HintCode);

		// ── 实体化成什么 ──

		[Test]
		public void TopLevel_Where_MaterializesToListOfDeclaredElementType_WithHint()
		{
			var (result, executor) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.Where(x => x > 1);");

			Assert.IsTrue(result.success, result.error?.message);
			// Where 保持源元素类型：序列声明的是 IEnumerable<int>，结果与显式 .ToList() 同型
			Assert.IsInstanceOf<List<int>>(result.result!.return_value);
			var list = (List<int>)result.result!.return_value!;
			CollectionAssert.AreEqual(new[] { 2, 3 }, list);

			var hint = Hint(executor);
			Assert.IsNotNull(hint, "隐式行为必须带提示");
			StringAssert.Contains("List<Int32> × 2", hint!.message);
			StringAssert.Contains("limited to 100 elements", hint.suggestion);
			StringAssert.Contains(".Skip(n).Take(100).ToList()", hint.suggestion);
		}

		[Test]
		public void TopLevel_Select_MaterializesToListOfObject_TheTypeTheSequenceDeclares()
		{
			// Select 的 TResult 被 object 回填——序列声明的是 IEnumerable<object>，不推断元素类型
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.Select(x => x * 10);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.IsInstanceOf<List<object>>(result.result!.return_value);
			var list = (List<object>)result.result!.return_value!;
			CollectionAssert.AreEqual(new object[] { 10, 20, 30 }, list);
		}

		// ── 可达性：从 return_value 出发的字典 / 列表 / 数组 ──

		[Test]
		public void Nested_InObjectLiteral_Dictionary_List_Array_AreAllReplaced()
		{
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4 };
var bag = new Dictionary<string, object>();
bag[""list""] = new List<object>() { nums.Where(x => x % 2 == 0) };
bag[""array""] = new object[] { nums.Select(x => x + 100) };
return new { literal = nums.OrderBy(x => -x), bag = bag };");

			Assert.IsTrue(result.success, result.error?.message);
			var root = (Dictionary<string, object>)result.result!.return_value!;
			CollectionAssert.AreEqual(new[] { 4, 3, 2, 1 }, AsInts(root["literal"]));
			var bag = (Dictionary<string, object>)root["bag"];
			CollectionAssert.AreEqual(new[] { 2, 4 }, AsInts(((List<object>)bag["list"])[0]));
			CollectionAssert.AreEqual(new[] { 101, 102, 103, 104 }, AsInts(((object[])bag["array"])[0]));
		}

		[Test]
		public void DiscardedQuery_IsNeverEvaluated()
		{
			// 与 C# 一致：没人枚举的查询不执行。可达性以 return_value 为准，不是"登记过就枚举"
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
var hits = 0;
var discarded = nums.Where(x => { hits++; return true; });
return hits;");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(0, result.result!.return_value, "被丢弃的查询不得在收尾时被枚举");
		}

		[Test]
		public void SameSequenceReferencedTwice_IsMaterializedOnce()
		{
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
var q = nums.Where(x => true);
return new { a = q, b = q };");

			Assert.IsTrue(result.success, result.error?.message);
			var root = (Dictionary<string, object>)result.result!.return_value!;
			Assert.AreSame(root["a"], root["b"], "同一序列的两处引用指向同一个物化列表");
			CollectionAssert.AreEqual(new[] { 1, 2, 3 }, AsInts(root["a"]));
		}

		[Test]
		public void SelfReferentialContainer_DoesNotHang()
		{
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2 };
var loop = new List<object>();
loop.Add(loop);
loop.Add(nums.Where(x => x > 1));
return loop;");

			Assert.IsTrue(result.success, result.error?.message);
			var loop = (List<object>)result.result!.return_value!;
			Assert.AreSame(loop, loop[0]);
			CollectionAssert.AreEqual(new[] { 2 }, AsInts(loop[1]));
		}

		// ── 哪些算"沾了 lambda" ──

		[Test]
		public void LazySequenceWithoutLambda_IsUntouched()
		{
			// Skip/Take 不依赖脚本：收尾后照样能枚举，行为不变
			var (result, executor) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.Skip(1);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.IsNotInstanceOf<IList>(result.result!.return_value, "未登记的惰性序列保持惰性");
			CollectionAssert.AreEqual(new[] { 2, 3 }, AsInts(result.result.return_value));
			Assert.IsNull(Hint(executor));
		}

		[Test]
		public void Taint_PropagatesThroughNonLambdaOperators()
		{
			// 末环节不带 lambda（Skip/Take）：接收者已登记，产物仍是建在脚本 lambda 上的序列
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.Where(x => x > 1).Skip(1).Take(1);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.IsInstanceOf<List<int>>(result.result!.return_value);
			var list = (List<int>)result.result!.return_value!;
			CollectionAssert.AreEqual(new[] { 3 }, list);
		}

		[Test]
		public void Taint_PropagatesThroughStaticCallsTakingTheSequence()
		{
			// 序列作为实参进了静态 LINQ 调用：产物同样依赖脚本 lambda
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return Enumerable.Concat(nums.Where(x => x > 1), new int[] { 9 });");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.IsInstanceOf<List<int>>(result.result!.return_value);
			var list = (List<int>)result.result!.return_value!;
			CollectionAssert.AreEqual(new[] { 2, 3, 9 }, list);
		}

		// ── 上限 ──

		[Test]
		public void ExactlyAtTheLimit_IsMaterialized()
		{
			var (result, _) = Run(@"
using System.Linq;
return Enumerable.Range(0, 100).Select(x => x);");

			Assert.IsTrue(result.success, result.error?.message);
			Assert.AreEqual(100, AsInts(result.result!.return_value).Count);
		}

		[Test]
		public void OverTheLimit_FailsWithPagingGuidance_AtTheReturnStatement()
		{
			var (result, _) = Run(@"
using System.Linq;
var big = Enumerable.Range(0, 500).ToList();
return big.Select(x => x * 2);");

			Assert.IsFalse(result.success, "超过上限不截断、不静默返回部分结果");
			Assert.AreEqual(4, result.error!.line, "位置=产出返回值的 return 语句（第 4 行）");
			StringAssert.Contains("more than 100 elements (stopped at 101; first: 0, 2, 4)", result.error.message);
			StringAssert.Contains("was NOT returned", result.error.message);
			StringAssert.Contains(".Skip(n).Take(100).ToList()", result.error.message);
			Assert.IsInstanceOf<string>(result.result!.return_value,
				"失败响应里的 return_value 换成了占位说明——否则它自己又会在序列化时撞闩锁");
		}

		// ── 实体化本身出错 ──

		[Test]
		public void LambdaBodyException_DuringMaterialization_IsAScriptErrorAtTheReturnStatement()
		{
			var (result, _) = Run(@"
using System.Linq;
var names = new List<string>() { ""a"" };
names.Add(null);
return names.Select(p => p.Length);");

			Assert.IsFalse(result.success);
			Assert.AreEqual(5, result.error!.line, "位置=return 语句（第 5 行）");
			StringAssert.Contains("Null reference", result.error.message);
		}

		[Test]
		public void FailurePath_ReplacesTheSequenceWithAStub_WithoutEvaluating()
		{
			// 失败响应的 return_value 是最后一条语句级表达式的值——此处正是一个惰性序列。
			// 脚本失败后不再执行脚本代码：换成占位说明，让真实错误正常送达
			var (result, _) = Run(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
var hits = 0;
nums.Where(x => { hits++; return true; });
var a = new int[1];
var y = a[5];
return y;");

			Assert.IsFalse(result.success);
			StringAssert.Contains("Index", result.error!.message, "真实错误送达");
			Assert.IsInstanceOf<string>(result.result!.return_value);
			var stub = (string)result.result!.return_value!;
			StringAssert.Contains("not evaluated", stub);
			StringAssert.Contains("hits = 0", result.error.variable_dump, "lambda 一次都没跑");
		}
	}
}
