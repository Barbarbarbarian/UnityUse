#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
	/// <summary>
	/// NU-126：log/print/warn/error 的集合实参按元素渲染——.NET 类型名
	/// （List`1[System.String]）对 agent 零信息量，listAssemblies 的返回值此前只能
	/// string.Join 或 return。锁定：List/数组元素 join、上限截断注明总数、字典 k=v、
	/// 嵌套集合递归、非集合实参观感不变（字符串原样、GameObject 等 ToString 不动）。
	/// </summary>
	[TestFixture]
	public class ExecutorLogCollectionRenderingTests {
		private ExecutionContext? _captured;

		private List<string> RunOutput(string script) {
			_captured = null;
			new TestHelper().ExecuteScript(script, ctx => _captured = ctx);
			return _captured!.Result.output;
		}

		private static string Last(List<string> output) => output[^1];

		[Test]
		public void Log_List_RendersElements() {
			var output = RunOutput(
				"var names = new List<string>();\n" +
				"names.Add(\"alpha\"); names.Add(\"beta\");\n" +
				"log(names);\nreturn 1;");
			Assert.AreEqual("[alpha, beta]", Last(output));
		}

		[Test]
		public void Log_Array_RendersElements() {
			var output = RunOutput("var arr = new int[] { 7, 8, 9 };\nlog(arr);\nreturn 1;");
			Assert.AreEqual("[7, 8, 9]", Last(output));
		}

		[Test]
		public void Log_TruncatesBeyondCap_WithTotalCount() {
			var output = RunOutput(
				"var xs = new List<int>();\n" +
				"for (var i = 0; i < 25; i++) { xs.Add(i); }\n" +
				"log(xs);\nreturn 1;");
			Assert.AreEqual("[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, … (+5 more, 25 total)]",
				Last(output), "截断必须注明被省略的数量与总数");
		}

		[Test]
		public void Log_Dictionary_RendersKeyValuePairs() {
			var output = RunOutput(
				"var d = new Dictionary<string, int>();\n" +
				"d[\"k1\"] = 1; d[\"k2\"] = 2;\n" +
				"log(d);\nreturn 1;");
			Assert.AreEqual("{k1=1, k2=2}", Last(output));
		}

		[Test]
		public void Log_NestedCollection_RendersRecursively() {
			var output = RunOutput(
				"var inner = new List<int>();\n" +
				"inner.Add(1); inner.Add(2);\n" +
				"var outer = new List<List<int>>();\n" +
				"outer.Add(inner);\n" +
				"log(outer);\nreturn 1;");
			Assert.AreEqual("[[1, 2]]", Last(output));
		}

		[Test]
		public void Log_MultiArg_StringArgUnchanged_CollectionRendered() {
			var output = RunOutput(
				"var names = new List<string>();\n" +
				"names.Add(\"alpha\");\n" +
				"log(\"asms=\", names);\nreturn 1;");
			Assert.AreEqual("asms= [alpha]", Last(output));
		}

		[Test]
		public void Warn_Error_SameCollectionRendering() {
			// 正式 Unity Test Runner 下 LogAssert 对未 Expect 的 Error 级日志判失败（headless 反射
			// runner 无 log scope，Expect 抛 "No log scope"——防御性包裹，两边兼容；Console 侧是
			// 渲染后的裸消息，output 才带 [Warning]/[Error] 前缀）
			try {
				UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, "[alpha]");
				UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, "[alpha]");
			}
			catch (System.InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }

			var output = RunOutput(
				"var names = new List<string>();\n" +
				"names.Add(\"alpha\");\n" +
				"warn(names); error(names);\nreturn 1;");
			Assert.AreEqual("[Warning] [alpha]", output[^2]);
			Assert.AreEqual("[Error] [alpha]", output[^1]);
		}

		[Test]
		public void NonCollectionArgs_Unchanged() {
			var output = RunOutput("log(\"plain\", 42, true);\nreturn 1;");
			Assert.AreEqual("plain 42 True", Last(output), "非集合实参维持既有 ToString 观感");
		}

		[Test]
		public void Log_NullElementsAndNullArg() {
			var output = RunOutput(
				"var xs = new List<string>();\n" +
				"xs.Add(null); xs.Add(\"x\");\n" +
				"log(xs);\nreturn 1;");
			Assert.AreEqual("[null, x]", Last(output));
		}
	}
}
