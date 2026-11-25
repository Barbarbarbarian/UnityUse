#nullable enable
using NUnit.Framework;
using UnityUse.Editor.Commands;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// run_tests 编译门禁文案（NU-56，2026-11-25 UnitySandbox 复现）：目标程序集"本轮因上游失败被跳过"
    /// 与"自身编译失败"必须给出不同的修复方向。门禁在活体里位于场景未保存保护检查之后，无法在
    /// 不动场景状态的前提下触发——文案抽成纯函数在此锁定；判定逻辑见 CompileErrorLedgerTests。
    /// </summary>
    [TestFixture]
    public class RunTestsCompileGateTests
    {
        [Test]
        public void CompileBlockedMessage_PointsAtUpstreamRoot_NotTheTarget()
        {
            var message = TestCommands.CompileBlockedMessage(
                "AtomViz.Tests", "AtomViz.Runtime", "Assets/X.cs(1,1): error CS1002: ; expected");

            StringAssert.Contains("was NOT compiled in the last compile round", message);
            StringAssert.Contains("upstream dependency 'AtomViz.Runtime' failed to compile", message);
            StringAssert.Contains("'AtomViz.Tests' itself may already be fixed", message);
            StringAssert.Contains("Fix 'AtomViz.Runtime' first", message);
            StringAssert.Contains("--force", message, "知情逃生口保留");
            StringAssert.DoesNotContain("target assembly 'AtomViz.Tests' failed to compile", message,
                "旧文案把 agent 派去修目标程序集——D11 的错指方向");
        }
    }
}
