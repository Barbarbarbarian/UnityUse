#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 初始化器元素列表的尾逗号（NU-181，2026-12）：C# 允许数组/集合/字典/匿名对象
	/// 初始化器以 ',' 结尾（LLM 多行排版的常见收尾）。此前每个 ',' 都强制后随元素，
	/// "…,\n};" 报裸 Unexpected token——报告以为坑在跨行，实际多行无尾逗号自 NU-90
	/// 起就解析（单行带尾逗号同样失败是隔离证据）。argumentList 的尾逗号保持拒绝
	///（C# 亦拒绝），负例锁在 corpus negative/trailing_comma_args.ucmd。
	/// </summary>
	[TestFixture]
	public class ExecutorTrailingCommaTests
	{
		private readonly TestHelper _testHelper = new();

		[Test]
		public void MultilineArray_TrailingComma_TicketExactShape()
		{
			// 票面原形：成员赋值 + 三元素多行 + 尾逗号（此前三条解析错）
			var result = _testHelper.ExecuteScript(@"
var scenes = new string[] {
    """",
    ""Assets/Scenes/DoesNotExist.unity"",
    ""Assets/Scenes/Garden/GardenScene.unity"",
};
return scenes.Length + ""|"" + scenes[2];");
			Assert.AreEqual("3|Assets/Scenes/Garden/GardenScene.unity", result);
		}

		[Test]
		public void AllInitializerKinds_AcceptTrailingComma()
		{
			Assert.AreEqual(6, _testHelper.ExecuteScript(@"
var single = new int[] { 1, 2, 3, };
return single[0] + single[1] + single[2];"));

			Assert.AreEqual(2, _testHelper.ExecuteScript(@"
var implicitForm = new[] { ""one"", ""two"", };
return implicitForm.Length;"));

			Assert.AreEqual(9, _testHelper.ExecuteScript(@"
var lookup = new Dictionary<string, int> { { ""a"", 4 }, { ""b"", 5 }, };
return lookup[""a""] + lookup[""b""];"));

			Assert.AreEqual(5, _testHelper.ExecuteScript(@"
var collection = new List<int> { 2, 3, };
return collection[0] + collection[1];"));

			Assert.AreEqual(9, _testHelper.ExecuteScript(@"
int[] shorthand = { 4, 5, };
return shorthand[0] + shorthand[1];"));

			Assert.AreEqual("nu181|3", _testHelper.ExecuteScript(@"
var anon = new { Name = ""nu181"", Score = 3, };
return anon.Name + ""|"" + anon.Score;"));
		}

		[Test]
		public void NoTrailingComma_Forms_Unchanged()
		{
			// 回归锁：既有无尾逗号形态的 AST 与求值不受影响
			Assert.AreEqual(3, _testHelper.ExecuteScript(@"
var a = new int[] { 1, 2, 3 };
return a.Length;"));
			Assert.AreEqual(2, _testHelper.ExecuteScript(@"
var m = new Dictionary<string, int> { { ""k"", 2 } };
return m[""k""];"));
		}
	}
}
