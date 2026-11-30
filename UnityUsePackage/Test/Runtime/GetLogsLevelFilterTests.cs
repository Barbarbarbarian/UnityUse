#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityUse.Runtime;

namespace UnityUse.Test.Runtime
{
    /// <summary>
    /// get_logs 级别过滤归并（NU-143）：--level=error 必须命中 Error / Exception / Assert
    /// 三类——Unity Console 的红色错误计数就是这三类，execute_script 的 CaptureUnityLog
    /// 也是同一语义。此前精确字符串匹配让 Play 里的未捕获异常与 Assert 对工具自己推荐的
    /// "get_logs --level=error" 配方不可见（BioMed：13 轮 Play 核对报了假的「Console 0 错误」）。
    /// LevelMatches 是 Editor/Runtime 两条 get_logs 与 await_log 共用的唯一判定点。
    /// </summary>
    [TestFixture]
    public class GetLogsLevelFilterTests
    {
        private static List<RuntimeCommands.LogEntry> History() => new()
        {
            new RuntimeCommands.LogEntry { timestamp = "2026-11-30T08:00:01.0000000Z", level = "Error", message = "e" },
            new RuntimeCommands.LogEntry { timestamp = "2026-11-30T08:00:02.0000000Z", level = "Exception", message = "x" },
            new RuntimeCommands.LogEntry { timestamp = "2026-11-30T08:00:03.0000000Z", level = "Assert", message = "a" },
            new RuntimeCommands.LogEntry { timestamp = "2026-11-30T08:00:04.0000000Z", level = "Warning", message = "w" },
            new RuntimeCommands.LogEntry { timestamp = "2026-11-30T08:00:05.0000000Z", level = "Log", message = "l" },
        };

        private static List<string> Levels(string requested)
        {
            RuntimeCommands.GetLogsCore.Filter(History(), 50, requested,
                DateTime.MinValue, filterByTime: false, filterRegex: null, excludeRegex: null,
                out var logs, out _);
            return logs.ConvertAll(l => l.level);
        }

        [Test]
        public void Error_MatchesAllThreeConsoleErrorTypes()
        {
            var levels = Levels("error");
            Assert.AreEqual(3, levels.Count, "error 必须命中 Error+Exception+Assert（Console 红色计数语义）");
            CollectionAssert.AreEquivalent(new[] { "Error", "Exception", "Assert" }, levels);
        }

        [Test]
        public void Error_MatchesCaseInsensitively()
        {
            Assert.AreEqual(3, Levels("Error").Count);
            Assert.AreEqual(3, Levels("ERROR").Count);
        }

        [Test]
        public void PreciseLevels_StillAvailable()
        {
            CollectionAssert.AreEqual(new[] { "Assert" }, Levels("assert"), "assert 作为精确级别保留");
            CollectionAssert.AreEqual(new[] { "Exception" }, Levels("exception"), "exception 作为精确级别保留");
        }

        [Test]
        public void WarningAndLog_StaySingleType()
        {
            CollectionAssert.AreEqual(new[] { "Warning" }, Levels("warning"));
            CollectionAssert.AreEqual(new[] { "Log" }, Levels("log"));
        }

        [Test]
        public void All_ReturnsEverything()
        {
            Assert.AreEqual(5, Levels("all").Count);
        }
    }
}
