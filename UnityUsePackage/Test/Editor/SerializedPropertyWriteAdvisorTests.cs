#if UNITY_EDITOR
#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// NU-111 运行期归因 hint 的四象限测试（走 ScriptCommands.ExecuteCode 全链路——
	/// 含 HintPipeline.Apply 的 ×N 聚合与 line 字段）：
	/// 拒收（Enum+floatValue / Float+intValue）→ 带行号/路径/槽型的 hint；
	/// 兼容（Integer+intValue / Boolean+intValue / Boolean+boolValue / Enum+intValue）→ 零 hint；
	/// 同路径多次写 → 单条 ×2；不同路径 → 各自一条。
	/// 兼容矩阵本身由 SerializedPropertyCompatMatrixTests 锁定（含 intValue 写 Boolean
	/// 槽真实生效的隔离验证）。
	/// </summary>
	[TestFixture]
	public class SerializedPropertyWriteAdvisorTests
	{
		// 会话级抑制：断言全文的测试每个都是"会话首次"
		[SetUp]
		public void ResetHintSession()
		{
			HintPipeline.ResetSessionForTest();
			try { LogAssert.ignoreFailingMessages = true; }
			catch (System.InvalidOperationException) { /* 反射 runner 无 LogScope */ }
		}

		[TearDown]
		public void TearDown()
		{
			HintPipeline.ClearStateOverrideForTest();
			try { LogAssert.ignoreFailingMessages = false; }
			catch (System.InvalidOperationException) { }
		}

		private static string JsonStr(string s) =>
			"\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";

		private static ScriptCommands.ExecuteScriptResult Run(string code) =>
			ScriptCommands.ExecuteCode("{\"code\":" + JsonStr(code) + "}");

		private static List<LlmHint> MismatchHints(ScriptCommands.ExecuteScriptResult result) =>
			(result.llm_hints ?? new List<LlmHint>())
			.Where(h => h.code == HintCodes.RawSerializedPropertyTypeMismatch).ToList();

		[Test]
		public void EnumSlot_FloatValue_AttributedWithLineAndPath()
		{
			var result = Run(
				"var t = findType(\"UnityUse.Test.Editor.Nu111MatrixSo\");\n" +
				"var inst = ScriptableObject.CreateInstance(t);\n" +
				"var so = new SerializedObject(inst);\n" +
				"var p = so.FindProperty(\"slotEnum\");\n" +
				"p.floatValue = 3.25;\n" +
				"UnityEngine.Object.DestroyImmediate(inst);");

			Assert.IsTrue(result.success, "rejection is NOT a script error - the script must succeed");
			var hint = MismatchHints(result).SingleOrDefault();
			Assert.IsNotNull(hint, "expected exactly one RAW_SERIALIZEDPROPERTY_TYPE_MISMATCH hint");
			Assert.AreEqual(5, hint!.line, "hint line must point at the write (caller coordinates)");
			Assert.AreEqual("slotEnum|Enum|floatValue", hint.dedupKey);
			StringAssert.Contains("'floatValue =' on 'slotEnum'", hint.message);
			StringAssert.Contains("Enum", hint.message);
			StringAssert.Contains("NOT written", hint.message);
			StringAssert.Contains("intValue", hint.suggestion);
			Assert.AreEqual("diagnostic", hint.category);
			Assert.IsNotEmpty((result.data?.unity_console_errors ?? new List<string>())
				.Where(e => e.Contains("type is not a supported float value")),
				"Unity's own rejection error must also reach unity_console_errors");
		}

		[Test]
		public void FloatSlot_IntValue_Attributed()
		{
			var result = Run(
				"var t = findType(\"UnityUse.Test.Editor.Nu111MatrixSo\");\n" +
				"var inst = ScriptableObject.CreateInstance(t);\n" +
				"var so = new SerializedObject(inst);\n" +
				"var p = so.FindProperty(\"slotFloat\");\n" +
				"p.intValue = 7;\n" +
				"UnityEngine.Object.DestroyImmediate(inst);");

			Assert.IsTrue(result.success);
			var hint = MismatchHints(result).SingleOrDefault();
			Assert.IsNotNull(hint, "Float slot + intValue is the run3j-shaped mirror rejection");
			Assert.AreEqual(5, hint!.line);
			StringAssert.Contains("slotFloat", hint.message);
			StringAssert.Contains("Float", hint.message);
		}

		[Test]
		public void IntegerFamilyWrites_ProduceNoHint()
		{
			var result = Run(
				"var t = findType(\"UnityUse.Test.Editor.Nu111MatrixSo\");\n" +
				"var inst = ScriptableObject.CreateInstance(t);\n" +
				"var so = new SerializedObject(inst);\n" +
				"var pi = so.FindProperty(\"slotInteger\");\n" +
				"pi.intValue = 7;\n" +
				"var pb = so.FindProperty(\"slotBoolean\");\n" +
				"pb.intValue = 1;\n" +
				"pb.boolValue = true;\n" +
				"var pe = so.FindProperty(\"slotEnum\");\n" +
				"pe.intValue = 7;\n" +
				"UnityEngine.Object.DestroyImmediate(inst);");

			Assert.IsTrue(result.success);
			Assert.IsEmpty(MismatchHints(result),
				"integer-family writes on Integer/Boolean/Enum slots are compatible - no attribution hint " +
				"(intValue writes Boolean slots for real; verified isolated + matrix-locked)");
		}

		[Test]
		public void SamePathTwice_MergesWithCount()
		{
			var result = Run(
				"var t = findType(\"UnityUse.Test.Editor.Nu111MatrixSo\");\n" +
				"var inst = ScriptableObject.CreateInstance(t);\n" +
				"var so = new SerializedObject(inst);\n" +
				"var p = so.FindProperty(\"slotEnum\");\n" +
				"p.floatValue = 1.5;\n" +
				"p.floatValue = 2.5;\n" +
				"UnityEngine.Object.DestroyImmediate(inst);");

			Assert.IsTrue(result.success);
			var hint = MismatchHints(result).SingleOrDefault();
			Assert.IsNotNull(hint, "same-path writes merge into one entry");
			Assert.AreEqual(2, hint!.ResponseRepeatCount);
			StringAssert.Contains("(x2 in this response)", hint.message);
			Assert.AreEqual(5, hint.line, "first occurrence's line is kept");
		}

		[Test]
		public void DifferentPaths_EachAttributed()
		{
			var result = Run(
				"var t = findType(\"UnityUse.Test.Editor.Nu111MatrixSo\");\n" +
				"var inst = ScriptableObject.CreateInstance(t);\n" +
				"var so = new SerializedObject(inst);\n" +
				"var pe = so.FindProperty(\"slotEnum\");\n" +
				"pe.floatValue = 1.5;\n" +
				"var pf = so.FindProperty(\"slotFloat\");\n" +
				"pf.intValue = 7;\n" +
				"UnityEngine.Object.DestroyImmediate(inst);");

			Assert.IsTrue(result.success);
			var hints = MismatchHints(result);
			Assert.AreEqual(2, hints.Count, "different (path, slot, setter) keys stay separate entries");
			Assert.IsTrue(hints.Any(h => h.dedupKey == "slotEnum|Enum|floatValue"));
			Assert.IsTrue(hints.Any(h => h.dedupKey == "slotFloat|Float|intValue"));
		}
	}
}
#endif
