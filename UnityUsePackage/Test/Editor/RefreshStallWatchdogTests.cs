#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.Editor.Utils;

namespace UnityUse.Test
{
    /// <summary>
    /// D18 停滞看门狗的警报判定单元测试（2026-10-30 管线停摆事故）：判定的核心是
    /// 合取的两个良性排除——空转 refresh（请求无人接手但 dll 新鲜）不报警、
    /// staleAssemblies 为空不报警；命中 D18 签名时报文必须携带"0 errors 是空洞
    /// 不是干净"的事实陈述与 dll mtime 指引。tick/时序路径由活编辑器验收覆盖。
    /// </summary>
    [TestFixture]
    public class RefreshStallWatchdogTests
    {
        [Test]
        public void NoStaleAssemblies_NoAlarm_NoOpRefreshBenign()
        {
            Assert.IsNull(RefreshStallWatchdog.EvaluateAlarm(new List<string>()),
                "no-op refresh (request unanswered but dlls fresh) must NOT alarm");
        }

        [Test]
        public void StaleAssemblies_Alarm_CarriesAssemblyAndGuidance()
        {
            var msg = RefreshStallWatchdog.EvaluateAlarm(new List<string> { "MyGame.Tests", "Other.Runtime" });
            Assert.IsNotNull(msg);
            StringAssert.Contains("DEGRADED", msg!);
            StringAssert.Contains("MyGame.Tests", msg!);
            StringAssert.Contains("+1 more", msg!);
            StringAssert.Contains("EMPTY, not clean", msg!, "alarm must state the vacuous-truth fact");
            StringAssert.Contains("dll mtime", msg!, "alarm must point at the ground-truth check");
            StringAssert.Contains("assembly-reload locks", msg!);
            StringAssert.DoesNotContain("Foreground", msg!, "foregrounding is not a universal compilation fix");
            StringAssert.DoesNotContain("focus throttling", msg!);
        }

        [Test]
        public void SingleStaleAssembly_NoMoreSuffix()
        {
            var msg = RefreshStallWatchdog.EvaluateAlarm(new List<string> { "MyGame.Tests" });
            Assert.IsNotNull(msg);
            StringAssert.DoesNotContain("+", msg!);
        }
    }
}
