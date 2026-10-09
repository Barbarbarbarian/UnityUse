#nullable enable
using NUnit.Framework;
using UnityUse.Editor.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// run_tests 默认作用域（2026-10-09）：裸运行排除工具包自有测试程序集。
    /// 本工程（工具包的 headless 宿主）里仅有的 nunit 程序集恰好都是工具包的——
    /// 验证判定规则（源码位于工具包根下的测试程序集被排除）与工具根推导
    /// （跟随宿主 junction 名，不硬编码）。含项目侧程序集的判定由 BioMed 实测覆盖。
    /// </summary>
    [TestFixture]
    public class RunTestsScopeTests
    {
        [Test]
        public void BuildProjectScope_ExcludesToolPackageTestAssemblies()
        {
            var (included, excludedCount) = TestCommands.BuildProjectScopeAssemblies();

            // 工具包自己的测试程序集（UnityMcp.*.Tests，源码在工具包根下）必须被排除；
            // 其他包的测试程序集按"其余照跑"语义保留（本 headless 工程有 5 个），项目侧判定由 BioMed 实测覆盖
            Assert.That(included, Has.None.StartsWith("UnityMcp."),
                "工具包自有测试程序集必须被排除。实际包含：" + string.Join(", ", included));
            Assert.GreaterOrEqual(excludedCount, 2,
                "至少应排除工具包自己的两个测试程序集（Runtime.Tests + Editor.Tests），实际排除 " + excludedCount);
        }
    }
}
