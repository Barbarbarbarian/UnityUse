using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// 诊断指路测试：报错必须指向真实原因（D8 族——报错误导排查方向）。
	/// 四条都来自 agent 实测脚本（BioMed / UnitySandbox），各用例注明对应工单。
	/// </summary>
	[TestFixture]
	public class ExecutorDiagnosticGuidanceTests {
		private readonly TestHelper _testHelper = new TestHelper();

		// ── NU-98：显式类型实参解析失败时先诊断实参，而不是 "no overload matches" ──

		[Test]
		public void StaticGenericCall_UnresolvedTypeArgument_NamesTheType() {
			// 原脚本是命名空间笔误（MoleculeViewer vs MolecularViewer）；旧文案把 agent 引向参数类型，
			// 泛型重载在匹配阶段被跳过后只剩 "no overload matches" + 非泛型重载清单
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var x = Object.FindObjectOfType<Wrong.Namespace.Thing>();\nreturn x;"));
			StringAssert.Contains("type 'Wrong.Namespace.Thing' not found", ex!.Message);
			StringAssert.Contains("findType(\"Wrong.Namespace.Thing\")", ex.Message);
			StringAssert.DoesNotContain("no overload matches", ex.Message);
		}

		[Test]
		public void InstanceGenericCall_UnresolvedTypeArgument_NamesTheType() {
			// 实例侧同款：泛型实例方法的显式实参解析不了时，点名解析不了的类型，
			// 而不是 Method not found + 检查拼写（形参数匹配上时走既有的 "Cannot resolve generic type
			// argument" 文案，匹配不上时走新加的实参诊断——两条路都以类型名为主语）
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var l = new List<string>();\nreturn l.ConvertAll<Wrong.Namespace.Thing>(s => s);"));
			StringAssert.Contains("Wrong.Namespace.Thing", ex!.Message);
			StringAssert.DoesNotContain("check the method name spelling", ex.Message);

			var ex2 = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var l = new List<string>();\nreturn l.ConvertAll<Wrong.Namespace.Thing>(s => s, 1);"));
			StringAssert.Contains("type 'Wrong.Namespace.Thing' not found", ex2!.Message);
		}

		[Test]
		public void StaticGenericCall_ResolvableTypeArgument_Unchanged() {
			var result = _testHelper.ExecuteScript(
				"var found = Object.FindObjectsOfType<UnityEngine.BoxCollider>(true);\nreturn found.Length >= 0;");
			Assert.AreEqual(true, result);
		}

		// ── NU-94：AppDomain 被封禁时指名"枚举程序集"的内置替代 ──

		[Test]
		public void AppDomain_Blocked_MessagePointsAtAssemblyDiagnostics() {
			// 类型级封禁是有意的（CreateDomain/Load/ExecuteAssembly）；此前文案只有文件读 /
			// 宿主工具两条通用指引，agent 把失败读成了"GetAssemblies 返回空集"
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var n = System.AppDomain.CurrentDomain.GetAssemblies().Length;\nreturn n;"));
			StringAssert.Contains("System.AppDomain", ex!.Message);
			StringAssert.Contains("listAssemblies", ex.Message);
			StringAssert.Contains("listTypesInAssembly", ex.Message);
		}

		[Test]
		public void BlockedType_WithoutAssemblyUseCase_KeepsItsOwnGuidance() {
			// 定向指引只加在 AppDomain 上：其它封禁类型不携带无关的程序集枚举建议
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RuntimeTypeGuard.ThrowIfStaticCallBlocked(typeof(System.Activator), "CreateInstance"));
			StringAssert.Contains("use the 'new' expression", ex!.Message);
			StringAssert.DoesNotContain("listAssemblies", ex.Message);
		}

		// ── NU-104：数组/列表/字符串的非 int 下标——点名下标类型，而不是 "does not support indexing" ──

		[Test]
		public void Indexer_ArrayNonIntIndex_Read_NamesIndexType() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new int[3];\nreturn a[(long)2];"));
			StringAssert.Contains("Cannot index 'Int32[]' with an index of type 'Int64'", ex!.Message);
			StringAssert.Contains("must be an int", ex.Message);
			StringAssert.DoesNotContain("does not support indexing", ex.Message);
		}

		[Test]
		public void Indexer_ArrayNonIntIndex_Write_NamesIndexType_AndNotPerformed() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var a = new int[3];\na[\"x\"] = 1;\nreturn a[0];"));
			StringAssert.Contains("with an index of type 'String'", ex!.Message);
			StringAssert.Contains("The assignment was NOT performed", ex.Message);
		}

		[Test]
		public void Indexer_ListNonIntIndex_Read_NamesIndexType() {
			// List<T> / string 自带公开的 this[int]，数字下标经反射兜底仍可转换（s[1.5] 取整后能读）——
			// 那是既有的宽松行为；非数字下标才落到这里
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var l = new List<int> { 1, 2, 3 };\nreturn l[\"x\"];"));
			StringAssert.Contains("Cannot index 'List`1' with an index of type 'String'", ex!.Message);
			StringAssert.Contains("must be an int", ex.Message);
		}

		[Test]
		public void Indexer_StringNonIntIndex_Read_NamesIndexType() {
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var s = \"abc\";\nreturn s[\"b\"];"));
			StringAssert.Contains("Cannot index 'String' with an index of type 'String'", ex!.Message);
		}

		// ── NU-105：循环超限指明设置项与原生替代 ──

		[Test]
		public void LoopLimit_MessageNamesSettingAndNativeAlternative() {
			// BioMed 8 次撞限、UnitySandbox 空循环遍历全部 GameObject 即超限——此前只说"不回滚、先核对状态"
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var i = 0; while (true) { i = i + 1; }"));
			StringAssert.Contains("'Max Loop Count'", ex!.Message);
			StringAssert.Contains("Tools > NovaUnityUse > Control Panel", ex.Message);
			StringAssert.Contains(".Count()", ex.Message);
		}
	}
}
