#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Models;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// get_object --props 字段过滤测试（2026-10）：按名精确匹配（忽略大小写；条目 key 去
	/// m_ 前缀后比较——localPosition 匹配 m_LocalPosition），未命中名进结果 missing 列表；
	/// 不带 props 时全量转储行为不变。
	/// </summary>
	[TestFixture]
	public class GetObjectPropsTests
	{
		private GameObject _go = null!;

		[SetUp]
		public void SetUp()
		{
			_go = new GameObject("XC_PROPS_TARGET");
			_go.transform.position = new Vector3(1.5f, 2.5f, 3.5f);
		}

		[TearDown]
		public void TearDown()
		{
			if (_go != null) Object.DestroyImmediate(_go);
		}

		/// <summary>get_object 参数 JSON（instance_id + 可选 props 数组）——测试程序集不引用 Newtonsoft，手工拼。</summary>
		private static object GetObject(int instanceId, string? propsJson = null)
		{
			var json = $"{{\"instance_id\": {instanceId}" +
			           (propsJson != null ? $", \"props\": {propsJson}" : "") + "}";
			return SceneCommands.GetObject(json);
		}

		[Test]
		public void Props_LowercaseRequest_MatchesSerializedField()
		{
			// 大小写不敏感 + m_ 前缀剥离：请求 "localposition" 命中 Transform 的 m_LocalPosition
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID(), "[\"localposition\"]");

			var transformDetail = info.componentDetails.Single(d => d.type == "Transform");
			var keys = transformDetail.property_entries!.Select(e => e.key).ToList();
			Assert.Contains("m_LocalPosition", keys);
			// 只保留命中（+元条目），不再全量
			Assert.IsTrue(keys.Count <= 2, $"过滤后不应全量: {string.Join(",", keys)}");
			Assert.IsNull(info.missing ?? null, "命中时无 missing");
		}

		[Test]
		public void Props_RotationField_CarriesEulerNote()
		{
			// 字段挂载注记（2026-10-09 假字段清理）：请求真字段 m_LocalRotation 即获得派生欧拉注记，
			// 无需知道任何派生键名；重建文本同样带注记行
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID(), "[\"m_LocalRotation\"]");

			var transformDetail = info.componentDetails.Single(d => d.type == "Transform");
			var rotationEntry = transformDetail.property_entries!.Single(e => e.key == "m_LocalRotation");
			StringAssert.Contains("euler:", rotationEntry.note ?? "", "旋转条目应带 euler 注记");
			StringAssert.Contains("── euler:", transformDetail.properties, "重建文本应含注记行");
			Assert.IsNull(info.missing ?? null, "真字段命中，无 missing");
		}

		[Test]
		public void Props_DerivedFakeNames_NoLongerMatch_AsIsSemantics()
		{
			// as-is 词汇（无别名）：rotation_euler/layout_source 不再是可请求的字段——照实进 missing。
			// agent 反馈的根因正是假字段名不可猜且误导；现在获取欧拉只需请求 m_LocalRotation
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID(), "[\"rotation_euler\", \"eulerAngles\", \"nope\"]");

			Assert.IsNotNull(info.missing);
			CollectionAssert.AreEqual(new[] { "rotation_euler", "eulerAngles", "nope" }, info.missing,
				"派生假名与不存在名一样进 missing（严格 as-is，无别名）");
		}

		[Test]
		public void Props_FilteredTextProperties_RebuiltFromEntries()
		{
			// text 模式消费的 properties 字符串由命中条目重建，与 json 模式一致
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID(), "[\"localScale\"]");

			var transformDetail = info.componentDetails.Single(d => d.type == "Transform");
			StringAssert.Contains("m_LocalScale", transformDetail.properties);
			Assert.IsFalse(transformDetail.properties.Contains("m_LocalPosition"),
				"未请求字段不应出现在重建文本里");
		}

		[Test]
		public void NoProps_FullDump_Unchanged()
		{
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID());

			var transformDetail = info.componentDetails.Single(d => d.type == "Transform");
			Assert.Greater(transformDetail.property_entries!.Count, 3, "全量转储保持不变");
			Assert.IsNull(info.missing ?? null);
		}
	}
}
