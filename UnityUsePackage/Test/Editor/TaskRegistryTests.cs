#if UNITY_EDITOR
using System;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class TaskRegistryTests
    {
        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
        }

        [TearDown]
        public void TearDown() => SetUp();

        private static int CountExcludingActiveRunTests() =>
            TaskRegistry.ListActiveAndRecent().Count(r => r.kind != "run_tests");

        [Test]
        public void Schedule_UsesKindAndCompactUtcMilliseconds()
        {
            TaskRegistry.UtcNowOverride = () => new DateTime(2026, 11, 2, 3, 14, 22, 123, DateTimeKind.Utc);

            var id = TaskRegistry.Schedule("refresh_assets");

            Assert.AreEqual("refresh_assets_20261102T031422123Z", id);
            Assert.IsTrue(Regex.IsMatch(id, @"^refresh_assets_\d{8}T\d{9}Z$"));
        }

        [Test]
        public void Schedule_SameMillisecond_AdvancesOnlyLogicalIdTime()
        {
            TaskRegistry.UtcNowOverride = () => new DateTime(2026, 11, 2, 3, 14, 22, 123, DateTimeKind.Utc);

            var first = TaskRegistry.Schedule("refresh_assets");
            var second = TaskRegistry.Schedule("refresh_assets");

            Assert.AreEqual("refresh_assets_20261102T031422123Z", first);
            Assert.AreEqual("refresh_assets_20261102T031422124Z", second);
            Assert.AreNotEqual(first, second);
            Assert.IsNotNull(TaskRegistry.Get(first)!.scheduled_at);
            Assert.IsNotNull(TaskRegistry.Get(second)!.scheduled_at);
        }

        [Test]
        public void Lifecycle_PersistsTerminalResult_AndCompleteIsIdempotent()
        {
            var id = TaskRegistry.Schedule("refresh_assets");
            TaskRegistry.Start(id);
            TaskRegistry.SetPhase(id, "compile");

            Assert.IsTrue(TaskRegistry.Complete(id, TaskRegistry.StatusCompleted, new { answer = 42 }));
            Assert.IsFalse(TaskRegistry.Complete(id, TaskRegistry.StatusFailed, null, "late", "late event"));

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual(TaskRegistry.PhaseDone, record.phase);
            Assert.AreEqual(42, record.result!["answer"]!.Value<int>());
            Assert.IsNull(record.error);
            Assert.IsNotNull(record.started_at);
            Assert.IsNotNull(record.completed_at);
        }

        [Test]
        public void Restore_ReloadsWorkingAndTerminalRecords()
        {
            var id = TaskRegistry.Schedule("refresh_assets");
            TaskRegistry.Start(id);

            TaskRegistry.ClearMemoryForTest();
            Assert.AreEqual(0, CountExcludingActiveRunTests());
            TaskRegistry.RestoreForTest();

            var restored = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusWorking, restored.status);
            Assert.AreEqual(TaskRegistry.PhaseStarted, restored.phase);
            Assert.IsTrue(restored.survives_reload);
            Assert.IsFalse(restored.survives_editor_restart);
        }

        [Test]
        public void Retention_KeepsAllActiveAndLatestHundredTerminal()
        {
            for (var i = 0; i < 105; i++)
            {
                var id = TaskRegistry.Schedule("refresh_assets");
                TaskRegistry.Complete(id, TaskRegistry.StatusCompleted);
            }
            var active = TaskRegistry.Schedule("refresh_assets");

            Assert.AreEqual(101, CountExcludingActiveRunTests());
            Assert.IsNotNull(TaskRegistry.Get(active));
            Assert.AreEqual(100, TaskRegistry.ListActiveAndRecent().Count(r => r.status != TaskRegistry.StatusWorking && r.kind != "run_tests"));
        }

        [Test]
        public void ClearForTest_PreservesWorkingRunTestsUntilTerminal()
        {
            var running = TaskRegistry.Schedule("run_tests");
            var other = TaskRegistry.Schedule("refresh_assets");

            TaskRegistry.ClearForTest();

            Assert.IsNotNull(TaskRegistry.Get(running));
            Assert.IsNull(TaskRegistry.Get(other));
            TaskRegistry.Complete(running, TaskRegistry.StatusCompleted);
            TaskRegistry.ClearForTest();
            Assert.IsNull(TaskRegistry.Get(running));
        }

        [Test]
        public void PublicRecord_DoesNotContainRequestIdOrExecutionPayload()
        {
            var id = TaskRegistry.Schedule("refresh_assets");
            var json = JsonConvert.SerializeObject(TaskRegistry.Get(id));

            StringAssert.DoesNotContain("request_id", json);
            StringAssert.DoesNotContain("payload", json);
        }
    }
}
#endif
