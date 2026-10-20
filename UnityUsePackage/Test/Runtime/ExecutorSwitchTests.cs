#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// switch 语句真语义（2026-10 新增；此前为不支持——LLM 高频生成，safety 文档专门疏导）：
	/// - 按节顺序求值 case 标签（非常量 case 可用——解释器天然支持，比 C# 常量限制宽松）
	/// - UnityEquals 对比（字符串/枚举/数值跨类型与 == 同语义）；无匹配走 default，都没有则穿透出
	/// - 节尾语义（半严格，2026-10 同批次收紧）：非末节必须显式 break/return/throw/continue
	///   收尾（解析期校验——C 风格级联写法此前静默少执行）；末节隐式退出（穿透无处可去，无害）
	/// - break 被消化（循环内 switch 的 break 只退 switch）；continue/return 照常外抛
	/// - 每节独立作用域（C# 全节共享一个作用域，UCMD 分节隔离）
	/// </summary>
	[TestFixture]
	public class ExecutorSwitchTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region 节尾半严格（2026-10 收紧）

		[Test]
		public void Switch_CascadeStyle_NonFinalSectionWithoutTerminator_IsParseError()
		{
			// C 风格级联：此前静默少执行（case 2/1 的体永不运行、无报错）——现在解析期拒绝，
			// 错误文案教学（加 break 或逐 case 显式调用）。TestHelper 对解析错误走 Assert.Fail
			var ex = Assert.Throws<NUnit.Framework.AssertionException>(() => _testHelper.ExecuteScript(@"
switch (level) {
    case 3: EnableShadows();
    case 2: EnablePostFX();
    case 1: EnableAA();
}
return 1;"));
			StringAssert.Contains("must end with 'break;'", ex!.Message);
			StringAssert.Contains("fallthrough", ex!.Message);
		}

		[Test]
		public void Switch_NonFinalDefault_WithoutTerminator_IsParseError()
		{
			// 规则按位置不按标签：非末位的 default 同样要终结符
			var ex = Assert.Throws<NUnit.Framework.AssertionException>(() => _testHelper.ExecuteScript(@"
switch (mode) {
    default: print(""zero"");
    case 1: print(""one"");
        break;
}
return 1;"));
			StringAssert.Contains("must end with 'break;'", ex!.Message);
		}

		[Test]
		public void Switch_FinalSection_ImplicitExit_Allowed()
		{
			// 末节（含 default 在末位）无需 break——隐式退出无害（Go/Swift 同款宽松）
			var result = _testHelper.ExecuteScript(@"
var mode = 7;
var hit = ""none"";
switch (mode) {
    case 1:
        hit = ""one"";
        break;
    default:
        hit = ""other"";
}
return hit;");
			Assert.AreEqual("other", result);
		}

		[Test]
		public void Switch_TrailingBlock_UnwrapsToBreak()
		{
			// 尾部裸块解包一层：末句是 break 即满足（continue/return/throw 同理）
			var result = _testHelper.ExecuteScript(@"
var mode = 1;
var count = 0;
switch (mode) {
    case 1:
        foreach (var i in new int[2]) {
            count = count + 1;
        }
        break;
    default:
        count = 99;
}
return count;");
			Assert.AreEqual(2, result);
		}

		#endregion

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
		public void Switch_ExplicitBreaks_NoFallthrough()
		{
			// 无 fallthrough 的回归钉：各节显式 break 收尾，匹配节之后不串节。
			// （2026-10 半严格批次前的旧形态"非末节缺 break 依赖隐式退出"已是解析错误，
			// 见 Switch_CascadeStyle_*；隐式退出只剩末节合法，见 Switch_FinalSection_*）
			var result = _testHelper.ExecuteScript(@"
var log = new List<string>();
switch (1) {
    case 1: log.Add(""one"");
        break;
    case 2: log.Add(""two"");
        break;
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
