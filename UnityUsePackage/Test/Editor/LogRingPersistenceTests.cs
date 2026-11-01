#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// LogRingPersistence 的写入/回读/轮转/清空测试。
    /// 每个测试用独立临时目录与唯一 guid 标记，避免与真实日志流交叉污染。
    /// </summary>
    [TestFixture]
    public class LogRingPersistenceTests
    {
        private string _dir = null!;
        private string _tag = null!;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "unityuse_lring_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _tag = Guid.NewGuid().ToString("N");
            LogRingPersistence.DirectoryOverride = _dir;
        }

        [TearDown]
        public void TearDown()
        {
            LogRingPersistence.DirectoryOverride = null;
            try
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
            catch (Exception)
            {
                // 清理失败不影响后续测试
            }
        }

        private LogCommands.LogEntry MakeEntry(string text)
        {
            return new LogCommands.LogEntry
            {
                timestamp = DateTime.Now.ToString("o"),
                level = "Log",
                message = $"{_tag}:{text}",
            };
        }

        private string RingPath => Path.Combine(_dir, ".unityuse", "logs", "editor_ring.jsonl");

        [Test]
        public void AppendFlush_LoadTail_ReturnsEntriesInOrder()
        {
            LogRingPersistence.Append(MakeEntry("one"));
            LogRingPersistence.Append(MakeEntry("two"));
            LogRingPersistence.Append(MakeEntry("three"));
            LogRingPersistence.Flush();

            Assert.IsTrue(File.Exists(RingPath));

            var loaded = LogRingPersistence.LoadTail(10)
                .Where(e => e.message.Contains(_tag)).ToList();
            Assert.AreEqual(3, loaded.Count);
            Assert.AreEqual($"{_tag}:one", loaded[0].message);
            Assert.AreEqual($"{_tag}:two", loaded[1].message);
            Assert.AreEqual($"{_tag}:three", loaded[2].message);
        }

        [Test]
        public void FrameField_RoundTripsThroughRing_AndOldLinesReadAsNull()
        {
            // 新条目带帧号：落盘回读保帧号
            var withFrame = MakeEntry("framed");
            withFrame.frame = 41297;
            var withoutFrame = MakeEntry("frameless");
            LogRingPersistence.Append(withFrame);
            LogRingPersistence.Append(withoutFrame);
            LogRingPersistence.Flush();

            var loaded = LogRingPersistence.LoadTail(10)
                .Where(e => e.message.Contains(_tag)).ToList();
            Assert.AreEqual(41297, loaded.First(e => e.message.EndsWith("framed")).frame);
            Assert.IsNull(loaded.First(e => e.message.EndsWith("frameless")).frame);

            // 旧格式行（无 frame 字段）回读为 null——向后兼容
            File.AppendAllText(RingPath,
                "{\"timestamp\":\"2026-01-01T00:00:00\",\"level\":\"Log\",\"message\":\"" + _tag + ":legacy\"}\n");
            var afterLegacy = LogRingPersistence.LoadTail(10)
                .Where(e => e.message.Contains(_tag)).ToList();
            var legacy = afterLegacy.First(e => e.message.EndsWith("legacy"));
            Assert.IsNull(legacy.frame);
            Assert.AreEqual("Log", legacy.level);
        }

        [Test]
        public void LoadTail_MissingFile_ReturnsEmpty()
        {
            var loaded = LogRingPersistence.LoadTail(10);
            Assert.AreEqual(0, loaded.Count);
        }

        [Test]
        public void Rotation_KeepsTailWithinLimit()
        {
            // 与内存环 4000 条对齐（2026-11-01）：越过触发线 → 轮转保留 4000 行，
            // LoadTail(4000) 的跨重载回灌窗口从此全额兑现
            var total = LogRingPersistence.RotateTriggerLines + 500;
            for (var i = 0; i < total; i++)
            {
                LogRingPersistence.Append(MakeEntry($"e{i:D4}"));
            }
            LogRingPersistence.Flush();

            var lines = File.ReadAllLines(RingPath);
            Assert.LessOrEqual(lines.Length, LogRingPersistence.RotateKeepLines,
                "轮转后文件应保留在 4000 行以内");

            // 我自己的条目最后被写入，应完整保留在轮转后的尾部
            var mine = LogRingPersistence.LoadTail(LogRingPersistence.RotateKeepLines)
                .Where(e => e.message.Contains(_tag)).ToList();
            Assert.AreEqual(LogRingPersistence.RotateKeepLines, mine.Count, "轮转应保留末尾 4000 条");
            Assert.AreEqual($"{_tag}:e{total - 1:D4}", mine[mine.Count - 1].message);
        }

        [Test]
        public void Clear_DeletesFile()
        {
            LogRingPersistence.Append(MakeEntry("x"));
            LogRingPersistence.Flush();
            Assert.IsTrue(File.Exists(RingPath));

            LogRingPersistence.Clear();

            Assert.IsFalse(File.Exists(RingPath));
        }
    }
}
#endif
