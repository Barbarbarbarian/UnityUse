#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace UnityUse.Test.Editor
{
	/// <summary>
	/// hint code 注册表执法（NU-115）：生产源码里大写蛇形的 hint code 字面量只允许
	/// 出现在注册表文件（HintPipeline.cs）——发射点一律引用 HintCodes 常量。这把
	/// "27 个 code 散在 8 个文件、命名不统一"锁死在注册表收敛后的形态：新 hint
	/// 不进注册表即测试红。扫描只看生产目录（Runtime/Editor，跳过 Antlr/Gen）；
	/// 测试源码不限制（它们钉的是线协议字面值，本就该写死）。
	/// 非 headless 宿主里包可能不是 junction 进来的（包管理器缓存复制）——找不到
	/// 可写判据（package.json 的 name）时 self-skip，不做假阳性判断。
	/// </summary>
	[TestFixture]
	public class HintRegistryScanTests
	{
		private static readonly Regex CodeLiteral = new(@"code\s*[=!]=\s*""([A-Za-z_][A-Za-z0-9_]*)""",
			RegexOptions.Compiled);
		private static readonly Regex UpperSnake = new(@"^[A-Z][A-Z0-9_]*$", RegexOptions.Compiled);

		[Test]
		public void ProductionSources_UseRegistryConstants_ForHintCodes()
		{
			var packageDir = LocatePackageSource();
			if (packageDir == null)
			{
				Assert.Ignore("UnityUse package source is not present as a Packages/ folder in this host - registry scan needs the real sources");
				return;   // Assert.Ignore 不被空值分析视为 throw——显式收口
			}

			// 注册表全集（HintCodes 的全部 const string 值）
			var registry = typeof(UnityUse.ScriptExecutor.HintCodes)
				.GetFields(BindingFlags.Public | BindingFlags.Static)
				.Where(f => f.IsLiteral && f.FieldType == typeof(string))
				.Select(f => (string)f.GetRawConstantValue())
				.ToHashSet();
			Assert.IsNotEmpty(registry, "注册表反射失败——HintCodes 常量读取为空");

			var offenders = new List<string>();
			foreach (var dir in new[] { "Runtime", "Editor" })
			{
				var root = Path.Combine(packageDir, dir);
				if (!Directory.Exists(root)) continue;
				foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
				{
					if (file.Replace('\\', '/').Contains("Antlr/Gen/")) continue;
					// 注册表文件本身是唯一定义点，字面量合法
					if (Path.GetFileName(file) == "HintPipeline.cs") continue;
					var lines = File.ReadAllLines(file);
					for (int i = 0; i < lines.Length; i++)
					{
						foreach (Match m in CodeLiteral.Matches(lines[i]))
						{
							var literal = m.Groups[1].Value;
							// 只管大写蛇形（hint code 约定）；小写串（error.code = "ctx" 等）不是 hint code
							if (!UpperSnake.IsMatch(literal)) continue;
							if (!registry.Contains(literal))
								offenders.Add($"{file.Substring(packageDir.Length + 1)}:{i + 1} \"{literal}\"");
						}
					}
				}
			}

			Assert.IsEmpty(offenders,
				"生产源码里存在注册表之外的 hint code 字面量（NU-115：发射点一律引用 HintCodes 常量，\n" +
				"新 code 先进注册表再发射）:\n" + string.Join("\n", offenders));
		}

		/// <summary>定位包源码目录：Packages/ 下以 package.json 自证身份的可写目录。</summary>
		private static string? LocatePackageSource()
		{
			var packagesDir = Path.Combine(Application.dataPath, "..", "Packages");
			if (!Directory.Exists(packagesDir)) return null;
			foreach (var dir in Directory.GetDirectories(packagesDir))
			{
				var manifest = Path.Combine(dir, "package.json");
				if (!File.Exists(manifest)) continue;
				try
				{
					if (File.ReadAllText(manifest).Contains("\"com.cybermaestro.unityuse\""))
						return dir;
				}
				catch (IOException) { /* 读不了就不认 */ }
			}
			return null;
		}
	}
}
#endif
