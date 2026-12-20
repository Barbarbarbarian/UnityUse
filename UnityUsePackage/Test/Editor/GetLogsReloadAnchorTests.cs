#if UNITY_EDITOR
using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// get_logs 的域重载锚点（NU-84）：--since=reload = "最近一次域边界之后"。
	/// 锚值在共享管线（GetLogsCore.TryPrepare）经 SinceAnchorResolver 解析——Editor
	/// 侧注册（SessionState 持久的边界时间戳，beforeAssemblyReload 盖章），Player 不
	/// 注册、锚名走定向错误（无域重载概念，静默降级会破坏轮询切分契约）。
	/// 域重载本身无法在测试里触发——锚机制以 SessionState 直写模拟（同一存储路径）。
	/// </summary>
	[TestFixture]
	public class GetLogsReloadAnchorTests
	{
		private const string BoundaryKey = "UnityUse.Logs.DomainReloadBoundary";

		private static UnityUse.Editor.Commands.LogCommands.GetLogsResult Call(string json) =>
			UnityUse.Editor.Commands.LogCommands.GetLogs(json);

		[Test]
		public void ReloadAnchor_FiltersToEntriesAfterBoundary()
		{
			// 边界设到过去 → 之后的日志可见；设到未来 → 不可见（同一条日志两种结局）
			var marker = "nu84_reload_anchor_probe_" + Guid.NewGuid().ToString("N").Substring(0, 8);
			Debug.Log(marker + ":before");
			SessionState.SetString(BoundaryKey, DateTime.Now.AddSeconds(-5).ToString("o"));
			var afterPast = Call($"{{\"since\":\"reload\",\"filter\":\"{marker}\"}}");
			Assert.IsTrue(afterPast.success, afterPast.error);
			Assert.GreaterOrEqual(afterPast.count, 1, "边界在过去：边界后的条目可见");

			Debug.Log(marker + ":after");
			SessionState.SetString(BoundaryKey, DateTime.Now.AddSeconds(5).ToString("o"));
			var afterFuture = Call($"{{\"since\":\"reload\",\"filter\":\"{marker}\"}}");
			Assert.IsTrue(afterFuture.success, afterFuture.error);
			Assert.AreEqual(0, afterFuture.count, "边界在未来：条目按边界之后语义排除");
		}

		[Test]
		public void ReloadAnchor_WithoutResolver_IsEditorOnlyProtocolError()
		{
			// Player 形态：resolver 未注册 → 定向协议错误（不是静默降级，也不是裸解析失败）
			var saved = UnityUse.Runtime.RuntimeCommands.GetLogsCore.SinceAnchorResolver;
			UnityUse.Runtime.RuntimeCommands.GetLogsCore.SinceAnchorResolver = null;
			try
			{
				var result = Call("{\"since\":\"reload\"}");
				Assert.IsFalse(result.success);
				StringAssert.Contains("Editor-only", result.error);
				StringAssert.Contains("ISO 8601", result.error);
			}
			finally { UnityUse.Runtime.RuntimeCommands.GetLogsCore.SinceAnchorResolver = saved; }
		}

		[Test]
		public void IsoSince_Unchanged_And_InvalidSince_StillErrors()
		{
			var marker = "nu84_iso_probe_" + Guid.NewGuid().ToString("N").Substring(0, 8);
			Debug.Log(marker);
			var iso = DateTime.Now.AddSeconds(-5).ToString("o");
			var ok = Call($"{{\"since\":\"{iso}\",\"filter\":\"{marker}\"}}");
			Assert.IsTrue(ok.success, ok.error);
			Assert.GreaterOrEqual(ok.count, 1, "ISO 时间戳语义不变");

			var bad = Call("{\"since\":\"not-a-timestamp\"}");
			Assert.IsFalse(bad.success);
			StringAssert.Contains("Invalid since timestamp", bad.error);
			StringAssert.Contains("'reload'", bad.error, "解析失败文案提及锚名出路");
		}
	}
}
#endif
