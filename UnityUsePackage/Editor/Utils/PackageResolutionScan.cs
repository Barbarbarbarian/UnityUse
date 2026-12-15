#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using Debug = UnityEngine.Debug;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// NU-87 / D20：Packages/ 下 embedded 包与编辑器当前编译集的对账。实测（HeadlessTestProject
    /// 受控复现，2022.3.62）：编辑器运行期间新增的包目录，一轮 AssetDatabase.Refresh 就能让它
    /// "已注册"（IsPackageRegistered=true），但同一轮触发的编译不含它的程序集——refresh 完成摘要
    /// 一切正常，紧随的 run_tests 全绿却缺被测包的整个测试程序集。两类缺口：
    /// ① 目录在场（package.json）但未注册——连解析层都没进（D20 日志里 Unity 约 2 分钟后才
    ///    自己发现新目录的慢路径）；
    /// ② 已注册、含 asmdef，但编译集里没有它的任何程序集——注册与编译不同步，复现的常态形态。
    /// 两者都触发 RefreshTaskCoordinator 在完成前补一轮 import+compile（catch-up，每任务一次），
    /// 补过仍缺失则完成裁决披露（missing_packages + note）。
    /// 纯资产包（无 asmdef）没有程序集可言，不参与缺失判定。
    /// </summary>
    internal static class PackageResolutionScan
    {
        /// <summary>
        /// 单测注入：直接给定缺失清单（"包名 (原因)" 条目）。null = 真实采集。
        /// 采集层自身的正确性由 HeadlessTestProject 的 NU-87 复现脚本端到端验证（真实包目录 +
        /// 真实编译集），不在单测里伪造 IO。
        /// </summary>
        internal static Func<List<string>>? ResultOverrideForTest;

        internal static List<string> FindPackagesMissingFromCompile()
        {
            if (ResultOverrideForTest != null) return ResultOverrideForTest();

            var missing = new List<string>();
            try
            {
                var root = Directory.GetParent(UnityEngine.Application.dataPath)!.FullName;
                var packagesPrefix = root + Path.DirectorySeparatorChar + "Packages" + Path.DirectorySeparatorChar;
                foreach (var pkg in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
                {
                    // 只对账 embedded 包：resolvedPath 在 <工程>/Packages/ 下（registry 包在
                    // Library/PackageCache，不归 refresh 管）
                    if (string.IsNullOrEmpty(pkg.resolvedPath) ||
                        !pkg.resolvedPath.StartsWith(packagesPrefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!HasAsmDef(pkg.resolvedPath)) continue;
                    var assetPrefix = (pkg.assetPath ?? "").TrimEnd('/') + "/";
                    var inCompileSet = CompilationPipeline.GetAssemblies()
                        .Any(a => a.sourceFiles.Any(s => SourceUnder(s, assetPrefix)));
                    if (!inCompileSet)
                        missing.Add($"{pkg.name} (resolved but not in this compile)");
                }

                // ① 慢路径：目录在场但未注册（refresh 通常已把它注册掉，此条兜 D20 的两分钟窗口）
                foreach (var entry in UnregisteredPackageDirectories(root))
                    missing.Add(entry);
            }
            catch (Exception ex)
            {
                // 对账故障不拖垮完成裁决（SafeVerdict 同款 fail-open）；代价只是这次没有缺包披露
                Debug.LogWarning($"[UnityUse] package scan failed (skipping missing-package detection): {ex.Message}");
            }
            return missing;
        }

        /// <summary>编译集 sourceFiles 条目（工程相对、正斜杠）是否落在包的 assetPath 前缀下。</summary>
        private static bool SourceUnder(string sourceFile, string assetPrefix) =>
            sourceFile.StartsWith(assetPrefix, StringComparison.OrdinalIgnoreCase);

        private static bool HasAsmDef(string resolvedPath)
        {
            try
            {
                return Directory.EnumerateFiles(resolvedPath, "*.asmdef", SearchOption.AllDirectories).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 目录枚举故障视为"无程序集可判"——不把 IO 噪声当缺包
                return false;
            }
        }

        private static List<string> UnregisteredPackageDirectories(string projectRoot)
        {
            var result = new List<string>();
            var packagesRoot = Path.Combine(projectRoot, "Packages");
            if (!Directory.Exists(packagesRoot)) return result;
            foreach (var dir in Directory.GetDirectories(packagesRoot))
            {
                try
                {
                    var manifest = Path.Combine(dir, "package.json");
                    if (!File.Exists(manifest)) continue;
                    var name = JObject.Parse(File.ReadAllText(manifest)).Value<string>("name");
                    if (string.IsNullOrEmpty(name))
                        result.Add($"{Path.GetFileName(dir)} (package.json has no name)");
                    else if (!UnityEditor.PackageManager.PackageInfo.IsPackageRegistered(name))
                        result.Add($"{name} (present under Packages/ but not resolved)");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
                {
                    result.Add($"{Path.GetFileName(dir)} (package.json unreadable)");
                }
            }
            return result;
        }
    }
}
