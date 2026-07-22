#nullable enable
using System;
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
    /// </summary>
    public static class AntlrTestRunner
    {
        /// <summary>同步运行 UnityMcp.Runtime.Tests + UnityMcp.Editor.Tests 中的全部 [Test]，返回汇总。</summary>
        public static string RunRuntimeTests()
        {
            int passed = 0, failed = 0;
            var failures = new StringBuilder();

            foreach (var assemblyName in new[] { "UnityMcp.Runtime.Tests", "UnityMcp.Editor.Tests" })
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == assemblyName);
                if (assembly == null) continue;
                RunAssembly(assembly, ref passed, ref failed, failures);
            }

            var summary = $"finished passed={passed} failed={failed}";
            return failures.Length == 0 ? summary : summary + "\n" + failures;
        }

        private static void RunAssembly(Assembly assembly, ref int passed, ref int failed, StringBuilder failures)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract) continue;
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
                        failed++;
                        var inner = ex is TargetInvocationException tie && tie.InnerException != null
                            ? tie.InnerException
                            : ex;
                        failures.AppendLine($"[FAIL] {type.FullName}.{method.Name}");
                        var msg = inner.Message;
                        if (!string.IsNullOrEmpty(msg))
                            failures.AppendLine($"       {msg}");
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
