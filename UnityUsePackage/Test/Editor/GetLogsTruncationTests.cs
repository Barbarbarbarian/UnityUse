#if UNITY_EDITOR
using System;
using NUnit.Framework;
using UnityUse.Editor.Commands;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// get_logs 截断可见性字段测试（2026-09）：total_matches 扫满缓冲区、truncated 如实报告、
    /// requested_count 回显钳制前的请求值。用唯一 filter 隔离测试自身的日志。
    /// </summary>
    [TestFixture]
    public class GetLogsTruncationTests
    {
        private const string Tag = "UNITYUSE_TRUNC_TEST_";

        [SetUp]
        public void SetUp()
        {
            LogCommands.ClearLogs();
            Debug.Log(Tag + "a");
            Debug.Log(Tag + "b");
            Debug.Log(Tag + "c");
        }

        [TearDown]
        public void TearDown()
        {
            LogCommands.ClearLogs();
        }

        private static LogCommands.GetLogsResult Get(int count)
        {
            var json = $"{{\"count\": {count}, \"filter\": \"{Tag}\"}}";
            return LogCommands.GetLogs(json);
        }

        [Test]
        public void CountBelowMatches_NotTruncated()
        {
            var result = Get(3);

            Assert.That(result.success, Is.True);
            Assert.That(result.count, Is.EqualTo(3));
            Assert.That(result.total_matches, Is.EqualTo(3));
            Assert.That(result.truncated, Is.False);
        }

        [Test]
        public void CountAboveMatches_TruncatedWithTotal()
        {
            var result = Get(2);

            Assert.That(result.count, Is.EqualTo(2));
            Assert.That(result.total_matches, Is.EqualTo(3), "匹配计数必须扫满缓冲区，与返回条数区分");
            Assert.That(result.truncated, Is.True);
            // 返回的是最新的 N 条，2026-10-29 起输出 newest-first（最旧的一条被截掉）
            Assert.That(result.logs[0].message, Does.Contain(Tag + "c"), "newest match must be logs[0]");
            Assert.That(result.logs[1].message, Does.Contain(Tag + "b"), "second-newest match must be logs[1]");
        }

        [Test]
        public void RequestedCountEchoed_BeforeClamp()
        {
            var result = Get(600);

            Assert.That(result.requested_count, Is.EqualTo(600), "回显钳制前的原始请求");
            Assert.That(result.count, Is.EqualTo(3), "实际返回不超过缓冲区内的匹配数");
            Assert.That(result.truncated, Is.False);
        }

        [Test]
        public void DefaultRequestedCount_IsFifty()
        {
            var result = LogCommands.GetLogs($"{{\"filter\": \"{Tag}\"}}");

            Assert.That(result.requested_count, Is.EqualTo(50));
            Assert.That(result.count, Is.EqualTo(3));
        }

        [Test]
        public void InvalidSince_ReturnsProtocolError()
        {
            // 静默忽略坏时间戳会让轮询方拿到上一轮的同名 marker——必须显式报错
            var result = LogCommands.GetLogs($"{{\"since\": \"not-a-timestamp\", \"filter\": \"{Tag}\"}}");

            Assert.That(result.success, Is.False);
            Assert.That(result.error, Does.Contain("since"));
        }

        [Test]
        public void SinceInFuture_FiltersOutAllEntries()
        {
            var future = DateTime.Now.AddHours(1).ToString("O");
            var result = LogCommands.GetLogs($"{{\"since\": \"{future}\", \"filter\": \"{Tag}\"}}");

            Assert.That(result.success, Is.True);
            Assert.That(result.count, Is.EqualTo(0));
            Assert.That(result.total_matches, Is.EqualTo(0));
        }

        [Test]
        public void SinceInPast_KeepsAllEntries()
        {
            var past = DateTime.Now.AddHours(-1).ToString("O");
            var result = LogCommands.GetLogs($"{{\"since\": \"{past}\", \"filter\": \"{Tag}\"}}");

            Assert.That(result.success, Is.True);
            Assert.That(result.count, Is.EqualTo(3));
        }
    }
}
#endif
