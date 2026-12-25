#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 轻量 NUnit 运行器（供 execute_script 驱动）。
    /// Runtime.Tests 是纯逻辑测试，不需要 PlayMode；PlayMode 运行会触发域重载，
    /// 导致 TestRunnerApi 回调丢失，因此这里直接在 EditMode 下反射执行。
    /// 支持 [TestFixture] + [Test]（本包测试未使用 SetUp/TearDown/TestCase）。
    ///
    /// 无头入口：Unity batchmode -executeMethod UnityUse.Test.Editor.AntlrTestRunner.RunHeadless
    /// （tools/headless-tests/run-tests.ps1）。不经管道（-batchMode 下服务主动跳过），
    /// 结果写文件、失败以退出码 1 结束——反射执行不依赖 TestRunnerApi 的发现树与
    /// LogAssert 管制，覆盖两个测试程序集的全部用例。
    /// </summary>
    public static class AntlrTestRunner
    {
        /// <summary>
        /// 同步运行 UnityMcp.Runtime.Tests + UnityMcp.Editor.Tests 中的全部 [Test]，返回汇总。
        /// fixtureFilter 非空时只跑全名包含该子串的夹具（连接中的编辑器里做定点回归用）。
        /// </summary>
        public static string RunRuntimeTests(string? fixtureFilter = null)
        {
            // NU-198 套件密封：跑前记根对象集合，跑后销毁新增（用例建而不删的残留会
            // 留在宿主场景——headless 宿主一次性无所谓，连接中的编辑器是记载用法）
            var rootsBefore = SnapshotRootObjects();
            SweepProbeFileResidue(0);
            try
            {
                return RunAllTests(out _, out _, fixtureFilter);
            }
            finally
            {
                RunPostSuiteHygiene(rootsBefore, rearmDelayed: !UnityEngine.Application.isBatchMode);
            }
        }

        /// <summary>
        /// 无头入口（batchmode -executeMethod 调用）：跑全部测试，写结果文件，按失败数设退出码。
        /// 结果路径从命令行 -unityuseResults=&lt;path&gt; 解析，缺省 &lt;project&gt;/Temp/unityuse-headless-results.txt。
        /// </summary>
        public static void RunHeadless()
        {
            var resultsPath = ParseArg("unityuseResults")
                ?? Path.Combine(Directory.GetParent(UnityEngine.Application.dataPath)!.FullName,
                    "Temp", "unityuse-headless-results.txt");

            var rootsBefore = SnapshotRootObjects();
            SweepProbeFileResidue(0);
            string summary;
            int passed;
            int failed;
            try
            {
                summary = RunAllTests(out passed, out failed);
            }
            finally
            {
                // batchmode 随后 Exit，delayCall 不会再泵——只做同步清扫
                RunPostSuiteHygiene(rootsBefore, rearmDelayed: false);
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(resultsPath)!);
                var sb = new StringBuilder();
                sb.AppendLine($"# UnityUse headless test run");
                sb.AppendLine($"# finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"passed={passed} failed={failed}");
                sb.AppendLine();
                sb.Append(summary);
                File.WriteAllText(resultsPath, sb.ToString());
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[AntlrTestRunner] failed to write results file '{resultsPath}': {ex.Message}");
            }

            UnityEngine.Debug.Log($"[AntlrTestRunner] headless run: passed={passed} failed={failed}, results -> {resultsPath}");
            UnityEditor.EditorApplication.Exit(failed > 0 ? 1 : 0);
        }

        internal static string RunAllTests(out int passed, out int failed, string? fixtureFilter = null)
        {
            passed = 0;
            failed = 0;
            var ignored = 0;
            var failures = new StringBuilder();

            foreach (var assemblyName in new[] { "UnityMcp.Runtime.Tests", "UnityMcp.Editor.Tests" })
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == assemblyName);
                if (assembly == null) continue;
                RunAssembly(assembly, ref passed, ref failed, ref ignored, failures, fixtureFilter);
            }

            var summary = $"finished passed={passed} failed={failed}";
            if (ignored > 0) summary += $" ignored={ignored}"; // 常见场景保持旧格式字节级不变
            return failures.Length == 0 ? summary : summary + "\n" + failures;
        }

        /// <summary>解析 Unity 命令行参数 -key=value（前缀 '-' 不区分）。</summary>
        private static string? ParseArg(string key)
        {
            var prefix = "-" + key + "=";
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return arg.Substring(prefix.Length);
            }
            return null;
        }

        // ── NU-198 套件密封：宿主不留痕 ──

        /// <summary>当前活动场景的根对象集合（场景无效返回空集——清扫退化为无害空转）。</summary>
        private static System.Collections.Generic.HashSet<UnityEngine.GameObject> SnapshotRootObjects()
        {
            var set = new System.Collections.Generic.HashSet<UnityEngine.GameObject>();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid()) return set;
            foreach (var root in scene.GetRootGameObjects())
                if (root != null) set.Add(root);
            return set;
        }

        /// <summary>
        /// 跑后清扫：销毁套件期间新增的根对象（四轮实测 5 → 273 根；用户一次保存就会把
        /// 测试残留存进演示场景）。已知取舍：与套件并发同帧创建的宿主对象无法区分——
        /// 套件运行中请勿同场景建模。清扫带一行审计日志。
        /// </summary>
        private static void RunPostSuiteHygiene(System.Collections.Generic.HashSet<UnityEngine.GameObject> rootsBefore, bool rearmDelayed)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                var swept = 0;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null || rootsBefore.Contains(root)) continue;
                    UnityEngine.Object.DestroyImmediate(root);
                    swept++;
                }
                if (swept > 0)
                    UnityEngine.Debug.Log($"[AntlrTestRunner] suite hygiene: destroyed {swept} root object(s) created by tests and left behind");
            }

            // R7 探针残留（macOS 实测：CreateAssetWithContent 的落盘可以晚于用例 finally——
            // 导入管线延迟落盘，一次包变更重编译后才出现）。同步清一遍 + delayCall 再清两轮
            // 覆盖导入延迟；更晚（重编译期间）才落盘的由下一轮跑前清扫兜底
            SweepProbeFileResidue(rearmDelayed ? 2 : 0);
        }

        /// <summary>删除 Assets/ 下的 r7 探针残留（文件 + meta + 已导入资产）。armed>0 时经 delayCall 再清 armed 轮。</summary>
        private static void SweepProbeFileResidue(int rearm)
        {
            try
            {
                var assetPath = "Assets/r7_tmp_probe.txt";
                if (UnityEditor.AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
                    UnityEditor.AssetDatabase.DeleteAsset(assetPath);
                var dataDir = UnityEngine.Application.dataPath;
                foreach (var f in Directory.GetFiles(dataDir, "r7_tmp_probe*.txt*"))
                    File.Delete(f);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[AntlrTestRunner] probe residue sweep failed: {ex.Message}");
            }
            if (rearm > 0)
                UnityEditor.EditorApplication.delayCall += () => SweepProbeFileResidue(rearm - 1);
        }

        private static void RunAssembly(Assembly assembly, ref int passed, ref int failed, ref int ignored, StringBuilder failures,
            string? fixtureFilter)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract) continue;
                if (fixtureFilter != null &&
                    type.FullName?.IndexOf(fixtureFilter, StringComparison.Ordinal) < 0) continue;
                // NUnit 中 [TestFixture] 可选：任何含 [Test] 方法的具体类都视为 fixture
                var testMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.GetCustomAttribute<NUnit.Framework.TestAttribute>() != null)
                    .ToArray();
                if (testMethods.Length == 0) continue;

                var setUpMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.GetCustomAttribute<NUnit.Framework.SetUpAttribute>() != null)
                    .ToArray();
                var tearDownMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.GetCustomAttribute<NUnit.Framework.TearDownAttribute>() != null)
                    .ToArray();

                foreach (var method in testMethods)
                {
                    object? instance = null;
                    try
                    {
                        instance = Activator.CreateInstance(type);
                        foreach (var setUp in setUpMethods) setUp.Invoke(instance, null);
                        method.Invoke(instance, null);
                        passed++;
                    }
                    catch (Exception ex)
                    {
                        var inner = ex is TargetInvocationException tie && tie.InnerException != null
                            ? tie.InnerException
                            : ex;

                        // NUnit 控制流异常：不是失败。
                        // Ignore（如 SceneAddressTests 对未命名场景的 Assert.Ignore——batchmode/无头
                        // 环境的活动场景无名字）/Inconclusive 计为 ignored；Success 是显式通过。
                        if (inner is NUnit.Framework.IgnoreException || inner is NUnit.Framework.InconclusiveException)
                        {
                            ignored++;
                        }
                        else if (inner is NUnit.Framework.SuccessException)
                        {
                            passed++;
                        }
                        else
                        {
                            failed++;
                            failures.AppendLine($"[FAIL] {type.FullName}.{method.Name}");
                            var msg = inner.Message;
                            if (!string.IsNullOrEmpty(msg))
                                failures.AppendLine($"       {msg}");
                            // NRE 等无消息异常只有堆栈能定位（反射 Invoke 会包一层 TargetInvocationException）
                            var stack = inner.StackTrace;
                            if (!string.IsNullOrEmpty(stack))
                                failures.AppendLine(stack);
                        }
                    }
                    finally
                    {
                        if (instance != null)
                        {
                            foreach (var tearDown in tearDownMethods)
                            {
                                try { tearDown.Invoke(instance, null); } catch { /* 忽略清理异常 */ }
                            }
                        }
                    }
                }
            }
        }
    }
}
