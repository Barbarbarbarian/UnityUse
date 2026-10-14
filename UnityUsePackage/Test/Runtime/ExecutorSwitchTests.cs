#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// switch 语句真语义（2026-10 新增；此前为不支持——LLM 高频生成，safety 文档专门疏导）：
	/// - 按节顺序求值 case 标签（非常量 case 可用——解释器天然支持，比 C# 常量限制宽松）
	/// - UnityEquals 对比（字符串/枚举/数值跨类型与 == 同语义）；无匹配走 default，都没有则穿透出
	/// - 节尾隐式 break（无 fallthrough；C# 要求显式 break，UCMD 宽松化）
	/// - break 被消化（循环内 switch 的 break 只退 switch）；continue/return 照常外抛
	/// - 每节独立作用域（C# 全节共享一个作用域，UCMD 分节隔离）
	/// </summary>
	[TestFixture]
	public class ExecutorSwitchTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Switch_IntCase_Matches()
		{
			var result = _testHelper.ExecuteScript(@"
var mode = 2;
switch (mode) {
    case 1: return ""one"";
    case 2: return ""two"";
    default: return ""other"";
}");
			Assert.AreEqual("two", result);
		}

		[Test]
		public void Switch_StringCase_Matches()
		{
			var result = _testHelper.ExecuteScript(@"
var msg = ""ready"";
switch (msg) {
    case ""idle"": return 0;
    case ""ready"": return 1;
    default: return -1;
}");
			Assert.AreEqual(1, result);
		}

		[Test]
		public void Switch_MultiLabelSection_SharesBody()
		{
			var result = _testHelper.ExecuteScript(@"
switch (3) {
    case 1:
    case 2:
    case 3: return ""low"";
    default: return ""high"";
}");
			Assert.AreEqual("low", result);
		}

		[Test]
		public void Switch_NoMatch_GoesDefault_OrFallsThrough()
		{
			Assert.AreEqual("def", _testHelper.ExecuteScript(
				"switch (99) { case 1: return \"a\"; default: return \"def\"; }"));
			// 无匹配无 default：穿透出 switch，继续执行后续语句（C# 语义）
			Assert.AreEqual("after", _testHelper.ExecuteScript(
				"switch (99) { case 1: return \"a\"; }\nreturn \"after\";"));
		}

		[Test]
		public void Switch_EnumCase_Matches()
		{
			var result = _testHelper.ExecuteScript(@"
var pt = PrimitiveType.Cube;
switch (pt) {
    case PrimitiveType.Sphere: return ""sphere"";
    case PrimitiveType.Cube: return ""cube"";
    default: return ""other"";
}");
			Assert.AreEqual("cube", result);
		}

		[Test]
		public void Switch_NonConstantCase_Lenient()
		{
			// case 表达式允许非常量（C# 要求常量——解释器宽松性，文档已写明）
			var result = _testHelper.ExecuteScript(
				"var target = 7;\nswitch (7) { case target: return \"hit\"; default: return \"miss\"; }");
			Assert.AreEqual("hit", result);
		}

		[Test]
		public void Switch_ImplicitBreak_NoFallthrough()
		{
			// 节尾隐式 break：漏写 break 不 fallthrough（静默串节比隐式退出危险）
			var result = _testHelper.ExecuteScript(@"
var log = new List<string>();
switch (1) {
    case 1: log.Add(""one"");
    case 2: log.Add(""two"");
}
return string.Join("","", log);");
			Assert.AreEqual("one", result);
		}

		[Test]
		public void Switch_BreakExitsSwitchNotLoop()
		{
			var result = _testHelper.ExecuteScript(@"
var hits = 0;
foreach (var i in new int[] { 1, 2, 3 }) {
    switch (i) {
        case 2: break;          // 只退 switch，循环继续
        default: hits = hits + 1; break;
    }
}
return hits;");
			Assert.AreEqual(2, result);
		}

		[Test]
		public void Switch_ContinuePropagatesToLoop()
		{
			var result = _testHelper.ExecuteScript(@"
var total = 0;
foreach (var i in new int[] { 1, 2, 3 }) {
    switch (i) {
        case 2: continue;       // 回到 foreach
    }
    total = total + i;          // case 2 跳过此行
}
return total;");
			Assert.AreEqual(4, result);
		}

		[Test]
		public void Switch_SectionScope_Isolated()
		{
			// 分节作用域隔离：一节声明的变量不泄漏到另一节（C# 共享作用域，UCMD 更安全）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"switch (1) { case 1: var local = 5; break; case 2: break; }\nreturn local;"));
			StringAssert.Contains("local", ex!.Message);
		}

		[Test]
		public void Switch_NestedSwitch_Works()
		{
			var result = _testHelper.ExecuteScript(@"
switch (1) {
    case 1:
        switch (2) { case 2: return ""inner""; }
        return ""outer-only"";
}");
			Assert.AreEqual("inner", result);
		}

		[Test]
		public void Switch_NumericCrossType_CaseMatchesLikeEquals()
		{
			// UnityEquals 数值跨类型（32f == 32 为 true 的同一语义）
			var result = _testHelper.ExecuteScript(
				"switch (32f) { case 32: return \"num-eq\"; default: return \"no\"; }");
			Assert.AreEqual("num-eq", result);
		}
	}
}
