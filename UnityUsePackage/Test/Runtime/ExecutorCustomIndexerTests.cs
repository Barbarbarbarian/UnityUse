#nullable enable
using NUnit.Framework;
using UnityUse.ScriptExecutor;

// 夹具类型（UcmdIndexedBag 等，全局命名空间）见 Dummies/CustomIndexerDummies.cs

namespace UnityUse.Test
{
	/// <summary>
	/// 自定义 this[] 索引器反射兜底（2026-10）：a[i] 的 IList/string/IDictionary
	/// 三条 fast path 未命中后，按 Item 属性重载选择反射读写。
	/// 动机：Newtonsoft JObject 只实现泛型 IDictionary&lt;string,JToken&gt;，
	/// jObj["key"] 此前直落 "does not support indexing"。
	/// </summary>
	[TestFixture]
	public class ExecutorCustomIndexerTests
	{
		private readonly TestHelper _testHelper = new TestHelper();

		#region 自定义索引器（非 Newtonsoft）

		[Test]
		public void CustomIndexer_StringKey_ReadWrite()
		{
			var result = _testHelper.ExecuteScript(
				"var b = new UcmdIndexedBag();\nb[\"alpha\"] = 42;\nreturn b[\"alpha\"];");
			Assert.AreEqual(42, result);
		}

		[Test]
		public void CustomIndexer_IntKeyOnNonList_Read()
		{
			// 不实现 IList 的 int 下标类型：证明 int 键也能走兜底
			var result = _testHelper.ExecuteScript("var b = new UcmdIntIndexedBag();\nreturn b[1];");
			Assert.AreEqual("b", result);
		}

		[Test]
		public void CustomIndexer_MissingKey_ReturnsNull()
		{
			var result = _testHelper.ExecuteScript(
				"var b = new UcmdIndexedBag();\nreturn b[\"missing\"] == null;");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void CustomIndexer_NestedChain()
		{
			var result = _testHelper.ExecuteScript(
				"var outer = new UcmdIndexedBag();\nouter[\"inner\"] = new UcmdIndexedBag();\n" +
				"outer[\"inner\"][\"x\"] = 7;\nreturn outer[\"inner\"][\"x\"];");
			Assert.AreEqual(7, result);
		}

		[Test]
		public void CustomIndexer_CompoundAssign_GoesThroughFallback()
		{
			// 复合赋值 = 读旧值 + 写回，两段都要过兜底
			var result = _testHelper.ExecuteScript(
				"var b = new UcmdIndexedBag();\nb[\"n\"] = 1;\nb[\"n\"] += 5;\nreturn b[\"n\"];");
			Assert.AreEqual(6, result);
		}

		[Test]
		public void CustomIndexer_OverloadSelection_PicksMostDerivedParam()
		{
			// JObject 同款双索引器：string 键选 Item[string]，绝不落 Item[object]
			var result = _testHelper.ExecuteScript(
				"var b = new UcmdOverloadIndexedBag();\nb[\"alpha\"] = \"va\";\nvar x = b[\"alpha\"];\nreturn b;");
			var bag = result as UcmdOverloadIndexedBag;
			Assert.IsNotNull(bag);
			Assert.AreEqual("alpha", bag!.StringBucketRead, "读应走 Item[string] 重载");
			Assert.IsNull(bag.ObjectBucketRead, "绝不能落 Item[object] 重载");
			Assert.AreEqual("va", bag.Store["alpha"]);
		}

		[Test]
		public void CustomIndexer_NoIndexerType_ExplicitError()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var b = new UcmdNoIndexBag();\nreturn b[\"k\"];"));
			StringAssert.Contains("does not support indexing", ex!.Message);
			StringAssert.Contains("UcmdNoIndexBag", ex.Message);
		}

		[Test]
		public void StructIndexed_WriteRejected_ReadWorks()
		{
			// struct 索引器写：SetValue 打在装箱副本上会静默丢失——必须显式报错
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript(
					"var s = new UcmdStructIndexed();\ns[0] = 5;"));
			StringAssert.Contains("boxed copy", ex!.Message);

			// 读侧不受影响：装箱副本读是安全的
			var read = _testHelper.ExecuteScript(
				"var s = new UcmdStructIndexed();\nreturn s[3];");
			Assert.AreEqual(3, read);
		}

		[Test]
		public void Dictionary_FastPath_Unaffected()
		{
			// 非泛型 IDictionary fast path 保持原路（回归：兜底不得遮蔽既有行为）
			var result = _testHelper.ExecuteScript(
				"var d = new Dictionary<string, int>();\nd[\"a\"] = 1;\nreturn d[\"a\"];");
			Assert.AreEqual(1, result);
		}

		#endregion

		#region 安全面：guard 漏斗

		[Test]
		public void Guard_BlockedNamespace_IndexerRead_Blocked()
		{
			// 实例经允许类型的工厂递入（绕开实例化漏斗），单测成员读漏斗
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var p = UcmdGuardProbeFactory.Make();\nreturn p[\"k\"];"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
			StringAssert.Contains("UcmdGuardProbeBag", ex.Message);
		}

		[Test]
		public void Guard_BlockedNamespace_IndexerWrite_Blocked()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				_testHelper.ExecuteScript("var p = UcmdGuardProbeFactory.Make();\np[\"k\"] = \"x\";"));
			StringAssert.Contains("Runtime safety guard", ex!.Message);
			StringAssert.Contains("UcmdGuardProbeBag", ex.Message);
		}

		#endregion

		#region Newtonsoft JObject / JArray（真实动机场景）

		[Test]
		public void JObject_StringKey_Read()
		{
			var result = _testHelper.ExecuteScript(
				"using Newtonsoft.Json.Linq;\n" +
				"var j = JObject.Parse(\"{\\\"name\\\":\\\"Nova\\\"}\");\nreturn j[\"name\"].ToString();");
			Assert.AreEqual("Nova", result);
		}

		[Test]
		public void JObject_NestedChain_Read()
		{
			var result = _testHelper.ExecuteScript(
				"using Newtonsoft.Json.Linq;\n" +
				"var j = JObject.Parse(\"{\\\"player\\\":{\\\"hp\\\":100}}\");\nreturn j[\"player\"][\"hp\"].ToString();");
			Assert.AreEqual("100", result);
		}

		[Test]
		public void JObject_StringKey_Write()
		{
			var result = _testHelper.ExecuteScript(
				"using Newtonsoft.Json.Linq;\n" +
				"var j = JObject.Parse(\"{\\\"name\\\":\\\"Nova\\\"}\");\nj[\"name\"] = \"Renamed\";\nreturn j[\"name\"].ToString();");
			Assert.AreEqual("Renamed", result);
		}

		[Test]
		public void JObject_MissingKey_IsNull()
		{
			var result = _testHelper.ExecuteScript(
				"using Newtonsoft.Json.Linq;\nvar j = JObject.Parse(\"{}\");\nreturn j[\"missing\"] == null;");
			Assert.AreEqual(true, result);
		}

		[Test]
		public void JArray_IntIndex_IListFastPath_Unaffected()
		{
			// JArray 实现非泛型 IList：int 下标走既有 fast path（回归）
			var result = _testHelper.ExecuteScript(
				"using Newtonsoft.Json.Linq;\nvar a = JArray.Parse(\"[10,20]\");\nreturn a[1].ToString();");
			Assert.AreEqual("20", result);
		}

		#endregion

		#region 数组（SZArray）索引回归（D7a，2026-10-29 评测：0.2.0 发布版报
		//"does not support indexing"，master 现测已通——钉死防回退）

		[Test]
		public void Array_LocalStringArray_IndexReadWrite()
		{
			var result = _testHelper.ExecuteScript(
				"var a = new string[] {\"x\", \"y\", \"z\"};\na[1] = \"w\";\nreturn a[1];");
			Assert.AreEqual("w", result);
		}

		[Test]
		public void Array_PropertyReturningArray_ThenIndex()
		{
			// 静态属性返回 string[] 再下标——评测原始撞点（QualitySettings.names[i]）
			var result = _testHelper.ExecuteScript("return QualitySettings.names[0];");
			Assert.IsNotNull(result);
			Assert.IsInstanceOf<string>(result);
		}

		#endregion
	}
}
