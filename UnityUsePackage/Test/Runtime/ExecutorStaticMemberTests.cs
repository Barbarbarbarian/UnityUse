#nullable enable
using NUnit.Framework;
using UnityUse.Test.Dummies;

namespace UnityUse.Test {
	/// <summary>
	/// 静态成员读写测试。
	/// 背景 bug：UCMD 中对静态字段赋值（Type.StaticField = x）会被解析成
	/// StaticMemberReference 后静默忽略——不报错、不生效。
	/// </summary>
	[TestFixture]
	public class ExecutorStaticMemberTests {
		private readonly TestHelper _testHelper = new TestHelper();

		private const string TypeName = "UnityUse.Test.Dummies.PureCsharpClass";

		[SetUp]
		public void ResetStatics()
		{
			PureCsharpClass.StaticField = "initial";
			PureCsharpClass.StaticProperty = 42;
		}

		[Test]
		public void StaticField_Read_ReturnsValue()
		{
			var result = _testHelper.ExecuteScript($"return {TypeName}.StaticField;");
			Assert.AreEqual("initial", result);
		}

		[Test]
		public void StaticProperty_Read_ReturnsValue()
		{
			var result = _testHelper.ExecuteScript($"return {TypeName}.StaticProperty;");
			Assert.AreEqual(42, result);
		}

		[Test]
		public void StaticField_Write_ThenReadBack()
		{
			var result = _testHelper.ExecuteScript(
				$"{TypeName}.StaticField = \"changed\";\n" +
				$"return {TypeName}.StaticField;");
			Assert.AreEqual("changed", result);
		}

		[Test]
		public void StaticField_Write_VisibleFromCSharp()
		{
			_testHelper.ExecuteScript($"{TypeName}.StaticField = \"from_script\";");
			Assert.AreEqual("from_script", PureCsharpClass.StaticField);
		}

		[Test]
		public void StaticProperty_Write_ThenReadBack()
		{
			var result = _testHelper.ExecuteScript(
				$"{TypeName}.StaticProperty = 100;\n" +
				$"return {TypeName}.StaticProperty;");
			Assert.AreEqual(100, result);
		}

		[Test]
		public void StaticProperty_Write_VisibleFromCSharp()
		{
			_testHelper.ExecuteScript($"{TypeName}.StaticProperty = 77;");
			Assert.AreEqual(77, PureCsharpClass.StaticProperty);
		}
	}
}
