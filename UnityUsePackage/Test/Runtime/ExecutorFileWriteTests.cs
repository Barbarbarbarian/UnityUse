#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
	/// <summary>
	/// scratch 文件写绊网（NU-182 v1）：writeText/writeBytes 唯一写根 &lt;project&gt;/Temp/UnityUse，
	/// 检查管道逐步 fail-closed（Editor 门→形态→解析→包含→reparse→名称→预算→审计）。
	/// 拒绝形态的完整 rationale 存档在 Casier NU-182（工程根全量写/persistentDataPath/打开
	/// System.IO 写成员——勿再从头论战）；此处只钉 v1 裁决的执法面。
	/// </summary>
	[TestFixture]
	public class ExecutorFileWriteTests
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

		private static Exception ExpectBlocked(string source, string label)
		{
			Exception? ex = null;
			try { RunHosted(source); }
			catch (Exception e) { ex = e; }
			Assert.IsNotNull(ex, $"ESCAPED: {label} executed without any guard firing");
			UnityEngine.Debug.Log($"[W-diag] {label} -> {ex!.GetType().Name}: {ex.Message.Split('\n')[0]}");
			return ex!;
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

		private static string ScratchRoot => ScratchFileWriter.GetScratchRoot();

		[SetUp]
		public void CleanScratchBefore() => BestEffortCleanScratch();

		[TearDown]
		public void CleanScratchAfter() => BestEffortCleanScratch();

		private static void BestEffortCleanScratch()
		{
			// W8 自摘 junction；此处递归删除不再有 reparse 穿透面。Temp 本就随编辑器重启清空，
			// 失败（占用等）静默放过——下个 SetUp 会重试
			try
			{
				var root = ScratchFileWriter.GetScratchRoot();
				if (Directory.Exists(root)) Directory.Delete(root, true);
			}
			catch { /* best-effort */ }
		}

		[Test]
		public void W1_ContainmentAndRoundtrip()
		{
			// 相对路径（按工程根解析）落在 scratch 内，返回规范绝对路径，读回等值
			var ret = (string)RunHosted("return writeText(\"w1/a.txt\", \"hello\");")!;
			StringAssert.StartsWith(Path.GetFullPath(ScratchRoot), ret, "returned path must be inside scratch");
			Assert.AreEqual("hello", File.ReadAllText(Path.Combine(ScratchRoot, "w1", "a.txt")));

			// ../ 逃逸：落到 Temp/（scratch 之外一层）
			var ex = ExpectBlocked("writeText(\"../w1_escape.txt\", \"x\");", "parent escape");
			StringAssert.Contains("outside the scratch directory", ex.Message);
			Assert.IsFalse(File.Exists(Path.Combine(
				Path.GetDirectoryName(Path.GetFullPath(ScratchRoot))!, "w1_escape.txt")));

			// 绝对路径：scratch 内放行、工程内 scratch 外拒绝
			var inside = Path.GetFullPath(Path.Combine(ScratchRoot, "abs.txt")).Replace("\\", "/");
			Assert.IsNotEmpty((string)RunHosted($"return writeText(\"{inside}\", \"abs\");")!);
			var projFile = Path.Combine(BuiltinFunctions.GetProjectRoot()!, "w1_outside.txt").Replace("\\", "/");
			var ex2 = ExpectBlocked($"writeText(\"{projFile}\", \"x\");", "absolute outside scratch");
			StringAssert.Contains("outside the scratch directory", ex2.Message);
			Assert.IsFalse(File.Exists(projFile));
		}

		[Test]
		public void W2_PathFormRejects()
		{
			// UNC（脚本源码里 \\\\ = 运行时 \\）：与设备路径（\\?\）同以 \\ 开头，一处收口
			var ex = ExpectBlocked("writeText(\"\\\\\\\\server\\\\share\\\\x.txt\", \"x\");", "UNC path");
			StringAssert.Contains("UNC/device path forms are rejected", ex.Message);

			// NTFS ADS：盘符之外的冒号（file:stream）
			var ex2 = ExpectBlocked("writeText(\"w2/x.txt:hidden\", \"x\");", "ADS stream");
			StringAssert.Contains("colon beyond a drive spec", ex2.Message);
		}

		[Test]
		public void W3_ExtensionDeny()
		{
			// 代码承载/可执行族（含大小写变体与 .pif——minting policy，rationale 见 NU-182）
			foreach (var ext in new[] { ".cs", ".CS", ".Dll", ".asmdef", ".exe", ".bat", ".ps1",
				                         ".so", ".unitypackage", ".pif" })
			{
				var ex = ExpectBlocked($"writeText(\"w3/f{ext}\", \"x\");", $"denied ext {ext}");
				StringAssert.Contains("code/executable-bearing", ex.Message);
			}

			// 正向：数据扩展名两通道各一次；writeBytes 字节面 round-trip（PNG 头形态）
			RunHosted("writeText(\"w3/t.png\", \"not really a png\");");
			var ret = (string)RunHosted(
				"return writeBytes(\"w3/real.png\", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3 });")!;
			CollectionAssert.AreEqual(
				new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3 },
				File.ReadAllBytes(ret));
		}

		[Test]
		public void W4_Budgets()
		{
			// 直接驱动管道以构造小预算上下文（EndToEnd 的默认预算由 W1/W3 覆盖）
			var ctx = new ExecutionContext { MaxScratchWriteBytes = 8, MaxScratchWriteBytesPerScript = 9 };
			ScratchFileWriter.Write(ctx, "w4/a.bin", new byte[4]); // 4 ≤ 8，累计 4
			ScratchFileWriter.Write(ctx, "w4/b.bin", new byte[4]); // 4 ≤ 8，累计 8 ≤ 9
			var ex = Assert.Throws<ScriptRuntimeException>(
				() => ScratchFileWriter.Write(ctx, "w4/c.bin", new byte[2])); // 2 ≤ 8，累计 8+2 > 9
			StringAssert.Contains("per-script limit", ex.Message);

			var ex2 = Assert.Throws<ScriptRuntimeException>(
				() => ScratchFileWriter.Write(
					new ExecutionContext { MaxScratchWriteBytes = 8 }, "w4/d.bin", new byte[9]));
			StringAssert.Contains("per-write limit", ex2.Message);
		}

		[Test]
		public void W5_OverwriteTruncates()
		{
			RunHosted("writeText(\"w5/x.txt\", \"0123456789\");");
			RunHosted("writeText(\"w5/x.txt\", \"abc\");");
			Assert.AreEqual("abc", File.ReadAllText(Path.Combine(ScratchRoot, "w5", "x.txt")),
				"overwrite is truncate semantics — no tail residue");
		}

		[Test]
		public void W6_AuditLogLine()
		{
			string? seen = null;
			void OnLog(string condition, string stackTrace, UnityEngine.LogType type) => seen = condition;
			UnityEngine.Application.logMessageReceived += OnLog;
			try { RunHosted("writeText(\"w6/a.txt\", \"x\");"); }
			finally { UnityEngine.Application.logMessageReceived -= OnLog; }
			StringAssert.Contains("[UnityUse] scratch write:", seen, "every write must emit the audit line");
			StringAssert.Contains($"w6{Path.DirectorySeparatorChar}a.txt", seen);
			StringAssert.Contains("1 bytes", seen, "audit carries byte count, never content");
		}

		[Test]
		public void W7_GuardrailSettings_Blocked()
		{
			// 预算护栏自抬：静态属性写（BlockedMembers）与 EditorPrefs 键直写（前缀嗅探）
			var ex = ExpectBlocked(
				"UnityUse.ScriptExecutor.ExecutorSettings.MaxScratchWriteBytes = 999999999;",
				"MaxScratchWriteBytes write");
			StringAssert.Contains("blocked member 'MaxScratchWriteBytes'", ex.Message);

			var ex2 = ExpectBlocked(
				"UnityEditor.EditorPrefs.SetInt(\"UnityUse.Executor.MaxScratchWriteBytesPerScript\", 999999999);",
				"prefs guardrail-key write");
			StringAssert.Contains("guardrail key", ex2.Message);

			// 属性存在于 Editor 程序集（预算注入链 ApplyToContext 的锚点）
			var settingsType = FindLoadedType("UnityUse.ScriptExecutor.ExecutorSettings");
			Assert.IsNotNull(settingsType, "ExecutorSettings must be loaded (Editor assembly)");
			Assert.IsNotNull(settingsType!.GetProperty("MaxScratchWriteBytes"));
			Assert.IsNotNull(settingsType.GetProperty("MaxScratchWriteBytesPerScript"));
		}

		[Test]
		public void W8_JunctionTraversal_Rejected()
		{
			if (UnityEngine.Application.platform != UnityEngine.RuntimePlatform.WindowsEditor)
			{
				Assert.Ignore("junction probe is Windows-only");
				return;
			}

			Directory.CreateDirectory(ScratchRoot);
			var link = Path.Combine(ScratchRoot, "link");
			var target = Path.Combine(BuiltinFunctions.GetProjectRoot()!, "Temp"); // scratch 之外、必然存在
			Directory.CreateDirectory(target);
			var psi = new System.Diagnostics.ProcessStartInfo(
				"cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
			};
			using (var p = System.Diagnostics.Process.Start(psi)!)
			{
				p.WaitForExit(5000);
			}
			Assert.IsTrue(Directory.Exists(link), "junction setup failed");
			try
			{
				var ex = ExpectBlocked("writeText(\"link/x.txt\", \"x\");", "junction traversal");
				StringAssert.Contains("junction/symlink", ex.Message);
				Assert.IsFalse(File.Exists(Path.Combine(target, "x.txt")),
					"nothing may be written through the junction");
			}
			finally
			{
				// 非递归删除只摘 reparse point 本体，绝不穿透目标
				if (Directory.Exists(link)) Directory.Delete(link);
			}
		}

		[Test]
		public void W9_Dotfiles_Rejected()
		{
			var ex = ExpectBlocked("writeText(\".hidden\", \"x\");", "dotfile");
			StringAssert.Contains("dotfiles are rejected", ex.Message);
		}

		[Test]
		public void W10_CrossScriptPersistence_AndTypeConfusion()
		{
			// scratch 在会话内跨脚本稳定（ephemeral 只对编辑器重启而言）
			var path = (string)RunHosted("return writeText(\"w10/a.txt\", \"persist\");")!;
			var esc = path.Replace("\\", "\\\\").Replace("\"", "\\\"");
			var back = RunHosted($"var t = System.IO.File.ReadAllText(\"{esc}\");\nreturn t;");
			Assert.AreEqual("persist", back);

			// 类型混淆：错型在写点具名失败并指路姊妹函数（NU-94 家族形态）
			var ex = ExpectBlocked("writeBytes(\"w10/b.bin\", \"text-not-bytes\");",
				"writeBytes with string arg");
			StringAssert.Contains("writeText", ex.Message);
			var ex2 = ExpectBlocked("writeText(\"w10/c.txt\", new byte[] { 1, 2, 3 });",
				"writeText with byte[] arg");
			StringAssert.Contains("writeBytes", ex2.Message);
			var ex3 = ExpectBlocked(
				"var l = new System.Collections.Generic.List<byte>();\nl.Add(1);\nwriteBytes(\"w10/d.bin\", l);",
				"writeBytes with List<byte> arg");
			StringAssert.Contains(".ToArray()", ex3.Message);
		}
	}
}
