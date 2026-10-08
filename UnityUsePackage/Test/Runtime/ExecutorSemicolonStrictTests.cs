using NUnit.Framework;
using UnityUse.ScriptExecutor.Antlr;

namespace UnityUse.Test
{
	/// <summary>
	/// 严格分号模式测试（2026-10，breaking change）。
	///
	/// 机制：语句必须以 ';' 结束（using/break/continue/return/throw 与 for 头第二分号
	/// 的旧 SEMI? 宽容已移除）；块结构语句（if/while/for/foreach/函数体）由 {} 界定，
	/// 不需要分号；运算符/点/逗号/开括号结尾的行是续行（换行本就是词法空白）。
	/// 缺分号的报错由 AntlrDriver 的补分号重解析诊断器生成：解析失败时按换行启发式
	/// 补 ';' 重试，补后 100% 干净 ⇒ 定向 "Expected ';'" 报错（位置=下一 token，
	/// CS1002 风格）；否则保留原始错误——缺分号与其他语法错误可区分。
	///
	/// 背景（设计决定取代"修 ASI 对点分类型失效"方向）：旧容错推断存在全局失效缺陷
	/// （点分类型 token 出现后整个脚本的无分号终止失效并级联报错），与其修补边界
	/// 不如严格执行——对 agent 用户零成本（C# 模式本就写分号）。
	/// </summary>
	[TestFixture]
	public class ExecutorSemicolonStrictTests
	{
		// ── 严格性：缺分号必须报错（诊断器给出定向消息）──

		[Test]
		public void MissingSemi_TwoVarDecls_ReportsExpectedSemiAtNextToken()
		{
			var (_, errors) = AntlrDriver.Parse("var a = 1\nvar b = 2");
			Assert.IsNotEmpty(errors);
			Assert.AreEqual(2, errors.Count, "两个缺失点各报一处（或至少首错）: " + string.Join(" | ", errors));
			Assert.AreEqual(2, errors[0].Line, "首错位置在缺失处（下一 token 所在行）");
			StringAssert.Contains("Expected ';'", errors[0].Message);
			StringAssert.Contains("UCMD requires semicolons", errors[0].Message);
		}

		[Test]
		public void MissingSemi_LogPairs_ReportsAtSecondLog()
		{
			var (_, errors) = AntlrDriver.Parse("log(\"x\")\nlog(\"y\")");
			Assert.IsNotEmpty(errors);
			Assert.AreEqual(2, errors[0].Line, "在第二个 log 处报 expected ';'");
			StringAssert.Contains("Expected ';'", errors[0].Message);
		}

		[Test]
		public void MissingSemi_ReturnAtEof_ReportsExpectedSemi()
		{
			// 旧宽容面（returnStatement SEMI?）已移除：EOF 前的 return 也要分号
			var (_, errors) = AntlrDriver.Parse("var t = 1;\nreturn t");
			Assert.IsNotEmpty(errors);
			StringAssert.Contains("Expected ';'", errors[0].Message);
		}

		[Test]
		public void MissingSemi_DottedTypeStatement_ReportsExpectedSemi()
		{
			// 本轮核心场景：点分类型语句缺分号 → 定向报错（此前是跨行级联误诊）
			var (_, errors) = AntlrDriver.Parse(
				"var go = GameObject.Find(\"Canvas/HudRoot/HeaderPanel/TextSpecies\")\n" +
				"var v1 = go.GetComponent(TMPro.TMP_Text)");
			Assert.IsNotEmpty(errors);
			Assert.AreEqual(2, errors[0].Line);
			StringAssert.Contains("Expected ';'", errors[0].Message);
			StringAssert.Contains("UCMD requires semicolons", errors[0].Message);
		}

		// ── 正确性：全分号 + 续行保持工作 ──

		[Test]
		public void AllSemis_DottedType_ParsesClean()
		{
			var (program, errors) = AntlrDriver.Parse(
				"var go = GameObject.Find(\"Canvas/HudRoot/HeaderPanel/TextSpecies\");\n" +
				"var v1 = go.GetComponent(TMPro.TMP_Text);\n" +
				"log(\"M1: \" + v1.text);");
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		[Test]
		public void OperatorAtLineEnd_ContinuesExpression()
		{
			// 运算符跨行续延保留：行尾运算符 → 一个表达式
			var (program, errors) = AntlrDriver.Parse("var t = 1 +\n2;\nreturn t;");
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		[Test]
		public void MemberChainAcrossLines_ParsesClean()
		{
			var (program, errors) = AntlrDriver.Parse(
				"var sb = new System.Text.StringBuilder();\n" +
				"sb.Append(\"a\")\n" +
				"  .Append(\"b\")\n" +
				"  .Append(\"c\");\n" +
				"return sb.ToString();");
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		[Test]
		public void SingleStatementBody_WithoutBraces_ParsesClean()
		{
			// 控制头行尾 ')' 后跟单语句体：不需要分号（C# 语义）
			var (program, errors) = AntlrDriver.Parse(
				"var t = 0;\n" +
				"for (var i = 0; i < 3; i++)\n" +
				"    t += i;\n" +
				"if (t > 0)\n" +
				"    return t;\n" +
				"return -1;");
			Assert.IsEmpty(errors, string.Join(" | ", errors));
			Assert.IsNotNull(program);
		}

		// ── 可诊断性：缺分号 vs 其他语法错误可区分 ──

		[Test]
		public void OtherSyntaxError_NotDiagnosedAsMissingSemi()
		{
			// 真语法错误（var 无声明符）：补分号救不了 → 保留原始报错（无 UCMD 分号提示）
			var (_, errors) = AntlrDriver.Parse("var = 1;\nvar y = 2;");
			Assert.IsNotEmpty(errors);
			foreach (var e in errors)
				StringAssert.DoesNotContain("UCMD requires semicolons", e.Message);
		}
	}
}
