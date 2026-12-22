using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 诊断内置函数测试（#3）。
	///
	/// 验证 findType / canResolveType / listAssemblies / listTypesInAssembly
	/// 四个函数通过脚本调用时的行为。测试覆盖：
	/// - 短名/全名查找
	/// - 可解析性检查（与实际 ResolveType 逻辑一致）
	/// - 程序集列举
	/// - 程序集内类型列举（含 pattern 通配、上限保护）
	/// </summary>
	[TestFixture]
	public class DiagnosticFunctionsTests {
		private readonly TestHelper _testHelper = new TestHelper();

		// 测试程序集名（见 UnityUse.Test.Runtime.asmdef 的 name 字段）
		private const string TestAssemblyName = "UnityMcp.Runtime.Tests";

		/// <summary>
		/// 把脚本返回的列表（List&lt;string&gt;）转为 string 集合，供断言。
		/// 不假设底层泛型参数，统一走 IEnumerable。
		/// </summary>
		private static List<string> ToStringList(object result) {
			Assert.IsNotNull(result, "返回值不应为 null");
			var list = new List<string>();
			foreach (var item in (IEnumerable)result) {
				list.Add(item?.ToString());
			}
			return list;
		}

		#region GetType（2026-09 LLM-feedback 批次）

		[Test]
		public void Diagnostic_GetType_ReturnsRealSystemType() {
			var result = _testHelper.ExecuteScript("getType(\"PureCsharpClass\");");
			Assert.IsInstanceOf<System.Type>(result);
			Assert.AreEqual(typeof(Dummies.PureCsharpClass), result);
		}

		[Test]
		public void Diagnostic_GetType_SupportsReadReflectionChain() {
			// 反射读链可直接接在返回的 Type 上（读放行；写/Invoke 由守卫拦）
			var result = _testHelper.ExecuteScript(
				"var t = getType(\"PureCsharpClass\"); return t.GetField(\"PublicField\") != null;");
			Assert.AreEqual(true, result);
			var name = _testHelper.ExecuteScript(
				"return getType(\"PureCsharpClass\").GetProperty(\"PrivateFieldProp\").Name;");
			Assert.AreEqual("PrivateFieldProp", name);
		}

		[Test]
		public void Diagnostic_GetType_NotFound_ReturnsNull() {
			Assert.IsNull(_testHelper.ExecuteScript("return getType(\"NoSuchTypeAnywhere_12345\");"));
		}

		[Test]
		public void Diagnostic_GetType_FullyQualifiedNameAndFindTypeParity() {
			// 全名同样可解析；两者都返回 System.Type 且解析到同一个类型对象（2026-11-17
			// breaking：findType 不再返回 FullName 字符串——名字选错的代价归零）
			Assert.IsInstanceOf<System.Type>(_testHelper.ExecuteScript(
				"getType(\"UnityUse.Test.Dummies.PureCsharpClass\");"));
			var byFind = _testHelper.ExecuteScript("return findType(\"PureCsharpClass\");");
			Assert.IsInstanceOf<System.Type>(byFind);
			Assert.AreEqual(typeof(Dummies.PureCsharpClass), byFind);
		}

		#endregion

		#region FindType

		[Test]
		public void Diagnostic_FindType_GlobalType_ShortName() {
			// 全局类型按短名查找，返回 Type 本体（FullName 从 Type 上读）
			var result = _testHelper.ExecuteScript("return findType(\"GlobalNamespaceDummy\").FullName;");
			Assert.AreEqual("GlobalNamespaceDummy", result);
		}

		[Test]
		public void Diagnostic_FindType_NamespacedType_ShortName() {
			// 有命名空间的类型按短名查找，返回 System.Type 本体
			var result = _testHelper.ExecuteScript("findType(\"PureCsharpClass\");");
			Assert.IsInstanceOf<System.Type>(result);
			Assert.AreEqual(typeof(Dummies.PureCsharpClass), result);
		}

		[Test]
		public void Diagnostic_FindType_CoreType_FullName() {
			// 按 FullName 精确查找核心类型
			var result = _testHelper.ExecuteScript("findType(\"UnityEngine.Vector3\");");
			Assert.AreEqual(typeof(UnityEngine.Vector3), result);
		}

		[Test]
		public void Diagnostic_FindType_CoreType_ShortName_AmbiguousWithSystemNumerics() {
			// "Vector3" 在域里有两个（UnityEngine.Vector3 / System.Numerics.Vector3）——first-match 此前
			// 碰巧给对（碰的是程序集扫描序），现在按歧义规则报错并列出两者；全名照常解析
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return findType(\"Vector3\");"));
			if (ex == null) Assert.Ignore("Vector3 unique in this domain (System.Numerics not loaded) — ambiguity path not reachable");
			StringAssert.Contains("is ambiguous", ex.Message);
			StringAssert.Contains("UnityEngine.Vector3 (UnityEngine.CoreModule)", ex.Message);
			StringAssert.Contains("System.Numerics.Vector3", ex.Message);
			// 候选排序：UnityEngine 顶层在前，示例行取排序后的第一个——agent 会照抄示例
			StringAssert.Contains("e.g. findType(\"UnityEngine.Vector3\")", ex.Message);
			Assert.Less(ex.Message.IndexOf("UnityEngine.Vector3 ("), ex.Message.IndexOf("System.Numerics.Vector3"));
			Assert.AreEqual(typeof(UnityEngine.Vector3),
				_testHelper.ExecuteScript("return findType(\"UnityEngine.Vector3\");"));
		}

		[Test]
		public void Diagnostic_GetType_CoreType_ShortName_ResolvesThroughDefaultImports() {
			// getType 先走沙箱一致的 ResolveType：默认导入的 UnityEngine 把名字定下来，不进歧义兜底
			Assert.AreEqual(typeof(UnityEngine.Vector3), _testHelper.ExecuteScript("return getType(\"Vector3\");"));
		}

		[Test]
		public void Diagnostic_FindType_NonExistent_ReturnsNull() {
			// 不存在的类型返回 null
			var result = _testHelper.ExecuteScript("findType(\"ThisTypeDoesNotExist12345\");");
			Assert.IsNull(result);
		}

		[Test]
		public void Diagnostic_FindType_FeedsComponentTypeOverloads() {
			// 主用例（ATP run3e 实测痛点）：findType 的返回值直接喂 Type 参数的
			// API 重载（GetComponent(Type)/AddComponent(Type)），无需中转字符串
			var added = _testHelper.ExecuteScript(
				"var go = new GameObject(\"probe_ft\");" +
				"var c = go.AddComponent(findType(\"UnityEngine.BoxCollider\"));" +
				"var ok = go.GetComponent(findType(\"BoxCollider\")) != null;" +
				"UnityEngine.Object.DestroyImmediate(go); return ok;");
			Assert.AreEqual(true, added);
		}

		[Test]
		public void Diagnostic_FindType_NonStringArgument_Throws() {
			Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("findType(12345);"));
			Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("findType();"));
		}

		#endregion

		#region 短名歧义守卫（NU-43）

		[Test]
		public void Diagnostic_FindType_AmbiguousShortName_ThrowsAndListsCandidates() {
			// first-match 曾按程序集扫描序静默返回其中一个（实测 Button/Image 落到 UIElements 版、
			// Text 落到 MediaTypeNames+Text）——诊断函数给出一个看似确定的错误答案，比报错更糟
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return findType(\"AmbGenericTwin\");"));
			StringAssert.Contains("findType(\"AmbGenericTwin\")", ex!.Message);
			StringAssert.Contains("is ambiguous", ex.Message);
			StringAssert.Contains("UnityUse.Test.Dummies.SuffixAmbA.AmbGenericTwin", ex.Message);
			StringAssert.Contains("UnityUse.Test.Dummies.SuffixAmbB.AmbGenericTwin", ex.Message);
			StringAssert.Contains("pass the fully qualified name", ex.Message);
		}

		[Test]
		public void Diagnostic_GetType_AmbiguousShortName_ThrowsAndListsCandidates() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return getType(\"AmbGenericTwin\");"));
			StringAssert.Contains("getType(\"AmbGenericTwin\")", ex!.Message);
			StringAssert.Contains("is ambiguous", ex.Message);
			StringAssert.Contains("SuffixAmbA.AmbGenericTwin", ex.Message);
			StringAssert.Contains("SuffixAmbB.AmbGenericTwin", ex.Message);
		}

		[Test]
		public void Diagnostic_GetType_AmbiguousShortName_UsingDisambiguates() {
			// 带 using 时由 ResolveType 在命名空间内消歧，不进兜底——与表达式路径一致
			var result = _testHelper.ExecuteScript(
				"using UnityUse.Test.Dummies.SuffixAmbA;\nreturn getType(\"AmbGenericTwin\");");
			Assert.AreEqual(typeof(Dummies.SuffixAmbA.AmbGenericTwin), result);
		}

		[Test]
		public void Diagnostic_FindType_FullName_BypassesAmbiguityGuard() {
			var result = _testHelper.ExecuteScript("return findType(\"UnityUse.Test.Dummies.SuffixAmbB.AmbGenericTwin\");");
			Assert.AreEqual(typeof(Dummies.SuffixAmbB.AmbGenericTwin), result);
		}

		[Test]
		public void Diagnostic_FindType_GlobalAndNamespacedTwin_CountsAsAmbiguous() {
			// 歧义面与 first-match 的取值面一致：裸全局类型与同名带命名空间类型并存也算——
			// 按 FullName 过滤的候选视图看不见全局类型，守卫会漏掉这道并存
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return findType(\"LookupTwinOfGlobal\");"));
			StringAssert.Contains("is ambiguous", ex!.Message);
			StringAssert.Contains("LookupTwinOfGlobal (", ex.Message);
			StringAssert.Contains("UnityUse.Test.Dummies.LookupTwinNs.LookupTwinOfGlobal", ex.Message);
		}

		#endregion

		#region CanResolveType

		[Test]
		public void Diagnostic_CanResolveType_CoreShortName_True() {
			var result = _testHelper.ExecuteScript("canResolveType(\"Rigidbody\");");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Diagnostic_CanResolveType_GlobalShortName_True() {
			// 全局类型短名应可解析（这是 #1 方案 A 的核心保证）
			var result = _testHelper.ExecuteScript("canResolveType(\"GlobalNamespaceDummy\");");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Diagnostic_CanResolveType_FullName_True() {
			var result = _testHelper.ExecuteScript("canResolveType(\"UnityEngine.Vector3\");");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Diagnostic_CanResolveType_NonExistent_False() {
			var result = _testHelper.ExecuteScript("canResolveType(\"NonExistentType999\");");
			Assert.AreEqual(false, result);
		}

		#endregion

		#region AttributeSuffixTwin（NU-180：Unity 自家 attribute 类不带 Attribute 后缀）

		// Unity 的 attribute 类按自家惯例后缀省略——类名就是 SerializeField / HideInInspector /
		// ContextMenu 本体（CoreModule 索引实测；C# 编译器同样拒绝 "HideInInspectorAttribute"）。
		// agent 的 C# 惯性后缀此前撞出静默 null 假"类型不存在"（NU-180 现场）——诊断层
		//（findType/getType/canResolveType）未命中时回退去后缀孪生，命中返回真实类型自纠错；
		// 脚本执行层（ResolveType 主路径 / typeof() 语义）保持严格不发散。

		[Test]
		public void Diagnostic_FindType_AttributeSuffix_ResolvesSuffixlessTwin() {
			var result = _testHelper.ExecuteScript("findType(\"UnityEngine.HideInInspectorAttribute\");");
			Assert.IsNotNull(result);
			Assert.AreEqual("UnityEngine.HideInInspector", result.ToString(),
				"孪生命中必须返回真实类型——ToString 展示真名，agent 当场看到正确拼法");
		}

		[Test]
		public void Diagnostic_GetType_AttributeSuffix_ResolvesSuffixlessTwin() {
			var result = _testHelper.ExecuteScript("getType(\"UnityEngine.HideInInspectorAttribute\");");
			Assert.IsNotNull(result);
			Assert.AreEqual("UnityEngine.HideInInspector", result.ToString());
		}

		[Test]
		public void Diagnostic_CanResolveType_AttributeSuffix_True() {
			var result = _testHelper.ExecuteScript("canResolveType(\"UnityEngine.HideInInspectorAttribute\");");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Diagnostic_AttributeSuffix_TwinMissing_StillNullAndFalse() {
			// 孪生也不存在：维持诚实否定，不因带后缀而放宽存在性
			Assert.IsNull(_testHelper.ExecuteScript("findType(\"UnityEngine.NoSuchThingAttribute\");"));
			Assert.IsNull(_testHelper.ExecuteScript("getType(\"UnityEngine.NoSuchThingAttribute\");"));
			Assert.AreEqual(false, _testHelper.ExecuteScript("canResolveType(\"UnityEngine.NoSuchThingAttribute\");"));
		}

		[Test]
		public void Diagnostic_FindType_ExactSuffixlessName_Unchanged() {
			// 本体名直查不受孪生逻辑影响（优先级：原样精确命中 > 孪生）
			var result = _testHelper.ExecuteScript("findType(\"UnityEngine.SerializeField\");");
			Assert.IsNotNull(result);
			Assert.AreEqual("UnityEngine.SerializeField", result.ToString());
		}

		#endregion

		#region ListAssemblies

		[Test]
		public void Diagnostic_ListAssemblies_Pattern_FindsTheAssembly() {
			// 返回值应为列表，且包含测试程序集。无 pattern 的结果受返回值序列上限约束（默认 100——
			// 已加载程序集动辄上百，超出预算时截断）：具体程序集改由 pattern 查询验证，不受位置影响
			var result = _testHelper.ExecuteScript($"listAssemblies(\"*{TestAssemblyName}*\");");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, TestAssemblyName);
			Assert.GreaterOrEqual(names.Count, 1);
			Assert.IsTrue(names.Count(n => n == TestAssemblyName) == 1, "精确匹配只应出现一次");
		}

		[Test]
		public void Diagnostic_ListAssemblies_DefaultOutput_FitsTheReturnedSequenceLimit() {
			// 内置函数的默认产物必须能原样 return（NU-100 后续裁决：返回值里每个序列受上限约束）。
			// 之前它不分场合返回全部已加载程序集（headless 工程 122 个），默认上限下 return 即报超限
			var result = _testHelper.ExecuteScript("listAssemblies();");
			var names = ToStringList(result);
			var limit = new ExecutionContext().MaxReturnedSequenceLength;
			Assert.LessOrEqual(names.Count, limit, "默认产物超出返回值序列上限");
			if (names.Any(n => n.Contains("returned-sequence limit"))) {
				StringAssert.Contains("listAssemblies(\"", names.Last(), "截断标记必须指路过滤——否则被截掉的名字再也拿不到");
			}
		}

		[Test]
		public void Diagnostic_ListAssemblies_PatternIsOptionalAndFilters() {
			// 不传 pattern 照常可用；带 pattern 只留匹配项（无 pattern 的结果可能被截断，不能拿来当全集比）
			Assert.DoesNotThrow(() => _testHelper.ExecuteScript("listAssemblies();"));
			var filtered = ToStringList(_testHelper.ExecuteScript("listAssemblies(\"Unity*\");"))
				.Where(n => !n.StartsWith("...")).ToList();
			Assert.IsNotEmpty(filtered, "应至少有 UnityEngine 等程序集");
			Assert.IsTrue(filtered.All(n => n.StartsWith("Unity")), "只应留下匹配 pattern 的名字");
		}

		#endregion

		#region ListTypesInAssembly

		[Test]
		public void Diagnostic_ListTypesInAssembly_NoPattern_ListsUpToCap_SpecificTypesReachableByPattern() {
			// 无 pattern：列出测试程序集类型，不做名字过滤。结果有 100 条上限（GetTypes 序）——
			// 程序集类型数随测试增长，"某个具体类型一定落在前 100 条"没有保证（NU-95 批次往测试
			// 程序集加类型后即被挤出）。未截断时断言全覆盖；截断时断言带上限标记，具体类型改由
			// pattern 查询验证——过滤后的结果不受位置影响
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\");");
			var names = ToStringList(result);
			Assert.IsNotEmpty(names, "无 pattern 也应列出类型");
			if (names.Any(n => n.Contains("result limit"))) {
				StringAssert.Contains("use a more precise pattern", names.Last());
			} else {
				CollectionAssert.Contains(names, "GlobalNamespaceDummy");
				CollectionAssert.Contains(names, "UnityUse.Test.Dummies.PureCsharpClass");
			}
			var dummies = ToStringList(_testHelper.ExecuteScript(
				$"listTypesInAssembly(\"{TestAssemblyName}\", \"*PureCsharpClass\");"));
			CollectionAssert.Contains(dummies, "UnityUse.Test.Dummies.PureCsharpClass",
				"pattern 过滤后的结果不受上限的位置影响");
		}

		[Test]
		public void Diagnostic_ListTypesInAssembly_Pattern_PrefixWildcard() {
			// pattern "Global*" 匹配 GlobalNamespaceDummy、GlobalHelper
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\", \"Global*\");");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, "GlobalNamespaceDummy");
			CollectionAssert.Contains(names, "GlobalHelper");
			// 不应包含带 namespace 的类型
			CollectionAssert.DoesNotContain(names, "UnityUse.Test.Dummies.PureCsharpClass");
		}

		[Test]
		public void Diagnostic_ListTypesInAssembly_Pattern_SuffixWildcard() {
			// pattern "*Dummy" 匹配 GlobalNamespaceDummy
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\", \"*Dummy\");");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, "GlobalNamespaceDummy");
		}

		[Test]
		public void Diagnostic_ListTypesInAssembly_Pattern_MiddleWildcard() {
			// pattern "*Dummy*" 包含匹配
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\", \"*Dummy*\");");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, "GlobalNamespaceDummy");
		}

		[Test]
		public void Diagnostic_ListTypesInAssembly_NonExistentAssembly_Throws() {
			// 不存在的程序集名应抛 ScriptRuntimeException
			Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("listTypesInAssembly(\"This.Asm.Does.Not.Exist\", \"x\");"));
		}

		[Test]
		public void Diagnostic_ListTypesInAssembly_LimitCap_DoesNotThrow() {
			// 列举测试程序集全部类型，验证正常返回不抛异常、且默认产物能原样 return：
			// 结果数不超过 ListBudget = min(100, 返回值序列上限 - 1)，截断时多一行标记——
			// 之前是 100 条 + 标记 = 101 项，在默认上限（100）下 return 即报超限
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\");");
			var names = ToStringList(result);
			Assert.IsTrue(names.Count > 0, "测试程序集至少应包含 Dummy 类型");
			Assert.IsTrue(names.Count <= new ExecutionContext().MaxReturnedSequenceLength,
				"默认产物不应超过返回值序列上限");
		}

		#endregion
	}
}
