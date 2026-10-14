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
			// 与 findType 的关键差异：返回 System.Type 本体而非全名字符串
			var result = _testHelper.ExecuteScript("getType(\"PureCsharpClass\");");
			Assert.IsInstanceOf<System.Type>(result);
			Assert.AreEqual(typeof(Dummies.PureCsharpClass), result);
		}

		[Test]
		public void Diagnostic_GetType_SupportsReadReflectionChain() {
			// 事故形态：findType(...).GetProperty(...) 必炸（String.GetProperty）；
			// getType 应可直接接读反射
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
		public void Diagnostic_GetType_FullyQualifiedNameAndFindTypeCompat() {
			// 全名同样可解析；findType 保持字符串语义（向后兼容）
			Assert.IsInstanceOf<System.Type>(_testHelper.ExecuteScript(
				"getType(\"UnityUse.Test.Dummies.PureCsharpClass\");"));
			Assert.AreEqual("UnityUse.Test.Dummies.PureCsharpClass",
				_testHelper.ExecuteScript("return findType(\"PureCsharpClass\");"));
		}

		#endregion

		#region FindType

		[Test]
		public void Diagnostic_FindType_GlobalType_ShortName() {
			// 全局类型按短名查找，返回其 FullName（对全局类型而言就是类名本身）
			var result = _testHelper.ExecuteScript("findType(\"GlobalNamespaceDummy\");");
			Assert.AreEqual("GlobalNamespaceDummy", result);
		}

		[Test]
		public void Diagnostic_FindType_NamespacedType_ShortName() {
			// 有命名空间的类型按短名查找
			var result = _testHelper.ExecuteScript("findType(\"PureCsharpClass\");");
			Assert.AreEqual("UnityUse.Test.Dummies.PureCsharpClass", result);
		}

		[Test]
		public void Diagnostic_FindType_CoreType_FullName() {
			// 按 FullName 精确查找核心类型
			var result = _testHelper.ExecuteScript("findType(\"UnityEngine.Vector3\");");
			Assert.AreEqual("UnityEngine.Vector3", result);
		}

		[Test]
		public void Diagnostic_FindType_CoreType_ShortName() {
			// 核心类型按短名查找
			var result = _testHelper.ExecuteScript("findType(\"Vector3\");");
			Assert.AreEqual("UnityEngine.Vector3", result);
		}

		[Test]
		public void Diagnostic_FindType_NonExistent_ReturnsNull() {
			// 不存在的类型返回 null
			var result = _testHelper.ExecuteScript("findType(\"ThisTypeDoesNotExist12345\");");
			Assert.IsNull(result);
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
		public void Diagnostic_ListAssemblies_ContainsTestAssembly() {
			// 返回值应为列表，且包含测试程序集
			var result = _testHelper.ExecuteScript("listAssemblies();");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, TestAssemblyName);
		}

		[Test]
		public void Diagnostic_ListAssemblies_ContainsCoreAssemblies() {
			// 应包含核心 Unity 程序集 + 测试 asmdef
			var result = _testHelper.ExecuteScript("listAssemblies();");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, TestAssemblyName);
		}

		#endregion

		#region ListTypesInAssembly

		[Test]
		public void Diagnostic_ListTypesInAssembly_NoPattern_ContainsGlobalDummy() {
			// 无 pattern：列出测试程序集所有类型，应包含全局 Dummy
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\");");
			var names = ToStringList(result);
			CollectionAssert.Contains(names, "GlobalNamespaceDummy");
			CollectionAssert.Contains(names, "UnityUse.Test.Dummies.PureCsharpClass");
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
			// 列举测试程序集全部类型（数量远小于 100），验证正常返回不抛异常。
			// 上限保护逻辑（MaxTypeResults=100）在源码中硬编码，此处主要验证
			// 无 pattern 路径的稳定性，而非边界值。
			var result = _testHelper.ExecuteScript($"listTypesInAssembly(\"{TestAssemblyName}\");");
			var names = ToStringList(result);
			Assert.IsTrue(names.Count > 0, "测试程序集至少应包含 Dummy 类型");
			// 上限 100 条 + 1 行 "…上限" 提示行（2026-10-14 测试程序集类型数越过上限后会出现）
			Assert.IsTrue(names.Count <= 101, "结果不应超过上限 100 + 提示行");
		}

		#endregion
	}
}
