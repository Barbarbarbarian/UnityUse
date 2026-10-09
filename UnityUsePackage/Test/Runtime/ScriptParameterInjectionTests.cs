using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// @param 声明类型的注入收敛测试（2026-10 R3 评测"整除静默"根因修复）。
	/// 探针实证（BioMed 全链路）：注入字面量此前按实参运行时类型生成、无视声明——
	/// JSON 7.0（float 到达）落进 :int 参数使 rowFrom/2=3.5 浮点除、JSON 2 落进
	/// :float 使 ratio/2=1 整除。现在按声明收敛：无损数值转换转过去，不可整化值显式报错。
	/// </summary>
	[TestFixture]
	public class ScriptParameterInjectionTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		private object Run(string metadata, Dictionary<string, object> args, string body)
		{
			var (script, _) = ScriptParameterHelper.InjectParameters(metadata + "\n" + body, args);
			return _testHelper.ExecuteScript(script);
		}

		[Test]
		public void IntParam_FloatIntegralValue_CoercedToInteger()
		{
			// JSON 7.0 经 JTokenToValue 以 float 到达；:int 收敛回整型 → 7/2=3 整除
			var result = Run("// @param rowFrom : int = 0",
				new Dictionary<string, object> { ["rowFrom"] = 7.0f },
				"return rowFrom / 2;");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void IntParam_LongValue_StaysInteger()
		{
			// JSON 7 整数链路本来就是对的（探针实证 Int32）——回归锁定
			var result = Run("// @param rowFrom : int = 0",
				new Dictionary<string, object> { ["rowFrom"] = 7L },
				"return rowFrom / 2;");
			Assert.AreEqual(3, result);
		}

		[Test]
		public void IntParam_NonIntegralValue_ExplicitError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				ScriptParameterHelper.InjectParameters("// @param a : int = 0",
					new Dictionary<string, object> { ["a"] = 1.5f }));
			StringAssert.Contains("'a'", ex.Message, "报错必须点名参数");
			StringAssert.Contains("never silently truncated", ex.Message);
		}

		[Test]
		public void FloatParam_IntValue_CoercedToFloat()
		{
			// 反向失真同样修复：JSON 3 落进 :float → 3f，3/2=1.5 浮点除（偶数值无法区分整除/浮点，故用奇数）
			var result = Run("// @param ratio : float = 1.5",
				new Dictionary<string, object> { ["ratio"] = 3 },
				"return ratio / 2;");
			Assert.AreEqual(1.5f, result);
		}

		[Test]
		public void BadDefaultValue_ExplicitError()
		{
			// 默认值同样过收敛：:int 默认 "abc" 此前静默变成字符串字面量，现在显式报错
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				ScriptParameterHelper.InjectParameters("// @param a : int = abc",
					new Dictionary<string, object>()));
			StringAssert.Contains("'a'", ex.Message);
		}

		[Test]
		public void StringParam_NonStringValue_ExplicitError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				ScriptParameterHelper.InjectParameters("// @param name : string = \"x\"",
					new Dictionary<string, object> { ["name"] = 5 }));
			StringAssert.Contains("'name'", ex.Message);
		}
	}
}
