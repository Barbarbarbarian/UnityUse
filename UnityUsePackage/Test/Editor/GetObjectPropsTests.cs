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
		public void Props_SupplementaryEntry_And_MissingList()
		{
			// rotation_euler 是 Transform 的补充条目（无 m_ 前缀）；nope 不存在 → 进 missing
			var info = (GameObjectInfo)GetObject(_go.GetInstanceID(), "[\"rotation_euler\", \"nope\"]");

			var transformDetail = info.componentDetails.Single(d => d.type == "Transform");
			Assert.Contains("rotation_euler", transformDetail.property_entries!.Select(e => e.key).ToList());
			Assert.IsNotNull(info.missing);
			CollectionAssert.AreEqual(new[] { "nope" }, info.missing, "未命中名按请求序列出");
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
