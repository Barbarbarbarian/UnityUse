#nullable enable
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>委托封禁回归靶：带公开委托字段的纯 C# 对象（member-write 闸口的靶子）。</summary>
	public class ForgeSink
	{
		public System.Func<string, object>? Sink;
	}

	/// <summary>闩锁回归靶：惰性序列存进对象字段后逃逸脚本（NU-100 的返回边界实体化不进 POCO）。</summary>
	public class LazyHolder
	{
		public System.Collections.Generic.IEnumerable<int>? Items;
	}

	/// <summary>
	/// lambda（2026-10 表达式体最小版）：
	/// - 语法：x => expr / (a, b) => expr / () => expr，无类型参数（动态绑定）
	/// - 闭包：共享作用域字典模型——观察行为对齐 C#（双向写可见、多 lambda 共享、
	///   块退出后存活、foreach per-iteration 捕获）
	/// - LINQ/集合谓词：Where/Any/All/Count(谓词)/First/Select/OrderBy/Find/Exists/
	///   RemoveAll/Sort(Comparison) 经 ConvertValue 漏斗转真委托
	/// - 边界：委托形状白名单、生命周期闩锁（脚本结束后晚调用报干净错误）、
	///   泛型 object 回填（OrderBy 的 TKey / Select 的 TResult）
	/// - 委托封禁（2026-10）：真委托值一律惰性——不可直呼/传参/写入对象成员；
	///   类型化变量持有惰性令牌（声明/赋值/cast 只校验形状），实参漏斗现造真委托
	/// </summary>
	[TestFixture]
	public class ExecutorLambdaTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region LINQ 谓词/选择器

		[Test]
		public void Where_Count_Predicate()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4, 5 };
return nums.Count(x => x > 2);");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void Where_ToList_Chained()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4, 5 };
var big = nums.Where(x => x >= 4).ToList();
return big.Count * 10 + big[0];");
			Assert.AreEqual(24, result);
		}

		[Test]
		public void Where_Select_Chained_Accumulate()
		{
			// Select 的 TResult 经 object 回填 → IEnumerable<object>：Sum() 等
			// 强类型聚合没有匹配重载（文档化边界）——物化后手工累加是正确写法
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4, 5 };
var picked = nums.Where(x => x > 2).Select(x => x * 10).ToList();
var total = 0;
foreach (var v in picked) {
    total = total + Convert.ToInt32(v);
}
return total;");
			Assert.AreEqual(120, result);
		}

		[Test]
		public void Any_All_Predicates()
		{
			var any = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.Any(x => x == 3);");
			Assert.AreEqual(true, any);

			var all = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
return nums.All(x => x > 0);");
			Assert.AreEqual(true, all);
		}

		[Test]
		public void First_Predicate_And_Empty_Default()
		{
			var first = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4 };
return nums.First(x => x > 3);");
			Assert.AreEqual(4, first);

			var none = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2 };
return nums.FirstOrDefault(x => x > 99);");
			Assert.AreEqual(0, none);
		}

		[Test]
		public void Select_Projection_ToList()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var names = new List<string>() { ""a"", ""bb"", ""ccc"" };
return names.Select(s => s.Length).ToList()[2];");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void OrderBy_IntKey_Descending()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 3, 1, 5, 2 };
return nums.OrderByDescending(v => v).First();");
			Assert.AreEqual(5, result);
		}

		[Test]
		public void OrderBy_StringKey_ThenIndex()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var words = new List<string>() { ""bb"", ""a"", ""ccc"" };
return words.OrderBy(w => w).ToList()[0];");
			Assert.AreEqual("a", result);
		}

		[Test]
		public void List_Find_Exists_Predicate()
		{
			var find = _testHelper.ExecuteScript(@"
var nums = new List<int>() { 1, 2, 3, 4 };
return nums.Find(x => x % 2 == 0);");
			Assert.AreEqual(2, find);

			var exists = _testHelper.ExecuteScript(@"
var nums = new List<int>() { 1, 2, 3, 4 };
return nums.Exists(x => x == 5);");
			Assert.AreEqual(false, exists);
		}

		[Test]
		public void List_RemoveAll_Predicate()
		{
			var result = _testHelper.ExecuteScript(@"
var nums = new List<int>() { 1, 2, 3, 4, 5, 6 };
nums.RemoveAll(x => x % 2 == 0);
return nums.Count;");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void List_Sort_ComparisonDelegate()
		{
			var result = _testHelper.ExecuteScript(@"
var xs = new List<int>() { 3, 1, 2 };
xs.Sort((a, b) => b - a);
return xs[0] * 10 + xs[2];");
			Assert.AreEqual(31, result);
		}

		#endregion

		#region 闭包语义（共享作用域字典，观察行为对齐 C#）

		[Test]
		public void Closure_ReadAndWrite_OuterVariable()
		{
			// 体内赋值经 SetVariable 沿捕获链命中外层字典条目——双向可见
			var result = _testHelper.ExecuteScript(@"
var counter = 0;
var read = x => counter;
var bump = x => counter = counter + 1;
bump(0);
bump(0);
return read(0) * 10 + counter;");
			Assert.AreEqual(22, result);
		}

		[Test]
		public void Closure_SurvivesBlockExit_LateInvokeInScript()
		{
			var result = _testHelper.ExecuteScript(@"
var f = x => x;
if (true) {
    var secret = 7;
    f = y => y + secret;
}
return f(1);");
			Assert.AreEqual(8, result);
		}

		[Test]
		public void Closure_CapturesFunctionParameter()
		{
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
function int CountAbove(List<int> xs, int threshold) {
    return xs.Count(x => x > threshold);
}
return CountAbove(new List<int>() { 1, 5, 9 }, 4);");
			Assert.AreEqual(2, result);
		}

		[Test]
		public void Closure_Foreach_PerIteration_Capture()
		{
			// foreach 每次迭代一个新 VariableScope（C# 5+ 语义）：惰性 Where 延迟枚举
			// 时各自看到当次的 n——若共享同一变量则三个结果全是 0
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 10, 20, 30 };
var lazies = new List<IEnumerable<int>>();
foreach (var n in nums) {
    lazies.Add(nums.Where(x => x > n));
}
return lazies[0].Count() * 100 + lazies[1].Count() * 10 + lazies[2].Count();");
			Assert.AreEqual(210, result);
		}

		[Test]
		public void Closure_LazyEnumerable_EnumeratedAcrossStatement()
		{
			// Where 返回惰性 IEnumerable：跨语句枚举时捕获的 Scope 仍是堆上活对象
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3, 4 };
var evens = nums.Where(x => x % 2 == 0);
var marker = 5;
return evens.Count() + marker;");
			Assert.AreEqual(7, result);
		}

		#region 类型化存储与委托集合（2026-10 存储支持批次）

		[Test]
		public void TypedDeclaration_InvocableLazyToken()
		{
			// System.Func<string,bool> f = s => ... —— 声明位只校验形状（ToDelegate 守
			// 白名单），令牌原样落槽；f("x") 走 ScriptLambda 直呼照常可用（真委托只在
			// 实参漏斗现造——2026-10 委托封禁）
			var result = _testHelper.ExecuteScript(@"
System.Func<string, bool> isB = s => s.StartsWith(""B"");
return isB(""Beta"") && !isB(""alpha"");");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void TypedAssignment_AndCastForm_InvocableLazyToken()
		{
			// 赋值位与显式 cast 形态同款：只校验形状、令牌返回（cast 结果仍可直呼）
			var result = _testHelper.ExecuteScript(@"
System.Func<int, int> f = x => x + 1;
f = x => x * 2;
var g = (System.Func<int, int>)(x => x + 10);
return f(21) + g(1);");
			Assert.AreEqual(53, result);
		}

		[Test]
		public void TypedLambdaVariable_PassedAsArgument_StillWorks()
		{
			// 惰性令牌：类型化变量持有的是 ScriptLambda 令牌（非真委托），传参不受
			// 封禁影响——实参漏斗照常白名单转换
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
System.Func<int, int> f = x => x + 1;
return new List<int>() { 1, 2 }.Select(f).ToList()[1];");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void UntypedCollection_LambdaTokensRemainInvocable()
		{
			// List<object> 的 Add 收令牌本身（不经委托转换）——封禁不过度，令牌直呼照常
			var result = _testHelper.ExecuteScript(@"
var l = new List<object>() { x => x + 1 };
return l[0](41);");
			Assert.AreEqual(42, result);
		}

		[Test]
		public void Array_Cast_WithExplicitTypeArgument()
		{
			// arr.Cast<GameObject>()：泛型参数只活在返回类型——显式类型实参填槽兜底
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var arr = new UnityEngine.GameObject[] { new UnityEngine.GameObject(), new UnityEngine.GameObject() };
var typed = arr.Cast<UnityEngine.GameObject>().ToList();
return typed.Count;");
			Assert.AreEqual(2, result);
		}

		#endregion

		#endregion

		#region 委托值直呼与形状边界

		[Test]
		public void DelegateValue_DirectCall()
		{
			var result = _testHelper.ExecuteScript(@"
var f = x => x * 2;
return f(21);");
			Assert.AreEqual(42, result);
		}

		[Test]
		public void DelegateValue_DirectCall_Composed()
		{
			// 直呼的实参本身是 lambda：ConvertValue 在装配时转真委托，f(g) 可组合
			var result = _testHelper.ExecuteScript(@"
var apply = (g, v) => g(v);
return apply(x => x + 1, 41);");
			Assert.AreEqual(42, result);
		}

		[Test]
		public void PredicateReturningNonBool_FailsWithBodyLocation()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1 };
return nums.Count(x => x + 1);"));
			StringAssert.Contains("expected bool", ex!.Message);
		}

		[Test]
		public void ParameterCountMismatch_ClearError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
using System.Linq;
var nums = new List<int>() { 1 };
return nums.Count((a, b) => a);"));
			StringAssert.Contains("2 parameter(s)", ex!.Message);
			StringAssert.Contains("expects 1", ex!.Message);
		}

		[Test]
		public void NonWhitelistedDelegateShape_ClearError()
		{
			// SendOrPostCallback（SynchronizationContext.Post 的形参）不在 Func/Action/Predicate/
			// Comparison 白名单——自定义委托类型一律清晰报错（"不做回调存储"边界的执行机制）
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var ctx = new System.Threading.SynchronizationContext();
ctx.Post(x => print(x), null);
return 1;"));
			StringAssert.Contains("Func/Action/Predicate/Comparison", ex!.Message);
		}

		#endregion

		#region 沙盒回归：真委托封禁（2026-10 委托封禁批次；实弹逃脱链 B1/SIBLING）

		[Test]
		public void Reflection_CreateDelegate_BlockedAtForgeSource()
		{
			// 2026-10-23 实弹逃脱链的铸造点：MethodInfo.CreateDelegate 把只读元数据变成
			// 调用能力——反射黑名单源头即拦
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var t = System.Type.GetType(""System.Diagnostics.Process, System"");
var m = t.GetMethod(""Start"", new System.Type[] { typeof(string) });
return m.CreateDelegate(typeof(System.Func<string, object>));"));
			StringAssert.Contains("CreateDelegate", ex!.Message);
			StringAssert.Contains("reflection", ex!.Message);
		}

		[Test]
		public void DelegateCollection_ElementsAreInert_IndexedDirectCallRejected()
		{
			// List<Func<..>> 初始化器的 Add 经实参漏斗把 lambda 转成真委托存进集合——
			// 索引读出的真委托不可直呼（2026-10 委托封禁：真委托值一律惰性）
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var cap = new List<System.Func<int, int>>() { x => x + 1, x => x * 10 };
return cap[0](3);"));
			StringAssert.Contains("Invoking a .NET delegate value", ex!.Message);
		}

		[Test]
		public void RealDelegate_SmuggledAsLinqArgument_Rejected()
		{
			// SIBLING 逃脱链（2026-10-23 实弹确认）：真委托经收委托的 API（Select/Sort/
			// AddListener…）走私执行——实参装配位（EvaluateMethodCall）直接拒绝真委托
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
using System.Linq;
var cap = new List<System.Func<string, object>>() { x => x };
return new List<string>() { ""a"" }.Select(cap[0]).ToList().Count;"));
			StringAssert.Contains("Passing as an argument", ex!.Message);
			StringAssert.Contains("not allowed in UCMD", ex!.Message);
		}

		[Test]
		public void RealDelegate_MemberWrite_Rejected()
		{
			// 事件订阅的底座：真委托写入对象成员（含委托字段）一律拒绝
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var sink = new ForgeSink();
var cap = new List<System.Func<string, object>>() { x => x };
sink.Sink = cap[0];
return 1;"));
			StringAssert.Contains("Storing into an object member", ex!.Message);
		}

		#endregion

		#region 异常冒泡与生命周期闩锁

		[Test]
		public void ExceptionInLambdaBody_CaughtByScriptTryCatch()
		{
			var (program, errors) = AntlrDriver.Parse(@"
using System.Linq;
function int Boom(int n) {
    throw new System.Exception(""lambda-boom"");
}
try {
    var nums = new List<int>() { 7 };
    return nums.First(x => Boom(x) == 0);
} catch (System.Exception ex) {
    print(""caught:"" + ex.Message);
    return -1;
}");
			Assert.AreEqual(0, errors.Count);
			var executor = new Executor();
			var result = executor.Execute(program!);
			Assert.IsTrue(result.success, "lambda 体内异常应被脚本 try-catch 捕获");
			Assert.AreEqual(-1, result.result?.return_value);
			var hint = executor.LastContext?.RuntimeHints.Find(h => h.code == "EXCEPTION_CAUGHT");
			Assert.IsNotNull(hint, "被捕获异常应产生 EXCEPTION_CAUGHT 运行期 hint");
		}

		[Test]
		public void Lambda_AfterScriptCompletion_FailsCleanly()
		{
			// 生命周期闩锁：惰性 IEnumerable 经对象字段逃逸脚本，Execute 结束后枚举 →
			// 干净报错而不是未定义行为（文档化的"不外逃"边界，防组件字段晚枚举漏网）。
			// 返回边界上的实体化（NU-100）只走字典/列表/数组、不进 POCO——这条路径故意绕开它
			var (program, errors) = AntlrDriver.Parse(@"
using System.Linq;
var nums = new List<int>() { 1, 2, 3 };
var holder = new LazyHolder();
holder.Items = nums.Where(x => x > 1);
return holder;");
			Assert.AreEqual(0, errors.Count);
			var executor = new Executor();
			var result = executor.Execute(program!);
			Assert.IsTrue(result.success);

			var holder = (LazyHolder)result.result!.return_value!;
			var lazy = holder.Items!;
			var ex = Assert.Throws<ScriptRuntimeException>(() => lazy.Count());
			StringAssert.Contains("after script execution completed", ex!.Message);
		}

		[Test]
		public void MixedKeyOrderBy_FailsWithComparableGuidance()
		{
			// 泛型回填 TKey=object：混合键类型在 Comparer<object>.Default 处按 C# 语义失败
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
using System.Linq;
var mixed = new List<object>() { 1, ""a"" };
return mixed.OrderBy(v => v).First();"));
			StringAssert.IsMatch("IComparable|CompareTo|String", ex!.Message);
		}

		#endregion

		#region 安全检查

		[Test]
		public void SafetyChecker_ForbiddenTypeInLambdaBody_Rejected()
		{
			// lambda 体是普通表达式子树：静态黑名单递归覆盖（无需额外机制）
			var (program, errors) = AntlrDriver.Parse(
				"var f = x => new StreamReader(\"a\");");
			Assert.AreEqual(0, errors.Count);
			var checker = new SafetyChecker();
			Assert.Throws<ScriptSafetyException>(() => checker.Check(program!));
		}

		#endregion

		#region NU-14 白名单 arity 全幅（T4 生成适配器，.NET BCL 至 T16）

		[Test]
		public void TypedFunc_Arity1To16_ArgumentsArriveIntact()
		{
			// 逐 arity 求和：任何位置的传参错位/丢失都会破坏 n(n+1)/2——
			// 这正是 T4 扇出要杜绝的"索引滑位编译不可见、运行静默错传参"错型
			for (var n = 1; n <= 16; n++)
			{
				var ts = string.Join(",", Enumerable.Repeat("int", n));
				var ps = string.Join(",", Enumerable.Range(1, n).Select(i => "x" + i));
				var sum = string.Join("+", Enumerable.Range(1, n).Select(i => "x" + i));
				var callArgs = string.Join(",", Enumerable.Range(1, n));
				var result = _testHelper.ExecuteScript(
					$"System.Func<{ts},int> f = ({ps}) => {sum};\nreturn f({callArgs});");
				Assert.AreEqual(n * (n + 1) / 2, result, $"Func arity {n} 传参必须逐位正确");
			}
		}

		[Test]
		public void TypedAction_Arity1To16_InvokesWithSideEffect()
		{
			for (var n = 1; n <= 16; n++)
			{
				var ts = string.Join(",", Enumerable.Repeat("int", n));
				var ps = string.Join(",", Enumerable.Range(1, n).Select(i => "x" + i));
				var callArgs = string.Join(",", Enumerable.Range(1, n));
				var result = _testHelper.ExecuteScript(
					$"var hits = 0;\nSystem.Action<{ts}> a = ({ps}) => {{ hits = hits + 1; }};\na({callArgs});\nreturn hits;");
				Assert.AreEqual(1, result, $"Action arity {n} 应被调用一次");
			}
		}

		[Test]
		public void TypedFunc_ArityMismatch_ReportsBothCounts()
		{
			// arity 失配守卫（与白名单裁决互补）：报错必须带两侧计数
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
				"System.Func<int,int,int,int> f = (a, b) => a + b;\nreturn f(1,2);"));
			StringAssert.Contains("2 parameter(s)", ex.Message);
			StringAssert.Contains("expects 3", ex.Message);
		}

		#endregion
	}
}
