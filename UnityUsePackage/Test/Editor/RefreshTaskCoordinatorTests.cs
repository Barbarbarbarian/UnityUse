#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            RefreshTaskCoordinator.ImportOverrideForTest = null;
            SceneCommands.PlayModeOverrideForTest = null;
            RefreshTaskCoordinator.SetRecoveryForTest(true);
        }

        [TearDown]
        public void TearDown()
        {
            RefreshTaskCoordinator.VerdictOverrideForTest = null;
            RefreshTaskCoordinator.UtcNowOverrideForTest = null;
            RefreshTaskCoordinator.IsCompilingOverrideForTest = null;
            RefreshTaskCoordinator.IsUpdatingOverrideForTest = null;
            RefreshTaskCoordinator.PlayingOverrideForTest = null;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = null;
            RefreshTaskCoordinator.ImportOverrideForTest = null;
            SceneCommands.PlayModeOverrideForTest = null;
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
        public void StopForRefresh_WaitsForStableEditBeforeImporting()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var intent = PendingActionQueue.GetIntent(id)!;

            Assert.IsTrue(RefreshTaskCoordinator.Execute(intent));
            Assert.AreEqual(0, imports, "退出过渡期间不得 import");
            Assert.AreEqual("waiting_for_edit", TaskRegistry.Get(id)!.phase);

            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(1, imports, "EnteredEditMode 后才允许 import");
            Assert.AreEqual("compile", TaskRegistry.Get(id)!.phase);
        }

        [Test]
        public void StopForRefresh_ExitReloadKeepsIdAndDoesNotFail()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            RefreshTaskCoordinator.Execute(PendingActionQueue.GetIntent(id)!);

            RefreshTaskCoordinator.PlayingOverrideForTest = false;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            SimulateDomainReload();

            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusWorking, task.status);
            Assert.AreEqual(id, task.task_id);
            Assert.AreEqual(1, imports);
        }

        [Test]
        public void StopForRefresh_TimeoutFailsWithoutImport()
        {
            var payload = RefreshTaskCoordinator.CreatePayload(RefreshCompileNote.StateUpToDate, "playing");
            var id = NewStartedTask(payload);
            var imports = 0;
            RefreshTaskCoordinator.ImportOverrideForTest = () => imports++;
            RefreshTaskCoordinator.PlayingOverrideForTest = true;
            RefreshTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var intent = PendingActionQueue.GetIntent(id)!;
            var state = JsonConvert.DeserializeObject<Dictionary<string, object>>(intent.payloadJson!)!;
            state["exitRequestedUtc"] = "2026-11-02T03:12:21.0000000Z";
            state["exitRequested"] = true;
            PendingActionQueue.UpdatePayload(id, JsonConvert.SerializeObject(state));

            RefreshTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(0, imports);
            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, task.status);
            Assert.AreEqual("stop_play_timeout", task.error!["type"]!.Value<string>());
            Assert.AreEqual(false, task.result!["will_resume"]!.Value<bool>());
        }

        [Test]
        public void RefreshActive_BlocksPlayModeEnter()
        {
            var refreshId = TaskRegistry.Schedule(SceneCommands.KindRefreshAssets);
            var result = PlayModeCommands.SetPlayMode("{\"action\":\"enter\"}");

            Assert.IsFalse(result.success);
            Assert.AreEqual("busy", result.status);
            Assert.AreEqual(refreshId, result.blocking_task_id);
        }

        [Test]
        public void PendingPlayEnter_BlocksRefresh()
        {
            var playId = TaskRegistry.Schedule("play_mode");
            SceneCommands.PlayModeOverrideForTest = true;

            var result = SceneCommands.RefreshAssets();

            Assert.IsFalse(result.success);
            Assert.AreEqual("busy", result.status);
            Assert.AreEqual(playId, result.blocking_task_id);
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
        public void PostReloadStale_Raced_NamesRaceAndSaysRefreshAgain()
        {
            var racedVerdict = Verdict(RefreshCompileNote.StateStale);
            racedVerdict.raced_assemblies.Add("AtomViz.Runtime");
            RefreshTaskCoordinator.VerdictOverrideForTest = () => racedVerdict;
            var id = NewStartedTask("{\"compileRequestedUtc\":\"2026-11-02T03:14:20.0000000Z\"}",
                RefreshCompileNote.StateStale);
            RefreshTaskCoordinator.OnCompilationFinished(new[] { id });

            SimulateDomainReload();

            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual("post_reload_stale", record.error!["type"]!.Value<string>(),
                "reason/type unchanged — the race is disclosed additively");
            var message = record.error["message"]!.Value<string>();
            StringAssert.Contains("raced: AtomViz.Runtime", message);
            StringAssert.Contains("Refresh again", message);
            StringAssert.DoesNotContain("Sources remain newer than compiled dlls", message,
                "the old wording read as 'the compile did not take effect' and drove the BioMed touch loop");
            CollectionAssert.AreEqual(new[] { "AtomViz.Runtime" },
                record.result!["script_compile"]!["raced_assemblies"]!.ToObject<string[]>());
        }

        [Test]
        public void PostReloadStale_NotRaced_AttributesToEditsDuringRefresh()
        {
            var message = RefreshTaskCoordinator.PostReloadStaleMessage(Verdict(RefreshCompileNote.StateStale));
            StringAssert.Contains("saved during the compile or the domain reload", message);
            StringAssert.Contains("Refresh again", message);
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
