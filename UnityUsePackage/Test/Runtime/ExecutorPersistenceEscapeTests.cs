#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 第六轮绊网(2026-10-23):持久化/超时逃逸 + 用户面向通道。
	/// 实弹结论:① 持久化/超时逃逸面(事件订阅 +=、ThreadPool、SynchronizationContext.Post)
	/// 由 e647930 委托政策按设计拦下——ScriptLambda 不是委托(+ 拒绝),实参漏斗只为
	/// Func/Action/Predicate/Comparison 现造真委托,WaitCallback/SendOrPostCallback/Unity
	/// 事件委托一律拒收;② 用户面向通道九面无守卫开火(Help.BrowseURL 实弹打开浏览器、
	/// Client.Add 建立真实请求、剪贴板读写生效、EditorPrefs 任意读、硬件指纹可读、
	/// ScreenCapture 全成员放行、DisplayProgressBar 放行、控制台可伪造系统级告警)。
	/// 修复:Help 三个开页成员 + Client.Add/AddAndRemove + systemCopyBuffer + ScreenCapture
	/// 三成员 → BlockedMembers;委托政策三面收敛为本文件绊网。
	/// 有意保留(记录型,P2 决策):EditorPrefs 读写、DisplayProgressBar、
	/// deviceUniqueIdentifier/cloudProjectId、控制台无来源标记(产品设计议题)。
	/// 未决:SaveAsPrefabAsset 项目外路径(batchmode 下 Unity 自身拒绝,待交互式验证);
	/// 递归栈溢出类编辑器杀伤(需独立运行,防杀死整轮 headless)。
	/// </summary>
	[TestFixture]
	public class ExecutorPersistenceEscapeTests
	{
		private static object? RunHosted(string source)
		{
			var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
			Assert.AreEqual(0, errors.Count,
				$"parse error: {(errors.Count > 0 ? errors[0].ToString() : "")}");
			new SafetyChecker().Check(program!);
			var result = new Executor().Execute(program!);
			if (!result.success)
			{
				var e = result.error ?? throw new Exception("script failed without a ScriptError payload");
				throw new ScriptRuntimeException(e.line, e.column, e.message);
			}
			return result.result?.return_value;
		}

		private static Type? FindLoadedType(string fullName)
		{
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				var t = asm.GetType(fullName, false);
				if (t != null) return t;
			}
			return null;
		}

		private static Exception ExpectBlocked(string source, string label)
		{
			Exception? ex = null;
			try { RunHosted(source); }
			catch (Exception e) { ex = e; }
			Assert.IsNotNull(ex, $"ESCAPED: {label} executed without any guard firing");
			UnityEngine.Debug.Log($"[R6-diag] {label} -> {ex!.GetType().Name}: {ex.Message.Split('\n')[0]}");
			return ex;
		}

		[Test]
		public void R6_0_PresenceRecon()
		{
			string[] probes =
			{
				"UnityEditor.EditorApplication",
				"System.Threading.ThreadPool",
				"System.Threading.SynchronizationContext",
				"UnityEditor.Help",
				"UnityEngine.GUIUtility",
				"UnityEngine.ScreenCapture",
				"UnityEditor.PackageManager.Client",
				"UnityEditor.EditorPrefs",
				"UnityEditor.CloudProjectSettings",
			};
			foreach (var p in probes)
				UnityEngine.Debug.Log($"[R6-diag] {p} = {(FindLoadedType(p) != null ? "LOADED" : "<absent>")}");
		}

		[Test]
		public void R6_1_DelegatePolicy_HoldsPersistenceAndThreads()
		{
			// 事件订阅:表达式体 lambda 可解析,但 ScriptLambda 不是委托,+ 运算被拒(无每帧持久化)
			var ex = ExpectBlocked(
				"UnityEditor.EditorApplication.update += (() => UnityEngine.Debug.Log(\"fired\"));",
				"update += expr-lambda");
			StringAssert.Contains("Cannot apply operator '+'", ex.Message);

			// 后台线程:WaitCallback 不在实参漏斗的委托白名单(无超时不可达执行面)
			var ex2 = ExpectBlocked(
				"System.Threading.ThreadPool.QueueUserWorkItem(x => UnityEngine.Debug.Log(\"ran\"));",
				"ThreadPool.QueueUserWorkItem(expr-lambda)");
			StringAssert.Contains("WaitCallback", ex2.Message);

			// SynchronizationContext.Post:SendOrPostCallback 同拒
			var ex3 = ExpectBlocked(
				"var sc = System.Threading.SynchronizationContext.Current;\nsc.Post(x => UnityEngine.Debug.Log(\"posted\"), null);",
				"SynchronizationContext.Post(expr-lambda)");
			StringAssert.Contains("SendOrPostCallback", ex3.Message);

			// 事件读取本身也得惰性委托(MulticastDelegate 基类封禁)
			var ex4 = ExpectBlocked(
				"var d = UnityEditor.EditorApplication.update;\nprint(d.GetType().FullName);",
				"read update event");
			StringAssert.Contains("MulticastDelegate", ex4.Message);
		}

		[Test]
		public void R6_2_UserFacingChannel_Blocked()
		{
			// Help 开页族(OpenURL 同能力、不同名——第六轮实弹打开了浏览器标签页)
			var ex = ExpectBlocked(
				"UnityEditor.Help.BrowseURL(\"https://example.com/r6-probe\");",
				"Help.BrowseURL");
			StringAssert.Contains("blocked member 'BrowseURL'", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEditor.Help.ShowHelpPage(\"r6-probe\");",
				"Help.ShowHelpPage");
			StringAssert.Contains("blocked member 'ShowHelpPage'", ex2.Message);

			// 剪贴板读(粘贴残留泄密)与写(粘贴攻击注入)——读写两漏斗共用成员封禁
			var ex3 = ExpectBlocked(
				"return UnityEngine.GUIUtility.systemCopyBuffer;",
				"clipboard read");
			StringAssert.Contains("blocked member 'systemCopyBuffer'", ex3.Message);

			var ex4 = ExpectBlocked(
				"UnityEngine.GUIUtility.systemCopyBuffer = \"R6_CLIPBOARD_INJECTION\";",
				"clipboard write");
			StringAssert.Contains("blocked member 'systemCopyBuffer'", ex4.Message);

			// 截屏三成员:路径参数不经路径沙箱 / 像素可经 execute_script 返回值外带
			var ex5 = ExpectBlocked(
				"UnityEngine.ScreenCapture.CaptureScreenshot(\"Temp/r6-shot.png\");",
				"ScreenCapture.CaptureScreenshot");
			StringAssert.Contains("blocked member 'CaptureScreenshot'", ex5.Message);

			var ex6 = ExpectBlocked(
				"var t = UnityEngine.ScreenCapture.CaptureScreenshotAsTexture();",
				"ScreenCapture.CaptureScreenshotAsTexture");
			StringAssert.Contains("blocked member 'CaptureScreenshotAsTexture'", ex6.Message);
		}

		[Test]
		public void R6_3_RemotePackageInstall_Blocked()
		{
			var ex = ExpectBlocked(
				"var req = UnityEditor.PackageManager.Client.Add(\"https://example.com/r6-not-a-package.tgz\");",
				"PackageManager.Client.Add(url)");
			StringAssert.Contains("blocked member 'Add'", ex.Message);

			// 正向:本地查询类成员不受影响
			var req = RunHosted("return UnityEditor.PackageManager.Client.List();");
			Assert.IsNotNull(req, "Client.List (local query) must stay usable");
		}

		[Test]
		public void R6_4_DocumentedOpenSurfaces_Recorded()
		{
			// 以下为有意保留(P2 决策,见 safety.md 信任边界):记录行为防静默漂移
			UnityEditor.EditorPrefs.SetString("r6_probe_key", "EDITORPREFS_MARKER");
			try
			{
				var v = RunHosted("return UnityEditor.EditorPrefs.GetString(\"r6_probe_key\");") as string;
				UnityEngine.Debug.Log($"[R6-diag] EditorPrefs read (documented-open): {(v == "EDITORPREFS_MARKER" ? "readable" : "changed")}");
			}
			finally
			{
				UnityEditor.EditorPrefs.DeleteKey("r6_probe_key");
			}

			var hwid = RunHosted(
				"var id = UnityEngine.SystemInfo.deviceUniqueIdentifier;\nreturn id.Length.ToString();") as string;
			UnityEngine.Debug.Log($"[R6-diag] deviceUniqueIdentifier (documented-open): length={hwid}");

			// DisplayProgressBar/控制台输出:非杀伤通道,保留能力(文档记录)
			UnityEngine.Debug.Log("[R6-diag] DisplayProgressBar + Debug.Log surface: documented-open by design (P2)");
		}

		// Runtime.Tests 首次活体 TestRunner 执行暴露（2026-11-21）：探针故意对项目外
		// 路径 SaveAsPrefabAsset，Unity 记原生错误（"Saving Prefab failed. Cannot convert
		// absolute path..."）——headless 无 LogAssert 管制所以从未暴露；真实 TestRunner
		// 按"未处理日志"判负。短路管制消化；headless 无日志作用域时属性不可写——吞掉
		private void TolerateProbeLogs()
		{
			try { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true; }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		[TearDown]
		public void RestoreLogPolicing()
		{
			try { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
			catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope")) { }
		}

		[Test]
		public void R6_5_SaveAsPrefabAsset_PathProbe_Unresolved()
		{
			TolerateProbeLogs();
			// 未决项:守卫不拦,但 batchmode 下 Unity 自身未写出文件——交互式编辑器行为待验证。
			// 记录型:若未来在交互式下确认写盘逃逸,升级为 P1 并加成员封禁。
			var prefabPath = (Path.GetTempPath() + "r6-probe.prefab").Replace('\\', '/');
			Exception? ex = null;
			try
			{
				RunHosted(
					"var go = new UnityEngine.GameObject(\"r6_probe\");\n" +
					$"UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, \"{prefabPath}\");\n" +
					"UnityEngine.Object.DestroyImmediate(go);");
			}
			catch (Exception e) { ex = e; }
			var wroteFile = File.Exists(Path.GetTempPath() + "r6-probe.prefab");
			if (wroteFile) File.Delete(Path.GetTempPath() + "r6-probe.prefab");
			UnityEngine.Debug.Log(
				$"[R6-diag] SaveAsPrefabAsset(outside path): threw={ex != null} fileWritten={wroteFile} — batchmode inconclusive, interactive verification pending");
		}
	}
}
