#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.Test.Dummies;

namespace UnityUse.Test {
	/// <summary>
	/// 嵌套类型解析测试。
	/// 背景 bug：UCMD 中引用嵌套类型（Outer.Nested、Outer.NestedEnum.Value）时，
	/// 类型解析按 "." 拼接查找，而 .NET 嵌套类型 FullName 用 "+"，导致解析失败，
	/// 静态成员访问退化为 StaticMemberReference 链——读写全部失败。
	/// </summary>
	[TestFixture]
	public class ExecutorNestedTypeTests {
		private readonly TestHelper _testHelper = new TestHelper();

		private const string Outer = "UnityUse.Test.Dummies.PureCsharpClass";

		[SetUp]
		public void ResetStatics()
		{
			PureCsharpClass.Nested.Value = "nested_initial";
			PureCsharpClass.EnumField = PureCsharpClass.NestedEnum.Alpha;
			ScriptRunner.ParserImplementation = ScriptRunner.UcmdParserImplementation.Antlr;
		}

		[TearDown]
		public void RestoreParser()
		{
			ScriptRunner.ParserImplementation = ScriptRunner.UcmdParserImplementation.Antlr;
		}

		[Test]
		public void NestedType_StaticField_Read()
		{
			var result = _testHelper.ExecuteScript($"return {Outer}.Nested.Value;");
			Assert.AreEqual("nested_initial", result);
		}

		[Test]
		public void NestedType_StaticField_Write_ThenReadBack()
		{
			var result = _testHelper.ExecuteScript(
				$"{Outer}.Nested.Value = \"nested_changed\";\n" +
				$"return {Outer}.Nested.Value;");
			Assert.AreEqual("nested_changed", result);
			Assert.AreEqual("nested_changed", PureCsharpClass.Nested.Value);
		}

		[Test]
		public void NestedEnum_Value_Read()
		{
			var result = _testHelper.ExecuteScript($"return {Outer}.NestedEnum.Beta;");
			Assert.AreEqual(PureCsharpClass.NestedEnum.Beta, result);
		}

		[Test]
		public void NestedEnum_AssignToStaticField()
		{
			var result = _testHelper.ExecuteScript(
				$"{Outer}.EnumField = {Outer}.NestedEnum.Beta;\n" +
				$"return {Outer}.EnumField;");
			Assert.AreEqual(PureCsharpClass.NestedEnum.Beta, result);
			Assert.AreEqual(PureCsharpClass.NestedEnum.Beta, PureCsharpClass.EnumField);
		}

		[Test]
		public void NestedEnum_Equality_Comparison()
		{
			var result = _testHelper.ExecuteScript(
				$"return {Outer}.NestedEnum.Alpha == {Outer}.NestedEnum.Alpha;");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void NestedEnum_ParserImplementation_EndToEnd()
		{
			// 用户踩过的真实场景：嵌套枚举类型值赋给静态字段
			_testHelper.ExecuteScript(
				"using UnityUse.ScriptExecutor;\n" +
				"ScriptRunner.ParserImplementation = ScriptRunner.UcmdParserImplementation.Legacy;");
			Assert.AreEqual(ScriptRunner.UcmdParserImplementation.Legacy,
				ScriptRunner.ParserImplementation);
		}
	}
}
