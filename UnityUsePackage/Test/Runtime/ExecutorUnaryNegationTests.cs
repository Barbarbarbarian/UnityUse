using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 一元负号的 op_UnaryNegation 分发测试（2026-10 R3 评测）。
	/// -v 是 Vector3/2/4 的惯用取反写法（op_UnaryNegation），此前对定义了该运算符的
	/// 结构体响亮失败、agent 被迫绕行（v * -1f / 分量取反）。与 ~ 的 op_OnesComplement
	/// 分发同一先例：运算符求值期的计算调用，不在反射拦截面内。
	/// </summary>
	[TestFixture]
	public class ExecutorUnaryNegationTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		[Test]
		public void UnaryMinus_Vector3_Negates()
		{
			var result = _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3);\nvar n = -v;\nreturn n;");
			Assert.AreEqual(new Vector3(-1f, -2f, -3f), result);
		}

		[Test]
		public void UnaryMinus_Vector2_Negates()
		{
			var result = _testHelper.ExecuteScript("var v = new Vector2(1.5f, -2.5f);\nvar n = -v;\nreturn n;");
			Assert.AreEqual(new Vector2(-1.5f, 2.5f), result);
		}

		[Test]
		public void UnaryMinus_Vector4_Negates()
		{
			var result = _testHelper.ExecuteScript("var v = new Vector4(1, 2, 3, 4);\nvar n = -v;\nreturn n;");
			Assert.AreEqual(new Vector4(-1f, -2f, -3f, -4f), result);
		}

		[Test]
		public void UnaryMinus_NumericSemantics_Unchanged()
		{
			Assert.AreEqual(-5, _testHelper.ExecuteScript("return -5;"));
			Assert.AreEqual(-2.5f, _testHelper.ExecuteScript("return -2.5f;"));
			Assert.AreEqual(3, _testHelper.ExecuteScript("return -(-3);"));
		}

		[Test]
		public void UnaryMinus_NoOverloadType_KeepsErrorShape()
		{
			// string 没有公开 op_UnaryNegation → 保持原有报错形态（含类型名）
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("var s = \"x\";\nreturn -s;"));
			StringAssert.Contains("Cannot apply operator to 'String' in - operator", ex.Message);
		}
	}
}
