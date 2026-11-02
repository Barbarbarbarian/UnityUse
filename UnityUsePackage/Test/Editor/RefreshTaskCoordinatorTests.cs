#if UNITY_EDITOR
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class RefreshTaskCoordinatorTests
    {
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            RefreshStallWatchdog.ClearForTest();
            EditorCompileGate.ClearForTest();
            SessionState.SetInt("UnityUse.Refresh.NoOpStreak", 0);
            _now = new DateTime(2026, 11, 2, 3, 14, 22, DateTimeKind.Utc);
            RefreshTaskCoordinator.UtcNowOverrideForTest = () => _now;
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateUpToDate);
            RefreshTaskCoordinator.IsCompilingOverrideForTest = false;
            RefreshTaskCoordinator.IsUpdatingOverrideForTest = false;
            RefreshTaskCoordinator.SetRecoveryForTest(true);
        }

        [TearDown]
        public void TearDown()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = null;
            RefreshTaskCoordinator.UtcNowOverrideForTest = null;
            RefreshTaskCoordinator.IsCompilingOverrideForTest = null;
            RefreshTaskCoordinator.IsUpdatingOverrideForTest = null;
            RefreshTaskCoordinator.SetRecoveryForTest(true);
            RefreshStallWatchdog.ClearForTest();
            EditorCompileGate.ClearForTest();
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            SessionState.SetInt("UnityUse.Refresh.NoOpStreak", 0);
        }

        [Test]
        public void NoCompile_CompletesWithPostVerdict()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");

            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual("no_compile", record.result!["reason"]!.Value<string>());
            Assert.AreEqual(RefreshCompileNote.StateUpToDate,
                record.result["script_compile"]!["state"]!.Value<string>());
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }

        [Test]
        public void NoCompileStreak_MovesToRealTerminalPath()
        {
            var first = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            var second = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();

            var note = TaskRegistry.Get(second)!.result!["script_compile"]!["note"]!.Value<string>();
            StringAssert.Contains("#2", note);
            Assert.AreEqual(TaskRegistry.StatusCompleted, TaskRegistry.Get(first)!.status);

            var third = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            StringAssert.Contains("#3", TaskRegistry.Get(third)!.result!["script_compile"]!["note"]!.Value<string>());
            var fourth = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            StringAssert.DoesNotContain("in a row with nothing to compile",
                TaskRegistry.Get(fourth)!.result!["script_compile"]!["note"]!.Value<string>());
        }

        [Test]
        public void RealCompileAfterNoOps_ResetsStreakInsteadOfCountingReloadAsNoOp()
        {
            var first = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            var second = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:11.0000000Z\"}");
            RefreshTaskCoordinator.BeforePendingTick();
            Assert.AreEqual(2, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0));

            var real = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}",
                RefreshCompileNote.StateStale);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { real });
            SimulateDomainReload();

            Assert.AreEqual(0, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0));
            StringAssert.DoesNotContain("in a row with nothing to compile",
                TaskRegistry.Get(real)!.result!["script_compile"]!["note"]!.Value<string>());
        }

        [Test]
        public void CompileFailure_CompletesWithoutWaitingForReload()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateFailed);
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");

            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("compile_failed", record.error!["type"]!.Value<string>());
        }

        [Test]
        public void ExpectedReload_RecoversSameIdAndCompletesPostState()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });
            Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(id)!.status);

            SimulateDomainReload();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual("reloaded", record.result!["reason"]!.Value<string>());
            Assert.AreEqual(id, record.task_id);
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            Assert.AreEqual(1, SessionState.GetInt("UnityUse.Refresh.NoOpStreak", 0),
                "pre/post up_to_date 的 ILPP 空 reload 同样算 no-op");
        }

        [Test]
        public void CompilationWithoutReload_CompletesAfterQuietWindow()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });
            _now = _now.AddSeconds(3);

            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual("no_reload", TaskRegistry.Get(id)!.result!["reason"]!.Value<string>());
        }

        [Test]
        public void UnexpectedReload_FailsInsteadOfReplayingImport()
        {
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}");
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            PendingActionQueue.RecoverForTest();
            TaskRegistry.RestoreForTest();
            RefreshTaskCoordinator.SetRecoveryForTest(false);

            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("domain_reload", record.error!["type"]!.Value<string>());
        }

        [Test]
        public void StalledCompile_EndsWithSingleTimeout()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = () => Verdict(RefreshCompileNote.StateStale);
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:12:21.0000000Z\"}");

            RefreshTaskCoordinator.BeforePendingTick();
            var completedAt = TaskRegistry.Get(id)!.completed_at;
            RefreshTaskCoordinator.BeforePendingTick();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("timeout", record.error!["type"]!.Value<string>());
            Assert.AreEqual(completedAt, record.completed_at);
        }

        private static string NewStartedTask(string payload, string preState = RefreshCompileNote.StateUpToDate)
        {
            if (!payload.Contains("preState"))
                payload = payload.Replace("{", "{\"preState\":\"" + preState + "\",");
            var id = TaskRegistry.Schedule(SceneCommands.KindRefreshAssets);
            TaskRegistry.Start(id);
            PendingActionQueue.Enqueue(
                id, SceneCommands.KindRefreshAssets, payload,
                PendingActionQueue.PolicyPreserve, SceneCommands.MarkerRefreshTriggered);
            var intent = PendingActionQueue.GetIntent(id)!;
            intent.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(id, payload);
            return id;
        }

        private void SimulateDomainReload()
        {
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            PendingActionQueue.RecoverForTest();
            TaskRegistry.RestoreForTest();
            RefreshTaskCoordinator.SetRecoveryForTest(false);
            RefreshTaskCoordinator.BeforePendingTick();
        }

        private static RefreshCompileNote.ScriptCompileVerdict Verdict(string state) => new()
        {
            state = state,
            note = state,
            first_error = state == RefreshCompileNote.StateFailed ? "CS1002: test compile error" : "",
        };
    }
}
#endif
