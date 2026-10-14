#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// typeof 语法规则化（2026-10；此前为"标识符+括号"解析、BuiltinFunctions 按名特判——
	/// 泛型实参 typeof(List&lt;int&gt;) 在表达式路径的 genericTypeRefOp 谓词处永远解析失败）。
	/// 实参现在是类型位语法：点分/泛型/嵌套/数组全支持；求值 = ResolveType(name, usings)
	/// 返回原生 System.Type；解析失败带统一诊断（歧义候选/asmdef 说明）。
	/// </summary>
	[TestFixture]
	public class ExecutorTypeofTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void Typeof_ShortName_ReturnsType()
		{
			var result = _testHelper.ExecuteScript("return typeof(RectTransform).Name;");
			Assert.AreEqual("RectTransform", result);
		}

		[Test]
		public void Typeof_DottedName_ReturnsType()
		{
			Assert.AreEqual("GameObject", _testHelper.ExecuteScript(
				"return typeof(UnityEngine.GameObject).Name;"));
			Assert.AreEqual("HashSet`1", _testHelper.ExecuteScript(
				"return typeof(System.Collections.Generic.HashSet<string>).Name;"));
		}

		[Test]
		public void Typeof_GenericArgument_TheOriginalGap()
		{
			// 存量缺口闭合：泛型实参（此前永远解析失败，单层也一样）
			Assert.AreEqual("List`1", _testHelper.ExecuteScript("return typeof(List<int>).Name;"));
			Assert.AreEqual("Dictionary`2", _testHelper.ExecuteScript(
				"return typeof(Dictionary<string, List<int>>).Name;"));
		}

		[Test]
		public void Typeof_ArraySuffix()
		{
			Assert.AreEqual("Int32[]", _testHelper.ExecuteScript("return typeof(int[]).Name;"));
			Assert.AreEqual("List`1[]", _testHelper.ExecuteScript("return typeof(List<int>[]).Name;"));
		}

		[Test]
		public void Typeof_EditorType_WithoutUsing()
		{
			Assert.AreEqual("AssetDatabase", _testHelper.ExecuteScript("return typeof(AssetDatabase).Name;"));
		}

		[Test]
		public void Typeof_ResultSupportsReadReflection()
		{
			// §17 能力分界不变：读反射放行（GetFields/Name/metadata）
			var result = _testHelper.ExecuteScript(
				"var t = typeof(List<int>);\nreturn t.GetFields().Length >= 0;");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void Typeof_UnresolvableType_DiagnosticError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("return typeof(NosuchtypeEver123);"));
			StringAssert.Contains("NosuchtypeEver123", ex!.Message);
		}

		[Test]
		public void Typeof_NonTypeArgument_ParseError()
		{
			// 类型位语法：123 不是类型名 → 解析期拒绝（不再是运行时按名特判的文案）
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse("return typeof(123);");
			Assert.Greater(errors.Count, 0, "typeof(123) 应在解析期拒绝");
		}

		[Test]
		public void Typeof_NestedInExpressions()
		{
			// 与移位/比较/嵌套泛型的混排（三方消歧测试的延伸）
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"var t = typeof(List<List<int>>);\nreturn t.Name.Length >> 1 < 20;"));
			// Mono 的构造泛型 FullName 带双层方括号+程序集限定——Contains 断言
			var fullName = (string?)_testHelper.ExecuteScript("return typeof(List<int>).FullName;");
			StringAssert.Contains("System.Collections.Generic.List`1", fullName!);
			StringAssert.Contains("System.Int32", fullName!);
		}
	}
}
