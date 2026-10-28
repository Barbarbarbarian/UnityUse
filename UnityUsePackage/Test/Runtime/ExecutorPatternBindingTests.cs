#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 模式绑定（2026-10 批次）：is 声明模式 + switch 类型模式/when 守卫。
	/// 语义要点：is 总是绑定（未命中绑 null——取反早返回惯用法直接工作）；
	/// switch 模式命中才绑定（只有命中节执行，无确定赋值困境）；绑定走
	/// BindPatternVariable（declare-or-assign，循环内重复求值安全）；
	/// 绑定变量带 T 类型（赋值检查与 var 绑定同规则）。
	/// </summary>
	[TestFixture]
	public class ExecutorPatternBindingTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region is 声明模式

		[Test]
		public void IsPattern_MatchBindsValue()
		{
			var probe = new UnityEngine.GameObject("pat_match");
			try
			{
				var result = _testHelper.ExecuteScript(
					"var go = GameObject.Find(\"pat_match\");\n" +
					"if (go is UnityEngine.GameObject g) { return g.name; }\n" +
					"return \"no\";");
				Assert.AreEqual("pat_match", result);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		[Test]
		public void IsPattern_MismatchBindsTypedNull()
		{
			// 总是绑定：未命中绑 null（类型 T）——未命中分支可安全引用（值为 null）
			var probe = new UnityEngine.GameObject("pat_miss");
			try
			{
				var result = _testHelper.ExecuteScript(
					"var go = GameObject.Find(\"pat_miss\");\n" +
					"if (!(go is UnityEngine.Light l)) { return l == null; }\n" +
					"return false;");
				Assert.AreEqual(true, result);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		[Test]
		public void IsPattern_EarlyReturnIdiom_Works()
		{
			// C# 高频惯用法：取反早返回后直接用变量——解释器无确定赋值分析，
			// 总是绑定让它工作（未命中路径 l 是类型化 null）
			var probe = new UnityEngine.GameObject("pat_early");
			try
			{
				var result = _testHelper.ExecuteScript(
					"var go = GameObject.Find(\"pat_early\");\n" +
					"if (!(go is UnityEngine.Light l)) return \"early-out=\" + (l == null);\n" +
					"return \"never\";");
				Assert.AreEqual("early-out=True", result);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		[Test]
		public void IsPattern_BoundVariable_TypeChecked()
		{
			// 模式绑定带 T 类型：同型重赋合法，跨型赋值与 var 绑定同判拒绝
			var probe = new UnityEngine.GameObject("pat_type");
			try
			{
				var ok = _testHelper.ExecuteScript(
					"var a = new UnityEngine.GameObject(\"pat_type_b\");\n" +
					"a is UnityEngine.GameObject g;\n" +
					"g = new UnityEngine.GameObject(\"pat_type_c\");\n" +
					"return g != null;");
				UnityEngine.Object.DestroyImmediate(UnityEngine.GameObject.Find("pat_type_b"));
				UnityEngine.Object.DestroyImmediate(UnityEngine.GameObject.Find("pat_type_c"));
				Assert.AreEqual(true, ok);

				var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
					"var a = new UnityEngine.GameObject(\"pat_type_d\");\n" +
					"a is UnityEngine.GameObject g;\n" +
					"g = \"str\";"));
				UnityEngine.Object.DestroyImmediate(UnityEngine.GameObject.Find("pat_type_d"));
				StringAssert.Contains("'String' to 'GameObject'", ex!.Message);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		[Test]
		public void IsPattern_LoopRebind_Safe()
		{
			// declare-or-assign：循环内重复求值不得撞"already declared"
			var result = _testHelper.ExecuteScript(@"
var total = 0;
for (var i = 0; i < 3; i++) {
    var n = i as object;
    if (n is int v) { total += v; }
}
return total;");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void IsPattern_ForbiddenType_StaticReject()
		{
			// 声明模式的类型名与 cast 目标同判（无绑定的 is T 保持既有行为）。
			// TestHelper 直连 Executor 不走 SafetyChecker——静态拒绝在此单元级断言
			var ex = Assert.Throws<ScriptSafetyException>(() => RunSafetyCheck(
				"var o = new object(); o is System.Diagnostics.Process p;"));
			StringAssert.Contains("not allowed in a pattern", ex!.Message);
			// 无绑定形态保持既有行为（只读类型测试，静态不拦）
			Assert.DoesNotThrow(() => RunSafetyCheck(
				"var o = new object(); o is System.Diagnostics.Process;"));
		}

		#endregion

		#region switch 类型模式

		[Test]
		public void SwitchPattern_TypeMatchBindsInSection()
		{
			var probe = new UnityEngine.GameObject("pat_sw");
			try
			{
				var result = _testHelper.ExecuteScript(
					"var go = GameObject.Find(\"pat_sw\");\n" +
					"switch (go) {\n" +
					"    case UnityEngine.Light l: return \"light\";\n" +
					"    case UnityEngine.GameObject g: return \"go=\" + g.name;\n" +
					"    default: return \"other\";\n" +
					"}");
				Assert.AreEqual("go=pat_sw", result);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		[Test]
		public void SwitchPattern_WhenGuard_UsesBinding()
		{
			// 守卫内可用绑定变量（C# 语义 case int i when i > 0）；守卫假继续扫后续标签
			var result = _testHelper.ExecuteScript(@"
var val = ""hello"" as object;
switch (val) {
    case int n when n > 100: return ""big-int"";
    case string s when s.Length > 3: return ""long-str="" + s;
    case string s: return ""str"";
    default: return ""other"";
}");
			Assert.AreEqual("long-str=hello", result);
		}

		[Test]
		public void SwitchPattern_WhenFalse_FallsToNextLabel()
		{
			var result = _testHelper.ExecuteScript(@"
var val = ""ab"" as object;
switch (val) {
    case string s when s.Length > 3: return ""long"";
    case string s: return ""short="" + s;
    default: return ""other"";
}");
			Assert.AreEqual("short=ab", result);
		}

		[Test]
		public void SwitchPattern_NullScrutinee_SkipsPatterns_HitsCaseNull()
		{
			// null 不匹配任何类型模式（value==null continue）；case null: 走既有非常量 case
			var result = _testHelper.ExecuteScript(@"
var val = null;
switch (val) {
    case int n: return ""int"";
    case null: return ""null-hit"";
    default: return ""other"";
}");
			Assert.AreEqual("null-hit", result);
		}

		[Test]
		public void SwitchPattern_ForbiddenType_StaticReject()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() => RunSafetyCheck(
				"var o = new object();\n" +
				"switch (o) { case System.Diagnostics.Process p: return 1; default: return 2; }"));
			StringAssert.Contains("not allowed in a pattern", ex!.Message);
		}

		/// <summary>解析 + SafetyChecker 单元级执行（TestHelper 不走静态检查）。</summary>
		private static void RunSafetyCheck(string source)
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			Assert.IsEmpty(errors);
			new SafetyChecker().Check(program!);
		}

		#endregion


		[Test]
		public void WhenStaysIdentifier_DeclaratorNamedWhen()
		{
			// when 是上下文关键字：`case GameObject when:` 里 when 是声明符（后随 ':' 不是
			// 子句）——绑定以 when 为名生效。C# 里此形态是 CS0136 遮蔽错；UCMD 定义为
			// 当前作用域 declare-or-assign 绑定（外层同名变量被覆写）
			var probe = new UnityEngine.GameObject("pat_when");
			try
			{
				var result = _testHelper.ExecuteScript(
					"var go = GameObject.Find(\"pat_when\");\n" +
					"switch (go) { case UnityEngine.GameObject when: return \"v=\" + when.name; default: return \"x\"; }");
				Assert.AreEqual("v=pat_when", result);
			}
			finally { UnityEngine.Object.DestroyImmediate(probe); }
		}

		#region T2：switch 表达式与语句体 lambda（2026-10）

		[Test]
		public void SwitchExpr_ConstantTypeDiscardArms()
		{
			var result = _testHelper.ExecuteScript(@"
var a = 2 switch { 1 => ""one"", 2 => ""two"", _ => ""other"" };
var b = ""hello"" switch { string s => s.Length, _ => 0 };
var c = 9 switch { _ => ""discard"" };
return a + ""|"" + b + ""|"" + c;");
			Assert.AreEqual("two|5|discard", result);
		}

		[Test]
		public void SwitchExpr_WhenGuard_UsesBinding()
		{
			var result = _testHelper.ExecuteScript(@"
var v = ""ab"" as object;
return v switch { string s when s.Length > 3 => ""long"", string s => ""short="" + s, _ => ""other"" };");
			Assert.AreEqual("short=ab", result);
		}

		[Test]
		public void SwitchExpr_NoArmMatch_ThrowsWithDiscardAdvice()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
				"return 5 switch { 1 => \"a\" };"));
			StringAssert.Contains("discard fallback arm", ex!.Message);
		}

		[Test]
		public void SwitchExpr_NullScrutinee_ConstantNullArm()
		{
			var result = _testHelper.ExecuteScript(
				"var o = null; return o switch { null => \"is-null\", _ => \"other\" };");
			Assert.AreEqual("is-null", result);
		}

		[Test]
		public void StatementLambda_ReturnsValue_And_VoidSideEffect()
		{
			var result = _testHelper.ExecuteScript(@"
var counter = 0;
var double = (n) => { var r = n * 2; return r; };
var bump = () => { counter = counter + 1; };
bump();
bump();
return double(21) + counter;");
			Assert.AreEqual(44, result);
		}

		[Test]
		public void StatementLambda_Closure_And_LinqPredicate()
		{
			// 闭包双向可见（共享作用域字典模型）+ 语句体谓词进 LINQ 白名单漏斗
			var result = _testHelper.ExecuteScript(@"
using System.Linq;
var threshold = 3;
var nums = new List<int>() { 1, 2, 3, 4, 5 };
var picked = nums.Where(n => { if (n < threshold) { return false; } return true; }).ToList();
return picked.Count;");
			Assert.AreEqual(3, result);
		}

		#endregion
	}
}
