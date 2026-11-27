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
		public void Diagnostic_FindType_CoreType_ShortName() {
			// 核心类型按短名查找
			var result = _testHelper.ExecuteScript("findType(\"Vector3\");");
			Assert.AreEqual(typeof(UnityEngine.Vector3), result);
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
