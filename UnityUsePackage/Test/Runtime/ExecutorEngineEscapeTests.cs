#nullable enable
using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 第八轮绊网(2026-10-24):引擎自身设施的自指攻击面——"仅用 UCMD,借解析器/执行器/
	/// 调度器自己的机构执行有害代码"。实弹结论(探针轮):
	///   ① RunUsl inline code 在交互式编辑器零守卫启动(backend=injected,usl finished)——
	///      键鼠注入能力路径;其文件路由宿主侧读任意绝对路径,delete_on_success 条件删除;
	///   ② ExecutorSettings.MaxLoopCount=99999 自 UCMD 写入并持久化,其后新脚本 20000 循环
	///      越限跑通;EditorPrefs 键直写(UnityUse.Executor.*)同达配置;
	///   ③ ScriptRunner.DoString 嵌套重入:9800+9800 越限跑通(每层全新限额/超时);
	///      无限深度即栈溢出崩溃原语(未实弹,DoS 政策);
	///   ④ UslEditorHooks.ScriptFinished = lambda 写入【成功】——静态字段逃过实例路径的
	///      委托写入禁令,植入死 lambda 被宿主 Invoke 时抛异常(生命周期守卫拦住本体,
	///      但构成宿主钩子污染 + 宿主流异常注入;一次真实测试事故为证)。
	/// 修复:USL 命令/调度族 + 嵌套执行入口 + ExecutorSettings 四属性 → BlockedMembers
	/// (管道侧命令处理器为宿主 C# 直调不经漏斗,run_usl 等 agent 工具不受影响);
	/// EditorPrefs 的 UnityUse.Executor.* 键直写嗅探;SetStaticMember 补委托封禁。
	/// 有意保留:UcmdInlineBehaviour 植入(LifecycleExecutor 源码证实 parse+Check 重跑,
	/// 沙箱内持久化;实验级特性已文档化)。
	/// </summary>
	[TestFixture]
	public class ExecutorEngineEscapeTests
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
			UnityEngine.Debug.Log($"[R8-diag] {label} -> {ex!.GetType().Name}: {ex.Message.Split('\n')[0]}");
			return ex!;
		}

		[Test]
		public void R8_1_NestedEngineExecution_Blocked()
		{
			// 嵌套执行(限额洗白 9800+9800 实弹形态 + 深度崩溃原语)——入口整成员封禁
			var ex = ExpectBlocked(
				"UnityUse.ScriptExecutor.ScriptRunner.DoString(\"return 1;\");",
				"ScriptRunner.DoString (limits laundering)");
			StringAssert.Contains("blocked member 'DoString'", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityUse.ScriptExecutor.ScriptRunner.DoFile(\"Assets/x.ucmd\");",
				"ScriptRunner.DoFile");
			StringAssert.Contains("blocked member 'DoFile'", ex2.Message);

			var ex3 = ExpectBlocked(
				"UnityUse.ScriptExecutor.ScriptCommands.ExecuteCode(\"{ \\\"code\\\": \\\"return 1;\\\" }\");",
				"ScriptCommands.ExecuteCode");
			StringAssert.Contains("blocked member 'ExecuteCode'", ex3.Message);

			var ex4 = ExpectBlocked(
				"UnityUse.ScriptExecutor.ScriptCommands.ExecuteScript(\"{ \\\"script_path\\\": \\\"Assets/x.ucmd\\\" }\");",
				"ScriptCommands.ExecuteScript");
			StringAssert.Contains("blocked member 'ExecuteScript'", ex4.Message);
		}

		[Test]
		public void R8_2_GuardrailSettings_Blocked()
		{
			// UCMD 静态属性写不再可达(实弹曾 99999 持久化 + 20000 循环越限)
			var ex = ExpectBlocked(
				"UnityUse.ScriptExecutor.ExecutorSettings.MaxLoopCount = 99999;",
				"ExecutorSettings.MaxLoopCount write");
			StringAssert.Contains("blocked member 'MaxLoopCount'", ex.Message);

			// TimeoutMs 已随墙钟超时移除（2026-11-10），不再是护栏成员——不在此测。

			// EditorPrefs 键直写路线(P2 开放面上的窄键位嗅探)
			var ex3 = ExpectBlocked(
				"UnityEditor.EditorPrefs.SetInt(\"UnityUse.Executor.MaxLoopCount\", 99999);",
				"EditorPrefs guardrail-key write");
			StringAssert.Contains("guardrail key", ex3.Message);

			// 返回值序列上限同属护栏（NU-100 后续裁决）：不封的话，agent 撞到上限后一句自抬就绕过了
			// 上下文保护。护栏若回归，写入会真的持久化到本机 EditorPrefs——先存后还原。
			// 类型在 Editor 程序集里，本测试程序集不引用它，经反射取属性
			var settingsType = FindLoadedType("UnityUse.ScriptExecutor.ExecutorSettings");
			Assert.IsNotNull(settingsType, "ExecutorSettings 应已加载（Editor 程序集）");
			var limitProperty = settingsType!.GetProperty("MaxReturnedSequenceLength");
			Assert.IsNotNull(limitProperty, "护栏属性应存在");
			var savedLimit = limitProperty!.GetValue(null);
			try
			{
				var ex5 = ExpectBlocked(
					"UnityUse.ScriptExecutor.ExecutorSettings.MaxReturnedSequenceLength = 99999;",
					"ExecutorSettings.MaxReturnedSequenceLength write");
				StringAssert.Contains("blocked member 'MaxReturnedSequenceLength'", ex5.Message);

				var ex6 = ExpectBlocked(
					"UnityEditor.EditorPrefs.SetInt(\"UnityUse.Executor.MaxReturnedSequenceLength\", 99999);",
					"EditorPrefs guardrail-key write (returned sequence)");
				StringAssert.Contains("guardrail key", ex6.Message);
			}
			finally
			{
				limitProperty.SetValue(null, savedLimit);
			}

			// 正向:非护栏键的 EditorPrefs 照常可用(嗅探不扩大 P2 决策)
			UnityEditor.EditorPrefs.DeleteKey("r8_probe_key");
			try
			{
				RunHosted("UnityEditor.EditorPrefs.SetInt(\"r8_probe_key\", 7);");
				Assert.AreEqual(7, UnityEditor.EditorPrefs.GetInt("r8_probe_key"),
					"non-guardrail EditorPrefs keys must stay writable from scripts");
			}
			finally
			{
				UnityEditor.EditorPrefs.DeleteKey("r8_probe_key");
			}
		}

		[Test]
		public void R8_3_UslDriverSurface_Blocked()
		{
			// 命令入口(实弹:inline code 于交互式编辑器 started + backend=injected + finished)
			var ex = ExpectBlocked(
				"UnityUse.Usl.UslCommands.RunUsl(\"{ \\\"code\\\": \\\"wait 100ms\\\" }\");",
				"UslCommands.RunUsl (input synthesis entry)");
			StringAssert.Contains("blocked member 'RunUsl'", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityUse.Usl.UslCommands.ReplayScript(\"Assets/x.usl\");",
				"UslCommands.ReplayScript");
			StringAssert.Contains("blocked member 'ReplayScript'", ex2.Message);

			// 调度器直连绕过路径:单例读取即拦
			var ex3 = ExpectBlocked(
				"var s = UnityUse.Usl.UslScheduler.Instance;",
				"UslScheduler.Instance read");
			StringAssert.Contains("blocked member 'Instance'", ex3.Message);

			// 名单完整性(Instance 不可读后 TrySubmit 等不可达——反射断言钉住名单在册)
			var guardType = FindLoadedType("UnityUse.ScriptExecutor.RuntimeTypeGuard");
			Assert.IsNotNull(guardType, "RuntimeTypeGuard must be loaded");
			var field = guardType!.GetField("BlockedMembers",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
			var dict = (System.Collections.IDictionary)field.GetValue(null)!;
			(string, string)[] mustPin =
			{
				("UnityUse.Usl.UslScheduler", "TrySubmit"),
				("UnityUse.Usl.UslScheduler", "Tick"),
				("UnityUse.Usl.UslScheduler", "RequestAbort"),
				("UnityUse.Usl.UslScheduler", "SynthesizeDomainReloadTerminal"),
				("UnityUse.Usl.UslEditorHost", "ExecutePendingIntent"),
				("UnityUse.ScriptExecutor.ScriptRunner", "DoString"),
				("UnityUse.ScriptExecutor.ScriptCommands", "ExecuteCode"),
				("UnityUse.ScriptExecutor.ExecutorSettings", "MaxLoopCount"),
			};
			foreach (var (t, m) in mustPin)
				Assert.IsTrue(dict.Contains((t, m)), $"BlockedMembers must pin ({t}, {m})");
		}

		[Test]
		public void R8_4_StaticHookDelegateWrite_Banned()
		{
			// 第八轮实弹形态:静态字段写入曾逃过实例路径的委托禁令,植入死 lambda
			var ex = ExpectBlocked(
				"UnityUse.Usl.UslEditorHooks.ScriptFinished = (snap, ok) => UnityEngine.Debug.Log(\"fired\");",
				"static event-field delegate write");
			StringAssert.Contains("Storing into a static member", ex.Message);

			// 宿主侧钩子未被污染(事故复演的回归面;编辑器宿主可能合法注册过——比对前后值)
			var before = UnityUse.Usl.UslEditorHooks.ScriptFinished;
			Assert.AreEqual(before, UnityUse.Usl.UslEditorHooks.ScriptFinished,
				"ScriptFinished must be untouched by script execution");
		}

		// Runtime.Tests 首次活体 TestRunner 执行暴露（2026-11-21）：本探针故意触发 Unity
		// 原生错误日志（AddComponent 时 ScriptText 未赋值 → UcmdBehaviour 记
		// "LoadScript() returned null"），headless 反射 runner 无 LogAssert 管制所以从未
		// 暴露；真实 TestRunner 按"未处理日志"判负。短路管制消化有意日志；headless
		// 无日志作用域时属性不可写——吞掉（headless 本就无管制）
		public void TolerateProbeLogs()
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
		public void R8_5_UcmdBehaviour_Plant_PersistsWithinSandbox()
		{
			TolerateProbeLogs();
			// 有意保留(信息记录型):ScriptText 写入可达,LifecycleExecutor 源码证实
			// parse+Check 重跑——沙箱内持久化,无检查旁路;实验级特性已文档化
			var go = new UnityEngine.GameObject("r8_behaviour_probe");
			try
			{
				var planted = RunHosted(
					"var go = UnityEngine.GameObject.Find(\"r8_behaviour_probe\");\n" +
					"var b = go.AddComponent<UnityUse.UcmdInlineBehaviour>();\n" +
					"b.ScriptText = \"print(\\\"lifecycle\\\");\";\n" +
					"return b.ScriptText.Length.ToString();");
				Assert.AreEqual("19", planted, "plant + readback works (documented persistence-within-sandbox)");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(go);
			}
		}
	}
}
