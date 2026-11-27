#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;
using UnityUse.Runtime.Commands;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// 惰性返回值经真实命令链路（UnityUseCmdHandler.Handle → execute_code → 响应序列化）的回归
	///（NU-100）。执行层的语义见 ExecutorLazyReturnTests；这里锁定的是 agent 实际拿到的线上报文：
	/// 此前 `return xs.Select(...)` 会让整个响应塌成兜底信封。
	/// </summary>
	[TestFixture]
	public class ExecuteCodeLazyResultTests
	{
		private static readonly Regex AuditLine = new Regex(@"\[UCMD\] execute_code \(\d+ chars\):");
		private static readonly Regex ScriptFailed = new Regex(@"\[UCMD\] Script failed");

		/// <summary>LogAssert 需要 log scope——headless 反射 runner 没有时跳过注册（两边兼容）。</summary>
		private static void ExpectLog(LogType type, Regex pattern)
		{
			try { LogAssert.Expect(type, pattern); }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		/// <summary>经完整命令链路执行，返回 result 字段（脚本的 ExecuteScriptResult）。</summary>
		private static JObject ExecuteCode(string code)
		{
			var handler = new UnityUseCmdHandler();
			handler.RegisterCommand("execute_code", ScriptCommands.ExecuteCode);
			var request = JsonConvert.SerializeObject(new
			{
				id = "lazy",
				command = "execute_code",
				parameters_json = JsonConvert.SerializeObject(new { code })
			});
			return (JObject)JObject.Parse(handler.Handle(request))["result"]!;
		}

		[Test]
		public void ReturnedSelect_IsDeliveredAsAnArray_WithTheImplicitHint()
		{
			ExpectLog(LogType.Log, AuditLine);
			var result = ExecuteCode(
				"using System.Linq;\n" +
				"var paths = new List<string> { \"a/b.txt\", \"c/d.txt\" };\n" +
				"return paths.Select(p => System.IO.Path.GetFileName(p));");

			Assert.IsTrue((bool)result["success"]!, result.ToString());
			var values = result["data"]!["return_value"]!;
			Assert.AreEqual(JTokenType.Array, values.Type);
			Assert.AreEqual("b.txt", (string)values[0]!);
			Assert.AreEqual("d.txt", (string)values[1]!);
			Assert.IsTrue(result["llm_hints"]!.Any(h => (string?)h["code"] == "LAZY_SEQUENCE_MATERIALIZED"),
				"隐式实体化必须在提示里说明");
		}

		[Test]
		public void ReturnedSelect_NestedInAnObjectLiteral_IsDelivered()
		{
			ExpectLog(LogType.Log, AuditLine);
			var result = ExecuteCode(
				"using System.Linq;\n" +
				"var paths = new List<string> { \"a/b.txt\", \"c/d.txt\" };\n" +
				"return new { count = paths.Count, names = paths.Select(p => System.IO.Path.GetFileName(p)) };");

			Assert.IsTrue((bool)result["success"]!, result.ToString());
			var returned = result["data"]!["return_value"]!;
			Assert.AreEqual(2, (int)returned["count"]!);
			Assert.AreEqual("d.txt", (string)returned["names"]![1]!);
		}

		[Test]
		public void ReturnedSequenceOverTheLimit_IsAScriptError_NotAFallbackEnvelope()
		{
			ExpectLog(LogType.Log, AuditLine);
			ExpectLog(LogType.Error, ScriptFailed);
			var result = ExecuteCode(
				"using System.Linq;\n" +
				"return Enumerable.Range(0, 500).Select(x => x * 2);");

			Assert.IsFalse((bool)result["success"]!, "超过隐式上限：不截断、不静默返回部分结果");
			var error = result["errors"]![0]!;
			Assert.AreEqual(2, (int)error["line"]!, "位置=产出返回值的 return 语句");
			StringAssert.Contains("more than 100 elements", (string)error["message"]!);
			StringAssert.Contains(".Skip(n).Take(100).ToList()", (string)error["message"]!);
		}

		[Test]
		public void ReturnedExplicitListOverTheLimit_IsAScriptError_NotAFallbackEnvelope()
		{
			// 上限对显式列表同样生效：只拦惰性那条路的话，一个 .ToList() 就绕过去了
			ExpectLog(LogType.Log, AuditLine);
			ExpectLog(LogType.Error, ScriptFailed);
			var result = ExecuteCode("using System.Linq;\nreturn Enumerable.Range(0, 500).ToList();");

			Assert.IsFalse((bool)result["success"]!);
			var error = result["errors"]![0]!;
			Assert.AreEqual(2, (int)error["line"]!, "位置=产出返回值的 return 语句");
			StringAssert.Contains("with 500 elements, above the returned-sequence limit of 100", (string)error["message"]!);
			StringAssert.Contains("Max Returned Sequence", (string)error["message"]!);
			StringAssert.StartsWith("<return value withheld", (string)result["data"]!["return_value"]!);
		}

		[Test]
		public void FailureAfterALazyExpression_DeliversTheRealError()
		{
			// 失败响应的 return_value 是最后一条语句级表达式的值——此处是一个惰性序列。
			// 此前这个响应在序列化时才枚举它，真实错误被兜底信封整个吃掉
			ExpectLog(LogType.Log, AuditLine);
			ExpectLog(LogType.Error, ScriptFailed);
			var result = ExecuteCode(
				"using System.Linq;\n" +
				"var nums = new List<int> { 1, 2 };\n" +
				"nums.Where(x => x > 1);\n" +
				"var a = new int[1];\n" +
				"var y = a[5];\n" +
				"return y;");

			Assert.IsFalse((bool)result["success"]!);
			StringAssert.Contains("Index", (string)result["errors"]![0]!["message"]!);
			StringAssert.Contains("not evaluated", (string)result["data"]!["return_value"]!);
		}
	}
}
