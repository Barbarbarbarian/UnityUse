#nullable enable
using NUnit.Framework;
using UnityEngine;
using UnityUse.Runtime.Commands;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// D1 回归（2026-10-12 基准 T5：失败脚本响应携带 TMP 对象时序列化曾以进程级崩溃收场）。
	/// 现状核实：崩溃在当前 HEAD 三个变体（活 TMP/已销毁 TMP/Shader 资产）均无法复现——
	/// 保护此前是侥幸的而非显式的。本文件经 UnityUseCmdHandler.Handle 全链路（真实
	/// JsonSettings + UnityObjectConverter，测试程序集不直接引用 Newtonsoft）锁定纵深加固：
	/// ① 转换器对活对象/已销毁对象/资产对象全部安全收敛（fake-null 先行、整体 try/catch
	///    降级 stub、AssetDatabase 分支包裹）；
	/// ② Handle 的兜底信封：序列化失败时保留 id、声明"命令可能已执行"、指路 get_logs——
	///    而不是丢结果的 "Handler error"。
	/// 转换器运行环境=管道后台线程（离主线程），这正是原生 API 危险的根源。
	/// </summary>
	[TestFixture]
	public class ResponseSerializationHardeningTests
	{
		private static string Roundtrip(object payload)
		{
			var handler = new UnityUseCmdHandler();
			handler.RegisterCommand("payload", _ => payload);
			return handler.Handle("{\"id\":\"d1\",\"command\":\"payload\"}");
		}

		#region Converter：三类对象状态安全收敛

		[Test]
		public void Converter_LiveComponent_WritesDescriptor()
		{
			var go = new GameObject("D1T_live");
			try
			{
				var json = Roundtrip(go.AddComponent<BoxCollider>());
				StringAssert.Contains("\"_type\":\"BoxCollider\"", json);
				StringAssert.Contains("\"name\":\"D1T_live\"", json);
				StringAssert.Contains("instance_id", json);
			}
			finally
			{
				Object.DestroyImmediate(go);
			}
		}

		[Test]
		public void Converter_DestroyedComponent_WritesDestroyedStub()
		{
			// 失败脚本可能携带已销毁对象进响应（脚本内 DestroyImmediate 后抛错）——
			// fake-null 先行：不再触任何原生成员（name/gameObject 等）
			var go = new GameObject("D1T_dead");
			var comp = go.AddComponent<BoxCollider>();
			Object.DestroyImmediate(go);

			var json = Roundtrip(comp);
			StringAssert.Contains("\"_type\":\"BoxCollider\"", json);
			StringAssert.Contains("(destroyed)", json);
			StringAssert.Contains("instance_id", json, "销毁对象的 instance_id 仍可安全读取");
		}

		[Test]
		public void Converter_ShaderAsset_SerializesWithoutThrowing()
		{
			// 资产类对象走 AssetDatabase 分支（管道线程离主线程调用是文档级隐患）——
			// 包裹后拿不到 asset_path 就省略，绝不允许抛出。
			// Sprites/Default 内置于 Built-in 与 URP 两条管线（headless 宿主非 URP，URP/Lit 不存在）
			var shader = Shader.Find("Sprites/Default");
			Assert.IsNotNull(shader);
			var json = Roundtrip(shader!);
			StringAssert.Contains("\"_type\":\"Shader\"", json);
			StringAssert.Contains("instance_id", json);
		}

		[Test]
		public void Converter_InsideFailedScriptResponse_Payload_CarriesComponentSafely()
		{
			// 最接近 D1 现场的形态：失败响应的数据体携带组件对象（data.return_value）
			var go = new GameObject("D1T_payload");
			var comp = go.AddComponent<BoxCollider>();
			try
			{
				var json = Roundtrip(new
				{
					success = false,
					data = new { return_value = (object)comp },
					errors = new[] { new { line = 7, column = 1, message = "Null reference..." } }
				});
				StringAssert.Contains("\"_type\":\"BoxCollider\"", json, "失败响应携带组件对象应安全序列化为描述符");
			}
			finally
			{
				Object.DestroyImmediate(go);
			}
		}

		#endregion

		#region Handle 兜底信封

		[Test]
		public void Handle_SerializationFailure_ReturnsFallbackEnvelopeWithIdAndGuidance()
		{
			var handler = new UnityUseCmdHandler();
			handler.RegisterCommand("poison", _ => new
			{
				boom = new PoisonMember()   // getter 抛异常 → SerializeObject 失败 → 兜底信封
			});

			var json = handler.Handle("{\"id\":\"d1-test\",\"command\":\"poison\"}");

			StringAssert.Contains("\"id\":\"d1-test\"", json, "兜底信封必须保留请求 id 供客户端关联");
			StringAssert.Contains("\"success\":false", json);
			StringAssert.Contains("response failed to serialize", json);
			StringAssert.Contains("get_logs", json, "指引 agent 从控制台取回命令的实际错误/输出，而不是重跑");
		}

		[Test]
		public void Handle_NormalCommand_StillWorks()
		{
			var handler = new UnityUseCmdHandler();
			handler.RegisterCommand("ping", _ => new { pong = true });

			var json = handler.Handle("{\"id\":\"ok-1\",\"command\":\"ping\"}");
			StringAssert.Contains("\"success\":true", json);
			StringAssert.Contains("pong", json);
		}

		private sealed class PoisonMember
		{
			public string Boom => throw new System.InvalidOperationException("poison getter");
		}

		#endregion
	}
}
