using NUnit.Framework;
using UnityEngine;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 语义修复批次二（2026-10，BioMed R3/R4 评测实测驱动）：
	/// A1 struct 数组元素成员赋值原地生效（List 对照保持 CS1612 报错）；
	/// A2 浮点整值→枚举 cast（整型路径此前已可用——探针实证）；
	/// A3 字符串索引产出 System.Char + char→数值隐式转换；
	/// B `function &lt;type&gt; Name(...)` 返回类型形态可解析可调用；
	/// C 512 对象上限只计 UnityEngine.Object 派生实例（值类型临时量不计）。
	/// A4（RenderSettings.ambientMode.ToString() 静态属性→实例方法链）实测已可用，无需修复。
	/// </summary>
	[TestFixture]
	public class ExecutorBatch2SemanticsTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region A1 struct 数组元素成员赋值

		[Test]
		public void StructArray_ElementMemberAssign_TakesEffect()
		{
			// 此前对元素副本 SetProperty 后静默丢弃（读回旧值 1）
			var result = _testHelper.ExecuteScript(
				"var arr = new Vector3[2];\narr[0] = new Vector3(1, 1, 1);\narr[0].x = 42;\nreturn arr[0].x;");
			Assert.AreEqual(42f, result);
		}

		[Test]
		public void StructArray_ElementMemberCompoundAssign_TakesEffect()
		{
			var result = _testHelper.ExecuteScript(
				"var arr = new Vector3[2];\narr[0] = new Vector3(1, 1, 1);\narr[0].x += 10;\nreturn arr[0].x;");
			Assert.AreEqual(11f, result);
		}

		[Test]
		public void StructArray_NestedMemberChain_TakesEffect()
		{
			// 嵌套 struct 链：Bounds.center 是 Vector3 字段——b[0].center.x = v 逐层副本写回
			var result = _testHelper.ExecuteScript(
				"var bs = new Bounds[1];\nbs[0] = new Bounds(new Vector3(1, 1, 1), new Vector3(2, 2, 2));\nbs[0].center.x = 42;\nreturn bs[0].center.x;");
			Assert.AreEqual(42f, result);
		}

		[Test]
		public void ListOfStruct_ElementMemberAssign_ThrowsCS1612Style()
		{
			// List<T> 索引器返回副本——C# 是 CS1612 编译错；保持响亮报错并给整元素替换写法
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"var l = new System.Collections.Generic.List<Vector3>();\nl.Add(new Vector3(1, 1, 1));\nl[0].x = 42;\nreturn l[0].x;"));
			StringAssert.Contains("CS1612", ex.Message);
			StringAssert.Contains("list[i] = e", ex.Message);
		}

		#endregion

		#region A2 浮点整值 → 枚举 cast

		[Test]
		public void EnumCast_IntLiteral_Works()
		{
			// 整型路径探针实证本就可用——回归锁定
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"return (BindingFlags)20 == (BindingFlags.Public | BindingFlags.Instance);"));
		}

		[Test]
		public void EnumCast_DoubleIntegralValue_Works()
		{
			// (16 + 4.0) 以 double 20 到达——此前 "Cannot cast 'Double' to 'BindingFlags'"
			Assert.AreEqual(true, _testHelper.ExecuteScript(
				"return (BindingFlags)(16 + 4.0) == (BindingFlags.Public | BindingFlags.Instance);"));
		}

		[Test]
		public void EnumCast_NonIntegralFloat_Throws()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript("return (BindingFlags)2.5;"));
			StringAssert.Contains("Cannot cast", ex.Message);
		}

		#endregion

		#region A3 字符串索引 → char

		[Test]
		public void StringIndex_ComparedToCharLiteral_IsTrue()
		{
			// 此前产出单字符 String，== 静默 False
			Assert.AreEqual(true, _testHelper.ExecuteScript("var s = \"abc\";\nreturn s[0] == 'a';"));
		}

		[Test]
		public void StringIndex_CastToInt_GivesCodePoint()
		{
			Assert.AreEqual(97, _testHelper.ExecuteScript("var s = \"abc\";\nreturn (int)s[0];"));
		}

		[Test]
		public void StringIndex_CharType_ViaGetType()
		{
			Assert.AreEqual("Char", _testHelper.ExecuteScript("var s = \"abc\";\nreturn s[0].GetType().Name;"));
		}

		#endregion

		#region B function <type> Name(...) 声明形态

		[Test]
		public void FunctionDecl_ReturnTypeAfterKeyword_ParsesAndCalls()
		{
			Assert.AreEqual(42f, _testHelper.ExecuteScript(
				"function float Scale(float x) {\n    return x * 2;\n}\nreturn Scale(21);"));
		}

		[Test]
		public void FunctionDecl_BareKeywordForm_StillWorks()
		{
			Assert.AreEqual(8, _testHelper.ExecuteScript(
				"function Double(x) {\n    return x * 2;\n}\nreturn Double(4);"));
		}

		[Test]
		public void FunctionDecl_VoidReturnTypeAfterKeyword_Parses()
		{
			var result = _testHelper.ExecuteScript(
				"function void LogIt(string msg) {\n    log(msg);\n}\nLogIt(\"typed-void-ok\");\nreturn \"done\";");
			Assert.AreEqual("done", result);
		}

		#endregion

		#region C 512 上限只计 UnityEngine.Object 派生

		[Test]
		public void ValueTypeTemporaries_DoNotCountTowardObjectLimit()
		{
			// 600 个 new Color + 600 个 new Vector3 曾直接触 512 上限（评测：1024px 纹理重写被迫逐行分批）
			var result = _testHelper.ExecuteScript(
				"var colors = new System.Collections.Generic.List<Color>();\n" +
				"for (var i = 0; i < 600; i++) {\n    colors.Add(new Color(1, 0, 0));\n}\n" +
				"var vecs = new Vector3[600];\n" +
				"for (var i = 0; i < 600; i++) {\n    vecs[i] = new Vector3(1, 2, 3);\n}\n" +
				"return colors.Count + vecs.Length;");
			Assert.AreEqual(1200, result);
		}

		[Test]
		public void UnityObjectCreations_StillCountTowardLimit()
		{
			// 对照：600 个 GameObject 仍触发上限，文案为新口径（只计 Unity 对象）
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => _testHelper.ExecuteScript(
					"var root = new GameObject(\"B2C_LIMIT_ROOT\");\n" +
					"for (var i = 0; i < 600; i++) {\n    var go = new GameObject(\"B2C_LIMIT_\" + i);\n    go.transform.SetParent(root.transform, false);\n}\nreturn \"unreachable\";"));
			StringAssert.Contains("UnityEngine.Object creation limit exceeded", ex.Message);
			StringAssert.Contains("value-type temporaries", ex.Message);
			// PARTIAL_RESULTS 语义：失败不回滚——测试自清半成品
			foreach (var go in UnityEngine.Object.FindObjectsOfType<GameObject>())
				if (go.name.StartsWith("B2C_LIMIT"))
					UnityEngine.Object.DestroyImmediate(go);
		}

		#endregion
	}
}
