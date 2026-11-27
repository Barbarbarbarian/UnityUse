#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>测试用：白名单外的委托类型（纯函数 DescribeMissingInstanceMethod 的输入）。</summary>
	public delegate TResult OutOfWhitelistMapper<T, TResult>(T input);

	/// <summary>测试用：带泛型实例方法的宿主类型——形参分别是白名单内/外的委托。</summary>
	public sealed class GenericHost<T>
	{
		public List<TResult> Map<TResult>(Converter<T, TResult> mapper) => new List<TResult>();
		public List<TResult> Map<TResult>(Func<T, TResult> mapper) => new List<TResult>();
		public List<TResult> MapForeign<TResult>(OutOfWhitelistMapper<T, TResult> mapper) => new List<TResult>();
	}

	/// <summary>
	/// Converter&lt;T,TResult&gt; 进 lambda 白名单 + 实例侧泛型方法的定向指引（NU-92）。
	///
	/// 背景：List&lt;T&gt;.ConvertAll&lt;TOutput&gt;(Converter&lt;T,TOutput&gt;) 是最常见的泛型实例方法。
	/// 此前两道门都过不去——无显式类型实参时方法解析直接跳过它（IsUnclosableGeneric），报通用的
	/// "check the method name spelling"；写了 &lt;T&gt; 又卡在 Converter 不在白名单。
	/// 现在：白名单收 Converter（计算型 BCL 委托，与 Func 同族）；裸调用给出定向文案。
	/// 范围：只支持显式类型实参形态——UCMD 不为泛型实例方法推断类型实参。
	/// </summary>
	[TestFixture]
	public class ExecutorConverterLambdaTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		// ── ConvertAll：显式类型实参 + lambda ──

		[Test]
		public void ConvertAll_ReferenceResult_ListOfConvertedValues()
		{
			var result = _testHelper.ExecuteScript(@"
var paths = new List<string> { ""a/b.txt"", ""c/d.txt"" };
return paths.ConvertAll<string>(p => System.IO.Path.GetFileName(p));");

			var names = (List<string>)result!;
			CollectionAssert.AreEqual(new[] { "b.txt", "d.txt" }, names);
		}

		[Test]
		public void ConvertAll_ValueResult_ElementTypeIsTheTypeArgument()
		{
			var result = _testHelper.ExecuteScript(@"
var paths = new List<string> { ""a"", ""bb"", ""ccc"" };
return paths.ConvertAll<int>(p => p.Length);");

			var lengths = (List<int>)result!;
			CollectionAssert.AreEqual(new[] { 1, 2, 3 }, lengths);
		}

		[Test]
		public void ConvertAll_LambdaCapturesOuterVariable()
		{
			// 闭包经 Converter 适配器照常生效（与 Func 适配器同一条 InvokeBody 接缝）
			var result = _testHelper.ExecuteScript(@"
var prefix = "">"";
var paths = new List<string> { ""a"", ""b"" };
return paths.ConvertAll<string>(p => prefix + p);");

			var items = (List<string>)result!;
			CollectionAssert.AreEqual(new[] { ">a", ">b" }, items);
		}

		[Test]
		public void ConvertAll_LambdaBodyException_AbortsAtTheCallStatement()
		{
			// 体内异常经 List<T>.ConvertAll 的同步回调原样上抛，停在外层调用语句上（行号=调用所在行）
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var paths = new List<string> { ""a"" };
return paths.ConvertAll<string>(p => p.Substring(99));"));

			Assert.AreEqual(3, ex!.Line, "调用语句所在行");
			StringAssert.Contains("startIndex", ex.Message);
		}

		[Test]
		public void TypedVariable_WithConverterType_AcceptsLambdaAndInvokes()
		{
			// 类型化变量持有惰性令牌：声明处只校验委托形状——此前在 Converter 这里报
			// "Cannot convert script lambda to delegate type 'Converter`2'"
			var result = _testHelper.ExecuteScript(@"
System.Converter<string, int> c = s => s.Length;
return c(""abc"");");

			Assert.AreEqual(3, result);
		}

		// ── 白名单边界：只多了 Converter，别的一律没松 ──

		[Test]
		public void Whitelist_ContainsConverter_AndNothingElseChanged()
		{
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Converter<string, int>)));
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Converter<int, int>)));
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Func<int, bool>)));
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Action)));
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Predicate<int>)));
			Assert.IsTrue(ScriptLambda.IsWhitelistedDelegate(typeof(Comparison<int>)));

			Assert.IsFalse(ScriptLambda.IsWhitelistedDelegate(typeof(OutOfWhitelistMapper<int, int>)),
				"自定义委托仍不在名单");
			Assert.IsFalse(ScriptLambda.IsWhitelistedDelegate(typeof(UnityEngine.Events.UnityAction)),
				"事件委托仍不在名单（\"不做回调存储\"边界不变）");
			Assert.IsFalse(ScriptLambda.IsWhitelistedDelegate(typeof(int)), "非委托类型");
		}

		// ── 裸调用（无显式类型实参）：定向文案 + 位置 ──

		[Test]
		public void BareGenericInstanceMethod_GuidanceNamesSignatureAndExplicitTypeArgument()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var paths = new List<string> { ""a/b.txt"" };
var r = paths.ConvertAll(p => System.IO.Path.GetFileName(p));
return r;"));

			StringAssert.Contains("'ConvertAll' is a generic method", ex!.Message);
			StringAssert.Contains("ConvertAll<TOutput>(Converter<String, TOutput>)", ex.Message);
			StringAssert.Contains("does not infer type arguments for generic instance methods", ex.Message);
			StringAssert.Contains("ConvertAll<ConcreteType>", ex.Message);
			StringAssert.DoesNotContain("check the method name spelling", ex.Message, "不再引向拼写/参数个数");
			StringAssert.DoesNotContain("cannot take a lambda", ex.Message, "Converter 已在白名单");
			Assert.AreEqual(3, ex.Line, "裸调用没有位置的缺陷一并修：位置=调用所在行");
		}

		[Test]
		public void PositionlessRuntimeError_FallsBackToCurrentStatement()
		{
			// 反射层抛出的 SRE 不带行列，此前原样报 line/column -1——agent 拿不到任何定位
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var o = new object();
o.Foobar(1);
return 1;"));

			Assert.AreEqual(3, ex!.Line, "当前语句（调用所在行）");
			Assert.AreEqual(1, ex.Column);
			StringAssert.StartsWith("Method not found: Object.Foobar(1 args).", ex.Message);
		}

		// ── 纯函数：实例方法"找不到"的文案 ──

		private static ScriptLambda LambdaToken()
		{
			// 求值一个 lambda 表达式即得到令牌（脚本结束后只是不可再调用，作为"实参是脚本 lambda"
			// 的标记传入纯函数足够）
			return (ScriptLambda)new TestHelper().ExecuteScript("x => x;")!;
		}

		[Test]
		public void Describe_NonGenericTypeMissingMethod_KeepsBaselineText()
		{
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(object), "Foobar", 1, new object[] { 1 }, null);

			StringAssert.StartsWith("Method not found: Object.Foobar(1 args).", message);
			StringAssert.Contains("check the method name spelling and argument count", message);
		}

		[Test]
		public void Describe_GenericMethodWithoutTypeArgument_SaysSo()
		{
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(List<string>), "ConvertAll", 1, new object[] { LambdaToken() }, null);

			StringAssert.Contains("'ConvertAll' is a generic method: ConvertAll<TOutput>(Converter<String, TOutput>).", message);
			StringAssert.Contains("pass them explicitly (e.g. ConvertAll<ConcreteType>(...))", message);
		}

		[Test]
		public void Describe_GenericMethodWithTypeArgument_OmitsTheInferenceAdvice()
		{
			// 类型实参已经写了还找不到——问题不在推断，不再多话
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(List<string>), "ConvertAll", 1, new object[] { LambdaToken() }, "string");

			StringAssert.Contains("'ConvertAll' is a generic method", message);
			StringAssert.DoesNotContain("does not infer type arguments", message);
		}

		[Test]
		public void Describe_DelegateOutsideWhitelist_SaysTheLambdaCannotBePassed()
		{
			// 写对了类型实参也过不了参数转换——文案把话说全并指路
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(GenericHost<string>), "MapForeign", 1, new object[] { LambdaToken() }, null);

			StringAssert.Contains("its parameter is a OutOfWhitelistMapper<String, TResult> delegate", message);
			StringAssert.Contains("cannot take a lambda even with the type argument given", message);
			StringAssert.Contains("Select(...).ToList()", message);
		}

		[Test]
		public void Describe_MultipleGenericOverloads_ListsEverySignature()
		{
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(GenericHost<string>), "Map", 1, new object[] { LambdaToken() }, null);

			// 同名的两个泛型重载都列出（委托类型不同）；名字只是前缀的 MapForeign 不计入
			StringAssert.Contains(
				"'Map' is a generic method: Map<TResult>(Converter<String, TResult>); Map<TResult>(Func<String, TResult>).",
				message);
			StringAssert.DoesNotContain("MapForeign", message);
		}

		[Test]
		public void Describe_ArityMismatch_StillNamesTheGenericSignature()
		{
			// ConvertAll 只收 1 个实参；传 2 个时三遍匹配同样落空——文案仍指向签名本身
			var message = ReflectionHelper.DescribeMissingInstanceMethod(
				typeof(List<string>), "ConvertAll", 2, new object[] { LambdaToken(), 1 }, "string");

			Assert.AreEqual("Method not found: List`1.ConvertAll(2 args) — 'ConvertAll' is a generic method: " +
				"ConvertAll<TOutput>(Converter<String, TOutput>).", message);
		}
	}
}
