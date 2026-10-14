#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

// 夹具类型（UcmdShadowTwin 对）见 Dummies/UsingOnlyResolutionDummies.cs

namespace UnityUse.Test
{
	/// <summary>
	/// using-only 类型解析（2026-10-14，CoreTypeNames 核心短名表移除后）：
	/// 解析栈 = 别名 → 全限定 → 泛型(arity 自动补) → usings（默认集
	/// UnityEngine/UnityEditor(编辑器)/System.Collections.Generic/System + 显式，
	/// 插入序即优先级）→ 全局命名空间类型 → 唯一后缀兜底（歧义报错列候选）。
	/// 扩展方法发现为精确命名空间匹配（C# 的 using 不递归）。
	/// 本文件验证：默认集覆盖面、歧义自愈报错、C# 的"全局压过 using"语义、
	/// 后缀兜底接管非默认命名空间类型、Math 语义翻转为 System.Math、扩展精确性。
	/// </summary>
	[TestFixture]
	public class ExecutorUsingOnlyResolutionTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region 默认集：System.Collections.Generic

		[Test]
		public void DefaultImport_BareGenericCollection_NoUsingNeeded()
		{
			// 旧核心表的最大承重项：裸 List/Dictionary 泛型，现在由默认导入 SCG 接管
			var result = _testHelper.ExecuteScript(
				"var l = new List<int>();\nl.Add(7);\nreturn l[0];");
			Assert.AreEqual(7, result);

			var dict = _testHelper.ExecuteScript(
				"var d = new Dictionary<string, int>();\nd[\"a\"] = 3;\nreturn d[\"a\"];");
			Assert.AreEqual(3, dict);
		}

		[Test]
		public void DefaultImport_GenericDeclarationType_Resolves()
		{
			var result = _testHelper.ExecuteScript(
				"Dictionary<string, List<int>> d = new Dictionary<string, List<int>>();\nreturn d.GetType().Name;");
			StringAssert.Contains("Dictionary", result!.ToString());
		}

		#endregion

		#region System 基础类型：默认导入（扩展精确匹配后 System 回归）

		[Test]
		public void DefaultImport_SystemTypes_NoUsingNeeded()
		{
			// String/Convert/Action 经默认导入 System 顺序确定（不再是后缀碰运气）：
			// 大写 String 不再歧义（SerializedPropertyFilters+String 输给 usings 命中）、
			// Action 不再歧义（System.Xml.XsltOld.Action 同理）
			Assert.AreEqual(42, _testHelper.ExecuteScript("return Convert.ToInt32(\"42\");"));
			Assert.AreEqual(1, _testHelper.ExecuteScript("String s = \"x\";\nreturn s.Length;"));
			Assert.AreEqual("ok", _testHelper.ExecuteScript("Action a;\nreturn \"ok\";"));
		}

		[Test]
		public void DefaultImport_ObjectRandom_StayUnityEngineSide()
		{
			// UnityEngine 排默认集最前：裸 Object/Random 钉在 UnityEngine 侧（与旧核心表结果一致）。
			// 注意 new Object() 是 Unity 著名的"假 null"（== null 恒真）——判别解析落点用 GetType()
			Assert.AreEqual("Single", _testHelper.ExecuteScript("return Random.value.GetType().Name;"));
			Assert.AreEqual("UnityEngine.Object", _testHelper.ExecuteScript("var o = new Object();\nreturn o.GetType().FullName;"));
		}

		#endregion

		#region 歧义：自愈报错

		[Test]
		public void Ambiguous_ShortName_ListsCandidatesAndUsingHint()
		{
			// 双命名空间 twin（保证歧义）：报错列出全部候选，并给出 using 建议
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("UcmdSuffixAmbTwin x;\nreturn 1;"));
			StringAssert.Contains("ambiguous", ex!.Message);
			StringAssert.Contains("UcmdSuffixAmbTwin", ex.Message);
			StringAssert.Contains("using ", ex.Message);
		}

		[Test]
		public void Ambiguous_Button_WhenUiElementsLoaded_ListsCandidates()
		{
			// 裸 Button 是否歧义取决于域内 UIElements 是否预载（headless 实测未预载、唯一命中）——
			// 环境自适应：歧义时断言报错形状，唯一时跳过
			var candidates = UnityUse.ScriptExecutor.ReflectionHelper.FindTypesByShortName("Button");
			if (candidates.Count <= 1)
			{
				Assert.Ignore("UI Button unique in this domain (UIElements not preloaded) — ambiguity path not reachable");
			}

			// 候选可多达 7 个（UIElements/UnityEditorInternal/InputSystem 嵌套状态结构等），
			// 展示截断在 5 个——不指定具体候选，只断言歧义形状与 using 指引存在
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("Button b;\nreturn 1;"));
			StringAssert.Contains("ambiguous", ex!.Message);
			StringAssert.Contains("Button", ex.Message);
			StringAssert.Contains("using ", ex.Message);
		}

		[Test]
		public void Ambiguous_Button_WithExplicitUsing_Works()
		{
			// 自愈路径：加一行 using 就恢复——这也是既有脚本的迁移方式
			var result = _testHelper.ExecuteScript("using UnityEngine.UI;\nButton b;\nreturn \"ok\";");
			Assert.AreEqual("ok", result);
		}

		#endregion

		#region C# 语义：全局命名空间类型压过 using

		[Test]
		public void GlobalType_ShadowsExplicitlyUsingImportedTwin()
		{
			// C# 规则：全局命名空间类型在正常查找即命中，using 指令只在查找失败时被咨询。
			// （旧核心表时代是"核心表压过全局"；删表后顺序回到 C# 语义）
			var result = _testHelper.ExecuteScript(
				"using UnityUse.Test.Dummies.UsingOnlyNs;\nvar t = new UcmdShadowTwin();\nreturn t.Origin;");
			Assert.AreEqual("global", result, "全局命名空间 twin 应压过 using 导入的同名类型");
		}

		#endregion

		#region 唯一后缀兜底：非默认命名空间

		[Test]
		public void SuffixFallback_NonDefaultNamespaceType_Resolves()
		{
			// UnityEngine.AI 不在默认集：NavMeshAgent 靠全程序集唯一后缀解析
			Assert.AreEqual("ok", _testHelper.ExecuteScript("NavMeshAgent a;\nreturn \"ok\";"));
		}

		[Test]
		public void SuffixFallback_NonGenericCollectionsInterface_Resolves()
		{
			// 非泛型 System.Collections 不进默认集：IList 靠唯一后缀解析（IList`1 带反引号不匹配）
			var result = _testHelper.ExecuteScript(
				"var l = new List<int>();\nl.Add(1);\nl.Add(2);\nIList il = l;\nreturn il.Count;");
			Assert.AreEqual(2, result);
		}

		#endregion

		#region Math 语义翻转

		[Test]
		public void Math_ResolvesToSystemMath_NotMathf()
		{
			// 旧核心表把 Math 映射到 UnityEngine.Mathf；删表后 System 进默认集，
			// 裸 Math 经 usings 顺序确定解析为 System.Math（装了 Unity.Mathematics 的工程
			// 也不再歧义——usings 先于后缀兜底）。Math.Abs(double) 返回 Double（Mathf 是 Single）
			Assert.AreEqual("Double", _testHelper.ExecuteScript("return Math.Abs(-5.5).GetType().Name;"));
			Assert.AreEqual(20, _testHelper.ExecuteScript("return Math.Max(10, 20);"));
		}

		#endregion

		#region 扩展方法发现的精确命名空间匹配（C# 的 using 不递归）

		[Test]
		public void ExtensionMethod_ParentNamespaceUsing_DoesNotLeakSubNamespace()
		{
			// 扩展类在 UnityUse.Test.Dummies.UsingOnlyNs：using 其父命名空间不应看见
			// （2026-10-14 前的前缀匹配会泄漏；实测子树里全是 Unity 内部设施，改为精确）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"using UnityUse.Test.Dummies;\nvar b = new UcmdIndexedBag();\nreturn b.BagTag();"));
			StringAssert.Contains("Method not found", ex!.Message);
		}

		[Test]
		public void ExtensionMethod_ExactNamespaceUsing_Works()
		{
			var result = _testHelper.ExecuteScript(
				"using UnityUse.Test.Dummies.UsingOnlyNs;\nvar b = new UcmdIndexedBag();\nreturn b.BagTag();");
			Assert.AreEqual("tagged", result);
		}

		[Test]
		public void ExtensionMethod_LinqWithoutUsing_StillGated()
		{
			// System 进默认集后 LINQ 扩展仍必须显式 using System.Linq（精确匹配不再前缀泄漏）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var arr = new int[3];\nreturn arr.First();"));
			StringAssert.Contains("using System.Linq", ex!.Message);

			Assert.AreEqual(1, _testHelper.ExecuteScript(
				"using System.Linq;\nvar arr = new int[3];\narr[0] = 1;\nreturn arr.First();"));
		}

		#endregion
	}
}
