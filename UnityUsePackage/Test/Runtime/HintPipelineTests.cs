using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// HintPipeline 统一出口策略（NU-115）：响应内 ×N 去重、会话级抑制（包侧静态表，
	/// 域重载即清零——测试用 StateOverrideForTest 隔离）、类别排序、每响应上限。
	/// 会话级抑制是基准实测的痛点主体：82% 的 hint 字节来自 4 个 code 的跨调用重复
	///（HINT-GAMEOBJECT_FIND 系 39%、PARTIAL_RESULTS 21%、CODE_DUMPED 14%、
	/// SCRIPT_COPIED 7.5%）。
	/// </summary>
	[TestFixture]
	public class HintPipelineTests
	{
		[SetUp]
		public void SetUp() => HintPipeline.ResetSessionForTest();

		[TearDown]
		public void TearDown() => HintPipeline.ClearStateOverrideForTest();

		private static LlmHint Hint(string code, string message, string dedupKey = null)
		{
			return new LlmHint { code = code, message = message, suggestion = "s", dedupKey = dedupKey };
		}

		[Test]
		public void ResponseDedup_SameKey_MergesWithRepeatCount()
		{
			var hints = new List<LlmHint>
			{
				Hint(HintCodes.GameObjectFind, "Not found: \"A\"", "A"),
				Hint(HintCodes.GameObjectFind, "Not found: \"A\"", "A"),
				Hint(HintCodes.GameObjectFind, "Not found: \"A\"", "A"),
			};
			HintPipeline.Apply(hints);
			Assert.AreEqual(1, hints.Count, "同 (code+dedupKey) 合并为一条");
			Assert.AreEqual(HintCodes.GameObjectFind, hints[0].code);
			StringAssert.Contains("(x3 in this response)", hints[0].message);
			StringAssert.Contains("Not found: \"A\"", hints[0].message, "首次全文保留");
			Assert.AreEqual("s", hints[0].suggestion, "首次不抑制");
		}

		[Test]
		public void DifferentDedupKeys_StaySeparate()
		{
			var hints = new List<LlmHint>
			{
				Hint(HintCodes.GameObjectFind, "Not found: \"A\"", "A"),
				Hint(HintCodes.GameObjectFind, "Not found: \"B\"", "B"),
			};
			HintPipeline.Apply(hints);
			Assert.AreEqual(2, hints.Count, "不同查找目标不合并——各自首次都值得全文");
		}

		[Test]
		public void SessionSuppression_SecondResponse_ShortFormCodePreserved()
		{
			var first = new List<LlmHint> { Hint(HintCodes.PartialResults, "failed scripts are NOT rolled back...") };
			HintPipeline.Apply(first);
			Assert.AreEqual(1, first.Count);
			Assert.IsFalse(first[0].message.Contains("already reported"), "会话首次：全文");

			var second = new List<LlmHint> { Hint(HintCodes.PartialResults, "failed scripts are NOT rolled back...") };
			HintPipeline.Apply(second);
			Assert.AreEqual(1, second.Count, "不丢条目——消费者按 code 消费不受影响");
			Assert.AreEqual(HintCodes.PartialResults, second[0].code, "code 保留：按键消费的 agent 仍能看到");
			StringAssert.Contains("already reported", second[0].message, "短讯形态");
			StringAssert.Contains("2 time(s)", second[0].message, "会话累计次数");
			Assert.AreEqual("", second[0].suggestion, "建议不再重发——省的就是这块字节");
		}

		[Test]
		public void CategoryOrder_DiagnosticBeforeNotice_StableWithinCategory()
		{
			var hints = new List<LlmHint>
			{
				Hint(HintCodes.PartialResults, "notice first in input"),
				Hint(HintCodes.UnterminatedString, "diagnostic"),
				Hint(HintCodes.CodeDumpedToFile, "notice second"),
			};
			HintPipeline.Apply(hints);
			Assert.AreEqual(new[] { HintCodes.UnterminatedString, HintCodes.PartialResults, HintCodes.CodeDumpedToFile },
				hints.Select(h => h.code).ToArray(), "diagnostic 在前，同类保持进入序");
			Assert.AreEqual("diagnostic", hints[0].category);
			Assert.AreEqual("notice", hints[1].category);
		}

		[Test]
		public void ResponseCap_TruncationDisclosed()
		{
			var hints = Enumerable.Range(0, HintPipeline.MaxHintsPerResponse + 2)
				.Select(i => Hint("CUSTOM_" + i, "m")).ToList();
			HintPipeline.Apply(hints);
			Assert.AreEqual(HintPipeline.MaxHintsPerResponse + 1, hints.Count, "上限 + 1 条披露");
			Assert.AreEqual("HINTS_TRUNCATED", hints[^1].code);
			StringAssert.Contains("2 more hint(s)", hints[^1].message);
		}

		[Test]
		public void StructuredLineFields_PreservedThroughPipeline()
		{
			var hints = new List<LlmHint>
			{
				new LlmHint { code = HintCodes.ExceptionCaught, line = 12, line2 = 14, message = "exception caught at L12 handled by catch at L14: x" },
			};
			HintPipeline.Apply(hints);
			Assert.AreEqual(12, hints[0].line);
			Assert.AreEqual(14, hints[0].line2);
			Assert.AreEqual("result", hints[0].category, "EXCEPTION_CAUGHT 是结果上下文类");
		}
	}

	[TestFixture]
	public class ScriptRunnerHintChannelTests
	{
		[SetUp]
		public void SetUp() => HintPipeline.ResetSessionForTest();

		[TearDown]
		public void TearDown() => HintPipeline.ClearStateOverrideForTest();

		/// <summary>NU-115 Player/C# 宿主通道：ScriptRunner 直调（RuntimeCommands 的
		/// execute 走这条路径）此前完全丢弃 hints——现在 llm_hints 汇总并过策略。</summary>
		[Test]
		public void DoString_ResultCarriesHints_SessionSuppressed()
		{
			HintPipeline.ResetSessionForTest();
			var script = "var go = GameObject.Find(\"nu115_no_such_object\");\nreturn 1;";

			var first = ScriptRunner.DoString(script);
			Assert.IsTrue(first.success);
			Assert.IsNotEmpty(first.llm_hints, "ScriptRunner 直调也能拿到 hints");
			Assert.IsTrue(first.llm_hints.Any(h => h.code == HintCodes.GameObjectFind),
				"GAMEOBJECT_FIND（改名自 HINT-GAMEOBJECT_FIND）经运行期通道到达");

			var second = ScriptRunner.DoString(script);
			Assert.IsTrue(second.success);
			var repeated = second.llm_hints.FirstOrDefault(h => h.code == HintCodes.GameObjectFind);
			Assert.IsNotNull(repeated);
			StringAssert.Contains("already reported", repeated!.message, "第二次：会话级短讯");
			Assert.AreEqual("", repeated.suggestion);
		}
	}
}
