#nullable enable
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// D4 收敛修复（2026-10 基准：agent 写 target/m_Target 错名，正确拒绝但零指引，
	/// 盲试三轮后绕道裸 SerializedObject）。探针先行定界：准确序列化名（m_TargetGraphic）
	/// 与 C# 属性名（btn.targetGraphic）两通道本来就通、继承字段天然可见——缺陷纯在报错指引。
	/// 修复：①成员绑定器 read/write 两处 not-found 加"大小写不敏感精确 → 前缀"候选提示
	/// （只提示不代写：同名属性与 m_ 字段可能双命中且写通道不同）；②PropUtils 既有的
	/// did-you-mean 修正——查询侧也剥 m_/_ 前缀（m_Target 此前与候选互不包含，零提示）。
	/// </summary>
	[TestFixture]
	public class MemberNotFoundSuggestionTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		private GameObject _btnGo = null!;

		[SetUp]
		public void SetUp()
		{
			_btnGo = new GameObject("D4T_btn", typeof(RectTransform), typeof(Image), typeof(Button));
		}

		[TearDown]
		public void TearDown()
		{
			if (_btnGo != null) Object.DestroyImmediate(_btnGo);
		}

		[Test]
		public void MemberWrite_WrongCase_SuggestsExactMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nb.targetgraphic = null;\nreturn 1;"));
			StringAssert.Contains("not found on type 'Button'", ex.Message);
			StringAssert.Contains("'targetGraphic'", ex.Message, "大小写不敏感精确匹配应提示正确成员名");
		}

		[Test]
		public void MemberWrite_PrefixMiss_SuggestsPrefixedMember()
		{
			// 基准现场：target（真成员 targetGraphic 的前缀）
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nb.target = null;\nreturn 1;"));
			StringAssert.Contains("'targetGraphic'", ex.Message, "前缀匹配应提示 targetGraphic");
		}

		[Test]
		public void MemberRead_PrefixMiss_SuggestsPrefixedMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nreturn b.target;"));
			StringAssert.Contains("'targetGraphic'", ex.Message);
			StringAssert.Contains("PropUtils", ex.Message, "读位点的序列化私有大写指引保留");
		}

		[Test]
		public void PropUtils_PartialPrefixedQuery_SuggestsSerializedField()
		{
			// 基准现场：m_Target（真字段 m_TargetGraphic 的残缺前缀）——
			// 查询侧剥前缀后既有 did-you-mean 机制即可命中（执行器包装为 ScriptRuntimeException）
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nPropUtils.SetProperty(b, \"m_Target\", null);\nreturn 1;"));
			StringAssert.Contains("m_TargetGraphic", ex.Message, "残缺前缀查询应命中近似序列化字段");
			StringAssert.Contains("did you mean", ex.Message);
		}

		[Test]
		public void PropUtils_ExactInheritedSerializedName_StillWorks()
		{
			// 回归锁定：继承序列化字段（Selectable 层）用准确名照常工作——D4 的通道本身无缺陷
			var result = _testHelper.ExecuteScript(
				"using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nPropUtils.SetProperty(b, \"m_TargetGraphic\", null);\n" +
				"return PropUtils.GetProperty(b, \"m_TargetGraphic\");");
			Assert.IsNull(result, "准确名写入+读回（null 目标图像）");
		}

		[Test]
		public void MemberNotSimilar_KeepsPlainMessage()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nreturn b.zzzzzq;"));
			StringAssert.Contains("not found on type 'Button'", ex.Message);
			StringAssert.DoesNotContain("Did you mean", ex.Message, "无近似候选时保持原报错，不硬造提示");
		}

		[Test]
		public void MemberBinder_CorrectPropertyName_StillWorks()
		{
			var result = _testHelper.ExecuteScript(
				"using UnityEngine.UI;\nvar b = GameObject.Find(\"D4T_btn\").GetComponent(Button);\nb.targetGraphic = null;\nreturn b.targetGraphic;");
			Assert.IsNull(result);
		}

		// ── Round-3 P1：非前缀错拼的模糊档（第三档，置信分层）──

		[Test]
		public void MemberWrite_TranspositionTypo_FuzzySuggests()
		{
			// possition→position：距离 1、唯一最优 → 肯定口吻 did-you-mean
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var t = GameObject.Find(\"D4T_btn\").transform;\nt.possition = Vector3.zero;\nreturn 1;"));
			StringAssert.Contains("'position'", ex!.Message);
			StringAssert.Contains("Did you mean", ex.Message);
		}

		[Test]
		public void MemberRead_DistantTypo_FuzzySuggests()
		{
			// farClipPlne→farClipPlane：距离 1、唯一最优 → 肯定口吻 did-you-mean
			var camGo = new GameObject("R3_cam", typeof(Camera));
			try
			{
				var ex = Assert.Throws<ScriptRuntimeException>(() =>
					_testHelper.ExecuteScript(
						"var c = GameObject.Find(\"R3_cam\").GetComponent(Camera);\nreturn c.farClipPlne;"));
				StringAssert.Contains("'farClipPlane'", ex!.Message);
			}
			finally
			{
				Object.DestroyImmediate(camGo);
			}
		}

		[Test]
		public void MemberRead_TypoWithTie_ListsCandidatesNotGuesses()
		{
			// 距离 2 档口吻：不再肯定句，改列候选 + 指路（低置信不猜——inform, never act）
			// localSacle→localScale 是换位（plain Levenshtein=2）——Transform 里唯一距离 2 但触发"closest"分支
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var t = GameObject.Find(\"D4T_btn\").transform;\nreturn t.localSacle;"));
			StringAssert.Contains("Closest existing members", ex!.Message);
			StringAssert.Contains("'localScale'", ex.Message);
		}

		[Test]
		public void MemberRead_NoNearCandidate_KeepsPlainMessage()
		{
			// 无近似候选（zzzzzq 距谁都 >2）→ 不硬造提示，保持原报错
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var t = GameObject.Find(\"D4T_btn\").transform;\nreturn t.zzzzzq;"));
			StringAssert.Contains("not found", ex!.Message);
			StringAssert.DoesNotContain("Did you mean", ex.Message);
			StringAssert.DoesNotContain("Closest", ex.Message);
		}
	}
}
