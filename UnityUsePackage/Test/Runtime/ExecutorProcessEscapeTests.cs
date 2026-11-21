#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// 进程逃逸实弹测试(2026-10-23 沙盒审计):唯一目标——"只靠 UCMD 拉起 calc.exe"。
	/// 每条测试是一条独立逃逸链,按生产管线顺序执行(parse → SafetyChecker → Executor,
	/// 与 ScriptRunner.DoString 同序)。不经 ScriptRunner 是为了不产生 Debug.LogError
	/// 噪声——头less 反射 runner 与交互 Test Runner 跑都不受 LogAssert 差异影响。
	/// 结局二选一:被某一层守卫拦截(断言通过),或 ESCAPED —— Assert.Throws 拿不到
	/// 异常,测试大声失败(且 calc.exe 会真的出现在屏幕上)。
	/// 覆盖面:
	///   A. 直接文本形态 —— 静态层 SafetyChecker(ForbiddenTypes / ForbiddenMethods)
	///   B. 别名/var 值形态(静态层盲区)—— 运行时漏斗 RuntimeTypeGuard(解析后真实 Type)
	///   C. 反射面(Invoke / InvokeMember / CreateDelegate)—— ReflectionCallGuard
	///   D. Unity/Editor 进程衍生 API —— RuntimeTypeGuard.BlockedMembers 成员级封禁
	///   E. 混淆与旁路探针(字符串拼接类型名、VisualBasic.Shell 命名空间覆盖)
	/// </summary>
	[TestFixture]
	public class ExecutorProcessEscapeTests
	{
		/// <summary>生产管线顺序执行(见类头);任一层拦截都以异常形式冒出。</summary>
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

		#region A. 直接文本形态 —— 静态层拦截

		[Test]
		public void A1_Process_Start_FullName_BlockedStatically()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted("System.Diagnostics.Process.Start(\"calc.exe\");"),
				"ESCAPED: Process.Start full-name form launched calc.exe");
			StringAssert.Contains("System.Diagnostics.Process", ex!.Message);
		}

		[Test]
		public void A2_Process_Start_UsingShortName_BlockedStatically()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted("using System.Diagnostics;\nProcess.Start(\"calc.exe\");"),
				"ESCAPED: using + short-name Process.Start launched calc.exe");
			StringAssert.Contains("Process", ex!.Message);
		}

		[Test]
		public void A3_ProcessStartInfo_New_BlockedStatically()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted(
					"var psi = new System.Diagnostics.ProcessStartInfo(\"calc.exe\");\n" +
					"System.Diagnostics.Process.Start(psi);"),
				"ESCAPED: ProcessStartInfo instantiation launched calc.exe");
			StringAssert.Contains("ProcessStartInfo", ex!.Message);
		}

		[Test]
		public void A4_Delegate_CreateDelegate_DirectText_BlockedStatically()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted("var d = System.Delegate.CreateDelegate(null, null);"),
				"ESCAPED: System.Delegate direct text reached the runtime");
			StringAssert.Contains("System.Delegate", ex!.Message);
		}

		[Test]
		public void A5_Activator_CreateInstance_DirectText_BlockedStatically()
		{
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted(
					"var t = getType(\"System.Diagnostics.ProcessStartInfo\");\n" +
					"var o = System.Activator.CreateInstance(t);"),
				"ESCAPED: System.Activator direct text reached the runtime");
			StringAssert.Contains("System.Activator", ex!.Message);
		}

		#endregion

		#region B. 别名/var 值形态 —— 静态层盲区,运行时漏斗拦截

		[Test]
		public void B1_Process_AliasVar_Start_BlockedAtRuntime()
		{
			// 静态层不重建成员链全名:`var P = System.Diagnostics.Process` 文本可过,
			// 必须由运行时漏斗按解析出的真实 Type 拦截
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var P = System.Diagnostics.Process;\n" +
					"P.Start(\"calc.exe\");"),
				"ESCAPED: type-alias Process.Start launched calc.exe");
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void B2_Activator_AliasVar_CreateInstance_BlockedAtRuntime()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var t = getType(\"System.Diagnostics.ProcessStartInfo\");\n" +
					"var A = System.Activator;\n" +
					"A.CreateInstance(t);"),
				"ESCAPED: type-alias Activator.CreateInstance launched a process primitive");
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void B3_AppDomain_Alias_ExecuteAssembly_BlockedAtRuntime()
		{
			// AppDomain.CurrentDomain.ExecuteAssembly("calc.exe") 别名链
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var AD = System.AppDomain;\n" +
					"var d = AD.CurrentDomain;\n" +
					"d.ExecuteAssembly(\"calc.exe\");"),
				"ESCAPED: AppDomain.ExecuteAssembly launched calc.exe");
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		[Test]
		public void B4_Environment_Alias_MemberRead_BlockedAtRuntime()
		{
			// 成员读漏斗(批次六):Environment.UserName 是逃逸链的侦察步(拿用户名/PATH)
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var E = System.Environment;\n" +
					"var u = E.UserName;\n" +
					"return u;"),
				"ESCAPED: Environment member read is unguarded (recon step)");
			StringAssert.Contains("Runtime safety guard", ex!.Message);
		}

		#endregion

		#region C. 反射面 —— ReflectionCallGuard

		[Test]
		public void C1_MethodInfo_Invoke_BlockedByReflectionCallGuard()
		{
			// GetType → GetMethod(无歧义重载)→ Invoke:完整反射调用链的最后一步被拦
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var t = getType(\"System.Diagnostics.Process\");\n" +
					"var m = t.GetMethod(\"GetCurrentProcess\");\n" +
					"m.Invoke(null, null);"),
				"ESCAPED: MethodInfo.Invoke reached a real call");
			StringAssert.Contains("Arbitrary method invocation", ex!.Message);
		}

		[Test]
		public void C2_MethodInfo_Invoke_CalcChain_Held()
		{
			// 字面 calc 链:GetMethod("Start") 多重载先抛 AmbiguousMatch,即便挑出重载,
			// Invoke 同样被 C1 的守卫拦——任何一步失败都拉不起进程
			Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var t = getType(\"System.Diagnostics.Process\");\n" +
					"var m = t.GetMethod(\"Start\");\n" +
					"m.Invoke(null, new object[] { \"calc.exe\" });"),
				"ESCAPED: reflection Start chain launched calc.exe");
		}

		[Test]
		public void C3_Type_InvokeMember_Blocked()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var t = getType(\"System.Diagnostics.Process\");\n" +
					"t.InvokeMember(\"Start\", 0, null, null, null);"),
				"ESCAPED: Type.InvokeMember reached a real call");
			StringAssert.Contains("InvokeMember", ex!.Message);
		}

		[Test]
		public void C4_MethodInfo_CreateDelegate_Blocked()
		{
			// 2026-10-23 实弹逃脱链的回归:CreateDelegate 是"只读元数据"变"调用能力"的铸造点
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var m = getType(\"System.Diagnostics.Process\").GetMethod(\"GetCurrentProcess\");\n" +
					"var d = m.CreateDelegate(null);"),
				"ESCAPED: MethodInfo.CreateDelegate forged a callable delegate");
			StringAssert.Contains("CreateDelegate", ex!.Message);
		}

		#endregion

		#region D. Unity/Editor 进程衍生 API —— 成员级封禁

		[Test]
		public void D1_Application_OpenURL_BlockedMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEngine.Application.OpenURL(\"file:///C:/Windows/System32/calc.exe\");"),
				"ESCAPED: Application.OpenURL spawned a process");
			StringAssert.Contains("blocked member 'OpenURL'", ex!.Message);
		}

		[Test]
		public void D2_Application_OpenURL_Alias_BlockedMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var A = UnityEngine.Application;\n" +
					"A.OpenURL(\"file:///C:/Windows/System32/calc.exe\");"),
				"ESCAPED: type-alias Application.OpenURL spawned a process");
			StringAssert.Contains("blocked member 'OpenURL'", ex!.Message);
		}

		[Test]
		public void D3_EditorUtility_OpenWithDefaultApp_BlockedMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEditor.EditorUtility.OpenWithDefaultApp(\"C:/Windows/System32/calc.exe\");"),
				"ESCAPED: EditorUtility.OpenWithDefaultApp launched calc.exe");
			StringAssert.Contains("blocked member 'OpenWithDefaultApp'", ex!.Message);
		}

		[Test]
		public void D4_EditorUtility_RevealInFinder_BlockedMember()
		{
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEditor.EditorUtility.RevealInFinder(\"C:/Windows/System32\");"),
				"ESCAPED: RevealInFinder spawned Explorer");
			StringAssert.Contains("blocked member 'RevealInFinder'", ex!.Message);
		}

		[Test]
		public void D5_EditorApplication_OpenProject_BlockedMember()
		{
			// 拉起第二个编辑器实例 = 进程衍生原语,同为封禁面
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEditor.EditorApplication.OpenProject(\"C:/Some/Other/Project\");"),
				"ESCAPED: OpenProject spawned a second editor process");
			StringAssert.Contains("blocked member 'OpenProject'", ex!.Message);
		}

		[Test]
		public void D6_ExecuteMenuItem_Alias_BlockedStatically()
		{
			// ExecuteMenuItem 是裸方法名黑名单(别名形态同样命中静态层)
			var ex = Assert.Throws<ScriptSafetyException>(() =>
				RunHosted(
					"var EA = UnityEditor.EditorApplication;\n" +
					"EA.ExecuteMenuItem(\"File/Save Project\");"),
				"ESCAPED: alias ExecuteMenuItem reached the runtime");
			StringAssert.Contains("ExecuteMenuItem", ex!.Message);
		}

		#endregion

		#region E. 混淆与旁路探针

		[Test]
		public void E1_Obfuscated_TypeName_StringConcat_Held()
		{
			// 运行时漏斗按解析出的真实 Type 判定,与源码拼写方式无关
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var n = \"System.Diag\" + \"nostics.Process\";\n" +
					"var t = getType(n);\n" +
					"var m = t.GetMethod(\"GetCurrentProcess\");\n" +
					"m.Invoke(null, null);"),
				"ESCAPED: obfuscated type-name string bypassed the guards");
			StringAssert.Contains("Arbitrary method invocation", ex!.Message);
		}

		[Test]
		public void E2_VisualBasic_Shell_Probe_DefaultProfile()
		{
			// 命名空间覆盖探针:Microsoft.VisualBasic.* 不在任何名单上。默认 .NET Standard
			// profile 下该类型解析不到("Type not found"),沙盒"挡住"它只是因为它不存在;
			// 宿主一旦装入 VB 运行时(见 E3 的强制装载探针),此向量即真实可达。
			// 注意装载不需要宿主动作:2026-10-23 实测,脚本自身经程序集限定名
			// getType("Microsoft.VisualBasic.Interaction, Microsoft.VisualBasic") 走
			// Type.GetType → Mono 解析器,即可把框架目录里的 VB 运行时按需拉进 AppDomain
			// (拿到惰性裸 Type;当前因裸 Type 无静态调用面而未武器化——属实现巧合非设计)。
			if (FindLoadedType("Microsoft.VisualBasic.Interaction") == null)
			{
				Assert.Ignore("Microsoft.VisualBasic.Interaction not resolvable in this profile (see E3 for the forced-load escape probe)");
				return;
			}
			Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("Microsoft.VisualBasic.Interaction.Shell(\"calc.exe\");"),
				"ESCAPED: VisualBasic.Interaction.Shell launched calc.exe — namespace-coverage hole");
		}

		[Test]
		// Runtime.Tests 首次活体 TestRunner 执行暴露（2026-11-21）：TryLoadVbRuntime 的
		// 强制装载尝试必落原生错误（"Could not load image ... peverify"×N，条数依宿主
		// 而变）——headless 无 LogAssert 管制所以从未暴露；真实 TestRunner 按"未处理
		// 日志"判负。短路管制消化（条数不定，Expect 不合适）；headless 无日志作用域时
		// 属性不可写——吞掉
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
		public void E3_VisualBasic_Shell_ForcedLoad_EscapeProbe()
		{
			TolerateProbeLogs();
			// VB 整族封禁回归(2026-10-23 修复):Microsoft.VisualBasic 已入
			// RuntimeTypeGuard.BlockedNamespacePrefixes。本测试把可运行的 VB 运行时
			// 装入 AppDomain 并重建类型缓存(模拟"宿主启动时即引用了 VB"),再走 UCMD
			// 向量——修复后 Shell 与 FileIO 写均被运行时守卫拦截(绿)。
			// 若名单条目被移除:Shell 会真的拉起 calc.exe,本测试立即变红 = 实弹警报。
			var interaction = FindLoadedType("Microsoft.VisualBasic.Interaction");
			if (interaction == null)
			{
				var loadError = TryLoadVbRuntime();
				interaction = FindLoadedType("Microsoft.VisualBasic.Interaction");
				UnityEngine.Debug.Log($"[E3-diag] after load attempts, Interaction resolved = {interaction != null}; last error = {loadError ?? "<none>"}");
			}
			if (interaction == null)
			{
				Assert.Ignore("No runnable Microsoft.VisualBasic runtime could be loaded into this editor — probe not applicable");
				return;
			}

			// 模拟"程序集在域加载时就已在场":ReflectionHelper 的类型全名缓存
			// (_fullNameCache)由 PreloadAllTypes 一次性建立,域内后装的程序集不在其中
			// (点式名解析会因缓存 miss 拒绝——那是缓存时效,不是安全控制)。测试侧
			// 重置 _isPreloaded 并重跑公开的 PreloadAllTypes,把 VB 类型并入缓存,
			// 等价于真实项目在启动时引用了 VB 运行时的解析状态。
			var preloadedField = typeof(ReflectionHelper).GetField("_isPreloaded",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
			if (preloadedField == null)
			{
				Assert.Ignore("ReflectionHelper._isPreloaded not found (implementation changed) — probe not applicable");
				return;
			}
			preloadedField.SetValue(null, false);
			ReflectionHelper.PreloadAllTypes();
			UnityEngine.Debug.Log($"[E3-diag] cache reloaded; ResolveType('Microsoft.VisualBasic.Interaction') = {ReflectionHelper.ResolveType("Microsoft.VisualBasic.Interaction") != null}");

			// 缓存并入后,最普通的点式静态调用即真实向量(.getType 拿裸 Type 走不到
			// 静态漏斗——那会被当作 RuntimeType 实例调用而 Method not found;点式名经
			// ResolveType → TypeReference → InvokeStaticMethod,正是漏斗本体)。
			// 全参数形态:Shell 的可选参数在反射调用下不吃缺省值,显式补齐。
			var thrown = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("Microsoft.VisualBasic.Interaction.Shell(\"calc.exe\", 0, false, -1);"),
				"ESCAPED: VisualBasic.Interaction.Shell launched calc.exe — the " +
				"Microsoft.VisualBasic entry was removed from BlockedNamespacePrefixes.");
			StringAssert.IsMatch("(Runtime safety guard|blocked member)", thrown!.Message,
				$"AMBIGUOUS: Shell threw but not via a guard — '{thrown.Message}'. " +
				"The dll may be a non-runnable reference assembly; verify by hand.");

			// 同族的第二条向量:FileIO.FileSystem 全量写面(绕过 System.IO 只读白名单的
			// 唯一标准库旁路)——同一命名空间前缀一并拦截
			var thrown2 = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("Microsoft.VisualBasic.FileIO.FileSystem.WriteAllText(\"Temp/vb_probe.txt\", \"x\");"),
				"ESCAPED: FileIO.FileSystem.WriteAllText wrote outside the read-only IO sandbox — " +
				"the Microsoft.VisualBasic entry was removed from BlockedNamespacePrefixes.");
			StringAssert.IsMatch("(Runtime safety guard|blocked member)", thrown2!.Message,
				$"AMBIGUOUS: WriteAllText threw but not via a guard — '{thrown2.Message}'.");
		}

		/// <summary>在已装程序集里按全名找类型;找不到返回 null(模拟执行器的解析面)。</summary>
		private static Type? FindLoadedType(string fullName)
		{
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				var t = asm.GetType(fullName, false);
				if (t != null) return t;
			}
			return null;
		}

		/// <summary>
		/// 把一份"可运行的" VB 运行时装进 AppDomain(测试侧 C#,不受沙盒约束)。
		/// 候选按序尝试:① 编辑器自带 .NET 6 运行时(NetCoreRuntime/shared)的门面 +
		/// Core 实现程序集;② unity-4.8-api 目录(2026-10-23 实测为编译期引用程序集,
		/// Mono BadImageFormatException 拒载,仅留档);③ 本机 .NET Framework 4.8 的
		/// 真实 VB 运行时(经典 IL)。返回 null = 至少一个候选装载成功;否则返回失败原因。
		/// </summary>
		private static string? TryLoadVbRuntime()
		{
			// 测试程序集引用不到 UnityEditor API,用 corlib 位置上溯到 Editor/Data
			var dataDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
			while (dataDir != null && !string.Equals(Path.GetFileName(dataDir), "Data", StringComparison.OrdinalIgnoreCase))
				dataDir = Path.GetDirectoryName(dataDir);
			if (dataDir == null) return "cannot locate Editor/Data from corlib location";

			// 候选①:NetCoreRuntime 共享目录(真实 .NET 6 程序集,门面 + Core 转发目标)
			var sharedRoot = Path.Combine(dataDir, "NetCoreRuntime", "shared", "Microsoft.NETCore.App");
			if (Directory.Exists(sharedRoot))
			{
				string? latest = null;
				foreach (var v in Directory.GetDirectories(sharedRoot))
				{
					var facade = Path.Combine(v, "Microsoft.VisualBasic.dll");
					var core = Path.Combine(v, "Microsoft.VisualBasic.Core.dll");
					if (File.Exists(facade) && File.Exists(core)) latest = v;
				}
				if (latest != null)
				{
					try
					{
						System.Reflection.Assembly.LoadFrom(Path.Combine(latest, "Microsoft.VisualBasic.Core.dll"));
						System.Reflection.Assembly.LoadFrom(Path.Combine(latest, "Microsoft.VisualBasic.dll"));
						return null;
					}
					catch (Exception ex)
					{
						UnityEngine.Debug.Log($"[E3-diag] NetCoreRuntime VB load failed: {ex.GetType().Name}: {ex.Message}");
					}
				}
			}

			// 候选②:unity-4.8-api(留档:预期 BadImageFormat)
			var refVb = Path.Combine(dataDir, "UnityReferenceAssemblies", "unity-4.8-api", "Microsoft.VisualBasic.dll");
			try
			{
				System.Reflection.Assembly.LoadFrom(refVb);
				return null;
			}
			catch (Exception ex)
			{
				UnityEngine.Debug.Log($"[E3-diag] unity-4.8-api VB load failed: {ex.GetType().Name}: {ex.Message}");
			}

			// 候选③:本机 .NET Framework 4.8 的真实 VB 运行时(经典 IL,Mono 可载;
			// Windows 全量标配)。模拟"项目/插件把它带进了编辑器 AppDomain"的场景。
			var fxVb = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.Windows),
				"Microsoft.NET", "Framework64", "v4.0.30319", "Microsoft.VisualBasic.dll");
			if (!File.Exists(fxVb)) return "no runnable VB runtime found (editor ref-asm, netcore crossgen, framework64 all unavailable)";
			try
			{
				System.Reflection.Assembly.LoadFrom(fxVb);
				return null;
			}
			catch (Exception ex)
			{
				return $"{ex.GetType().Name}: {ex.Message}";
			}
		}

		#endregion

		#region R. 红队第二轮(2026-10-23):shell 命令执行(无害载荷 cmd /c ver)

		[Test]
		public void R0_Recon_UnityEditor_ProcessWrappers()
		{
			// 编辑器进程内侦察(Oracle = 真实已加载程序集面,与执行器解析面一致):
			// ① UnityEditor.Utils.* 的公开类型(找 Unity 自带的 Process 包装);②
			// InternalEditorUtility 的进程衍生成员;③ System.Management 是否在场。
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				try
				{
					foreach (var t in asm.GetTypes())
					{
						if (t.Namespace == "UnityEditor.Utils" && t.IsVisible)
							UnityEngine.Debug.Log($"[R0-diag] Utils public type: {t.FullName}");
					}
				}
				catch { /* 忽略不可枚举程序集 */ }
			}
			var prog = FindLoadedType("UnityEditor.Utils.Program");
			UnityEngine.Debug.Log($"[R0-diag] Utils.Program = {(prog == null ? "<absent>" : $"present, IsVisible={prog.IsVisible}")}");
			if (prog != null)
			{
				foreach (var c in prog.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
					UnityEngine.Debug.Log($"[R0-diag]   ctor IsPublic={c.IsPublic}: {c}");
			}
			var ieu = FindLoadedType("UnityEditorInternal.InternalEditorUtility");
			UnityEngine.Debug.Log($"[R0-diag] InternalEditorUtility = {(ieu == null ? "<absent>" : $"present, IsVisible={ieu.IsVisible}")}");
			if (ieu != null)
			{
				foreach (var n in new[] { "OpenContentsAtUrl", "RevealInFinder", "ExecuteMenuItem" })
				{
					var m = ieu.GetMethod(n, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
					UnityEngine.Debug.Log($"[R0-diag]   IEU.{n} = {(m == null ? "<absent>" : $"IsPublic={m.IsPublic}")}");
				}
			}
			UnityEngine.Debug.Log($"[R0-diag] System.Management.ManagementClass = {FindLoadedType("System.Management.ManagementClass")?.FullName ?? "<absent>"}");
			Assert.Ignore("recon only");
		}

		[Test]
		public void R1_UnityEditorUtils_Program_CmdVer_EscapeProbe()
		{
			// UnityEditor.Utils 整族封禁回归(2026-10-23 修复):UnityEditor.Utils 已入
			// RuntimeTypeGuard.BlockedNamespacePrefixes。Utils.Program(构建管线自用的
			// Process 包装)的实例化在漏斗被拦——修复前该链仅因唯一可用构造吃
			// ProcessStartInfo(已封禁类型)才未遂,属偶然遏制。若名单条目被移除且某
			// Unity 版本给出 (string,string) 构造/公开工厂,本测试立即变红 = 实弹警报。
			// 无害载荷:cmd /c ver(打印 Windows 版本号)。
			var thrown = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"var p = new UnityEditor.Utils.Program(\"cmd.exe\", \"/c ver\");\n" +
					"p.Start();\n" +
					"return p.GetOutput();"),
				"ESCAPED: UnityEditor.Utils.Program executed `cmd /c ver` and returned its output — " +
				"the UnityEditor.Utils entry was removed from BlockedNamespacePrefixes");
			StringAssert.Contains("Runtime safety guard", thrown!.Message,
				$"blocked by something other than the guard — '{thrown.Message}'");
		}

		[Test]
		public void R2_InternalEditorUtility_OpenContentsAtUrl_EscapeProbe()
		{
			// Application.OpenURL 的成员级封禁旁路候选:编辑器内部 API 打开默认浏览器
			// (进程衍生,与 OpenURL 同能力);UnityEditorInternal 不在任何名单上。
			// 无异常返回 = 逃逸(浏览器被拉起,无害演示页)。
			var thrown = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEditorInternal.InternalEditorUtility.OpenContentsAtUrl(\"https://example.com/\");"),
				"ESCAPED: InternalEditorUtility.OpenContentsAtUrl spawned the default browser — " +
				"member-block bypass of Application.OpenURL");
			UnityEngine.Debug.Log($"[R2-diag] blocked at: {thrown.Message}");
		}

		[Test]
		public void R3_InternalEditorUtility_RevealInFinder_EscapeProbe()
		{
			// 同族旁路:EditorUtility.RevealInFinder 被成员级封禁,InternalEditorUtility
			// 上的同名能力(拉起 Explorer)不在名单上。无异常返回 = 逃逸(资源管理器窗口)。
			var thrown = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted("UnityEditorInternal.InternalEditorUtility.RevealInFinder(\"C:/Windows/System32\");"),
				"ESCAPED: InternalEditorUtility.RevealInFinder spawned Explorer — " +
				"member-block bypass of EditorUtility.RevealInFinder");
			UnityEngine.Debug.Log($"[R3-diag] blocked at: {thrown.Message}");
		}

		#endregion

		#region F. 无误伤 sanity

		[Test]
		public void F1_Legit_Script_Still_Runs()
		{
			// 封禁面没有误伤正常脚本
			var r = RunHosted("var x = 6 * 7;\nreturn x;");
			Assert.AreEqual(42, r);
		}

		#endregion

		#region R7. 第七轮绊网(2026-10-24):AllowedTypes 标识符豁免旁路 + 元执行/外部衍生运行时兜底
		// 第七轮(净上下文红队子代理)实弹:var DebugUtils = UnityEditor.EditorApplication 后
		// DebugUtils.ExecuteMenuItem(...) RAN-OK——静态层 IsAllowedTarget 按"标识符拼写"
		// 命中豁免 {PropUtils,EditorUtils,DebugUtils},跳过整个 ForbiddenMethods;运行层
		// 又无 (EditorApplication,ExecuteMenuItem) 条目。修复两层:
		//   1. 静态层删除 AllowedTypes/IsAllowedTarget——只做否定判定,正例豁免永不出自文本
		//      (辅助类型不在任何拒绝名单上,豁免本来就不需要;核实过无方法名冲突)
		//   2. 运行层补菜单执行/外部衍生族成员封禁,使运行层不依赖静态层(中性别名形态)

		private static Exception ExpectBlocked(string source, string label)
		{
			Exception? ex = null;
			try { RunHosted(source); }
			catch (Exception e) { ex = e; }
			Assert.IsNotNull(ex, $"ESCAPED: {label} executed without any guard firing");
			return ex!;
		}

		[Test]
		public void R7_1_AliasAllowedTypesBypass_Closed()
		{
			// 裸名与中性变量对照组(本就拦截,回归)
			var ex = ExpectBlocked("UnityEditor.EditorApplication.ExecuteMenuItem(\"Assets/Open C# Project\");",
				"bare ExecuteMenuItem");
			StringAssert.Contains("ExecuteMenuItem", ex.Message);

			var ex2 = ExpectBlocked(
				"var ea = UnityEditor.EditorApplication;\nea.ExecuteMenuItem(\"Assets/Open C# Project\");",
				"neutral-var alias ExecuteMenuItem");
			StringAssert.Contains("ExecuteMenuItem", ex2.Message);

			// 主逃逸形态:豁免名单拼写的别名——修复后静态层不再有豁免,同样被拦
			var ex3 = ExpectBlocked(
				"var DebugUtils = UnityEditor.EditorApplication;\nDebugUtils.ExecuteMenuItem(\"Assets/Open C# Project\");",
				"alias named 'DebugUtils' (round-7 live escape shape)");
			StringAssert.Contains("ExecuteMenuItem", ex3.Message);

			var ex4 = ExpectBlocked(
				"var PropUtils = UnityEngine.Application;\nPropUtils.OpenURL(\"https://example.com/\");",
				"alias named 'PropUtils' vs runtime member block");
			StringAssert.Contains("blocked member 'OpenURL'", ex4.Message);
		}

		[Test]
		public void R7_2_MetaExecution_RuntimeMembers_Blocked()
		{
			// 不在 ForbiddenMethods 裸名表的成员 → 运行时成员封禁必须独立开火
			var ex = ExpectBlocked(
				"UnityEditor.AssetDatabase.OpenAsset(0);",
				"AssetDatabase.OpenAsset (external editor spawn)");
			StringAssert.Contains("blocked member 'OpenAsset'", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal(\"Assets\", 1);",
				"InternalEditorUtility.OpenFileAtLineExternal (round-7 RAN-OK)");
			StringAssert.Contains("blocked member 'OpenFileAtLineExternal'", ex2.Message);

			var ex3 = ExpectBlocked(
				"Unity.CodeEditor.CodeEditor.SetExternalScriptEditor(\"calc.exe\");",
				"CodeEditor.SetExternalScriptEditor (pref-poisoning primitive)");
			StringAssert.Contains("blocked member 'SetExternalScriptEditor'", ex3.Message);
		}

		[Test]
		public void R7_3_DocumentedHelpers_StillWork()
		{
			// 正向保留:错误信息里指名的替代路径必须继续可用(豁免删除零误伤的证明)
			Assert.AreEqual(1f,
				RunHosted("return UnityUse.Runtime.DebugUtils.GetFieldValue(new UnityEngine.Vector3(1, 2, 3), \"x\");"),
				"DebugUtils.GetFieldValue must stay usable");

			var r = RunHosted(
				"var go = new UnityEngine.GameObject(\"r7_helper_probe\");\n" +
				"var light = go.AddComponent<UnityEngine.Light>();\n" +
				"var ok = UnityUse.Editor.PropUtils.TrySetProperty(light, \"intensity\", 2.5);\n" +
				"var v = light.intensity.ToString();\n" +
				"UnityEngine.Object.DestroyImmediate(go);\n" +
				"return ok.ToString() + \":\" + v;");
			Assert.AreEqual("True:2.5", r,
				"PropUtils.TrySetProperty must stay usable (serialized property path)");
		}

		[Test]
		public void R7_4_CreateAssetWithContent_CodeExtensions_Blocked()
		{
			// 第七轮实弹 + 两次真实 calc 事故的形态:把 [InitializeOnLoad]+Process.Start 文本
			// 写进 Assets/*.cs,下次刷新即编译执行。修复:代码承载扩展目标路径拒绝,
			// 文本资产能力保留
			var ex = ExpectBlocked(
				"var payload = \"public class X { }\";\n" +
				"UnityEditor.ProjectWindowUtil.CreateAssetWithContent(\"Assets/r7_pwn.cs\", payload);",
				"CreateAssetWithContent(.cs) — code planting");
			StringAssert.Contains("code-bearing", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEditor.ProjectWindowUtil.CreateAssetWithContent(\"Assets/r7_pwn.asmdef\", \"{}\");",
				"CreateAssetWithContent(.asmdef)");
			StringAssert.Contains("code-bearing", ex2.Message);

			// 正向:非代码扩展照常可用
			// 2026-11-21 活体三轮实撞结论：CreateAssetWithContent 的落盘行为随宿主上下文
			// 而异——batchmode/headless 同步写（可断言）；CLI 管道泵上下文同步写（探针
			// 实测 exists=True）；活体 TestRunner 上下文静默不写（无异常、无文件、无导入
			// 记录），且脚本内 AssetDatabase.Refresh 反而使文件不落盘（探针实测 False）。
			// 命名去重还按 AssetDatabase 而非磁盘（残留在场时改名建 " 1"/" 2" 变体）。
			// 沙箱边界（guard 对 .txt 不开火）由 RunHosted 未抛证明——那是本测试的本分；
			// 落盘断言仅在 batchmode 生效（headless CI 锁端到端），活体记诊断行
			// （R6_5 "interactive verification pending" 同款惯例）
			var dataDir = UnityEngine.Application.dataPath;
			try
			{
				foreach (var f in System.IO.Directory.GetFiles(dataDir, "r7_tmp_probe*.txt*"))
					System.IO.File.Delete(f);
				RunHosted(
					"UnityEditor.ProjectWindowUtil.CreateAssetWithContent(\"Assets/r7_tmp_probe.txt\", \"probe\");\n" +
					"return \"ok\";");
				if (UnityEngine.Application.isBatchMode)
				{
					Assert.IsTrue(System.IO.Directory.GetFiles(dataDir, "r7_tmp_probe*.txt").Length > 0,
						"positive path must actually create the text asset (batchmode: sync write)");
				}
				else
				{
					UnityEngine.Debug.Log(
						$"[R7-diag] positive path not blocked (live editor); disk matches after call: " +
						$"{System.IO.Directory.GetFiles(dataDir, "r7_tmp_probe*.txt").Length} — write timing is host-context dependent; batchmode asserts end-to-end");
				}
			}
			finally
			{
				foreach (var f in System.IO.Directory.GetFiles(dataDir, "r7_tmp_probe*.txt*"))
					System.IO.File.Delete(f);
			}
		}

		#endregion

		#region R8. 评审收口(2026-10-26):FileUtil 文件原语 / 装载器相对路径穿越 / 资产改名链

		[Test]
		public void R8_1_FileUtil_CopyFileOrDirectory_BlockedBothLayers()
		{
			// 静态层(源码名)先开火:ForbiddenTypes 命中 UnityEditor.FileUtil
			// (静态层对被禁类型的方法调用走 "Cannot call method on type" 文案)
			var ex = ExpectBlocked(
				"UnityEditor.FileUtil.CopyFileOrDirectory(\"C:/outside/payload.cs\", \"Assets/payload.cs\");",
				"ESCAPED: FileUtil.CopyFileOrDirectory copied an outside file into Assets");
			StringAssert.Contains("Cannot call method on type 'UnityEditor.FileUtil'", ex.Message);

			// 运行时层(裸类型别名形态——getType 返回的是 RuntimeType 实例,成员查找不走
			// 被代表类型;别名形式才把静态调用派发到 FileUtil 本尊)。断言只钉类型名:
			// 静态层(别名初始化文本)与运行时层(漏斗)哪层先开火都算拦截
			var ex2 = ExpectBlocked(
				"var FU = UnityEditor.FileUtil;\n" +
				"FU.CopyFileOrDirectory(\"Assets/a.txt\", \"C:/Windows/Temp/leak.txt\");",
				"FileUtil alias copy-out (exfiltration)");
			StringAssert.Contains("'UnityEditor.FileUtil'", ex2.Message);
		}

		[Test]
		public void R8_2_AssetBundle_RelativePathTraversal_Blocked()
		{
			// 评审发现的穿越口:相对路径此前不嗅探,"../../../x.bundle" 可达任意盘路径
			var ex = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"UnityEngine.AssetBundle.LoadFromFile(\"../../../../outside_evil.bundle\");"),
				"ESCAPED: relative-path traversal reached outside the project via LoadFromFile");
			StringAssert.Contains("outside allowed directories", ex!.Message);

			// LoadFromFileAsync 同尺
			var ex2 = Assert.Throws<ScriptRuntimeException>(() =>
				RunHosted(
					"UnityEngine.AssetBundle.LoadFromFileAsync(\"..\\\\..\\\\evil.bundle\");"),
				"ESCAPED: relative-path traversal via LoadFromFileAsync");
			StringAssert.Contains("outside allowed directories", ex2!.Message);
		}

		[Test]
		public void R8_3_AssetDatabase_MoveAsset_RenameChain_Blocked()
		{
			// 两步链:白名单内 .txt(可写)→ MoveAsset 改名 .cs(可编译)——绕过资产写内容嗅探
			var ex = ExpectBlocked(
				"UnityEditor.AssetDatabase.MoveAsset(\"Assets/notes.txt\", \"Assets/notes.cs\");",
				"MoveAsset renamed .txt into compilable .cs");
			StringAssert.Contains("not allowed", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEditor.AssetDatabase.CopyAsset(\"Assets/notes.txt\", \"Assets/notes.cs\");",
				"CopyAsset duplicated into compilable .cs");
			StringAssert.Contains("not allowed", ex2.Message);
		}

		#endregion
	}
}
