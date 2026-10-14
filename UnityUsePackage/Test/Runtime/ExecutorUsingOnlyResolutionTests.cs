#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

// 夹具类型（UcmdShadowTwin 对）见 Dummies/UsingOnlyResolutionDummies.cs

namespace UnityUse.Test
{
	/// <summary>
	/// using-only 类型解析（2026-10-14，CoreTypeNames 核心短名表移除后）：
	/// 解析栈 = 别名 → 全限定 → 泛型(arity 自动补) → usings（默认集
	/// UnityEngine/UnityEditor(编辑器)/System.Collections.Generic + 显式，
	/// 插入序即优先级）→ 全局命名空间类型 → 唯一后缀兜底（歧义报错列候选）。
	/// 本文件验证：默认集覆盖面、歧义自愈报错、C# 的"全局压过 using"语义、
	/// 后缀兜底接管非默认命名空间类型、Math 语义翻转为 System.Math。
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

		#region System 基础类型：唯一后缀兜底（System 不进默认集——扩展方法前缀扫描副作用，见 ExecutionContext 注释）

		[Test]
		public void SystemBasics_NoUsingNeeded_ViaUniqueSuffix()
		{
			// Convert 等全程序集唯一者裸用经后缀兜底解析；string 关键字经别名直达
			// System.String。唯一性是环境相关的：Action/Math 在装了 System.Xml 嵌套类或
			// Unity.Mathematics 的工程里会歧义（响亮报错列候选）——不作为断言，文档只承诺"唯一者可用"
			Assert.AreEqual(42, _testHelper.ExecuteScript("return Convert.ToInt32(\"42\");"));
			Assert.AreEqual(1, _testHelper.ExecuteScript("string s = \"x\";\nreturn s.Length;"));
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
			// 旧核心表把 Math 映射到 UnityEngine.Mathf；删表后经唯一后缀解析为 System.Math
			// （本 headless 域唯一；装了 Unity.Mathematics 的工程会歧义报错——环境相关，
			// 届时用 Mathf 或 System.Math 全限定）。Math.Abs(double) 返回 Double（Mathf 是 Single）
			Assert.AreEqual("Double", _testHelper.ExecuteScript("return Math.Abs(-5.5).GetType().Name;"));
			Assert.AreEqual(20, _testHelper.ExecuteScript("return Math.Max(10, 20);"));
		}

		#endregion
	}
}
