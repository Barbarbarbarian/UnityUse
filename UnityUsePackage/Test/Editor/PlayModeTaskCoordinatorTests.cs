#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    [TestFixture]
    public class PlayModeTaskCoordinatorTests
    {
        private DateTime _now;
        private readonly List<string> _logs = new();

        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            _logs.Clear();
            Application.logMessageReceived += Capture;
            _now = new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Utc);
            PlayModeTaskCoordinator.UtcNowOverrideForTest = () => _now;
            PlayModeTaskCoordinator.PlayingOverrideForTest = false;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
            PlayModeTaskCoordinator.UtcNowOverrideForTest = null;
            PlayModeTaskCoordinator.PlayingOverrideForTest = null;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = null;
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
        }

        private void Capture(string condition, string stackTrace, LogType type) => _logs.Add(condition);

        [Test]
        public void MissedEvent_StablePlayTarget_RecoversFromPolling()
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = true;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var id = NewWorkingTask(targetPlaying: true, withIntent: false);

            PlayModeTaskCoordinator.HandlePlayModeStateChanged(PlayModeStateChange.EnteredPlayMode);

            Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(id)!.status);
            StringAssert.Contains("intent not recovered", string.Join("\n", _logs));
            StringAssert.Contains(id, string.Join("\n", _logs));

            AddStartedIntent(id, targetPlaying: true);
            PlayModeTaskCoordinator.BeforePendingTick();

            AssertCompleted(id, "stable_state_poll", "play");
        }

        [Test]
        public void MissedEvent_StableEditTarget_CompletesFromPolling()
        {
            var id = NewWorkingTask(targetPlaying: false);

            PlayModeTaskCoordinator.BeforePendingTick();

            AssertCompleted(id, "stable_state_poll", "edit");
        }

        [Test]
        public void EnteredEvent_NormalPath_CompletesFromEvent()
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = true;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var id = NewWorkingTask(targetPlaying: true);

            PlayModeTaskCoordinator.HandlePlayModeStateChanged(PlayModeStateChange.EnteredPlayMode);

            AssertCompleted(id, "play_mode_state_changed", "play");
        }

        [Test]
        public void TransitioningTarget_RemainsWorking()
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = false;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var id = NewWorkingTask(targetPlaying: true);
            _now = _now.AddSeconds(3);

            PlayModeTaskCoordinator.BeforePendingTick();

            Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(id)!.status);
            Assert.AreEqual(1, PendingActionQueue.PendingCount);
        }

        [Test]
        public void StableWrongStateAfterQuietWindow_FailsTargetNotReached()
        {
            var id = NewWorkingTask(targetPlaying: true);
            _now = _now.AddSeconds(3);

            PlayModeTaskCoordinator.BeforePendingTick();

            AssertFailed(id, "target_not_reached", "stable_wrong_state");
        }

        [Test]
        public void StablePlayTarget_WinsOverTimeout()
        {
            AssertStableTargetWinsOverTimeout(targetPlaying: true);
        }

        [Test]
        public void StableEditTarget_WinsOverTimeout()
        {
            AssertStableTargetWinsOverTimeout(targetPlaying: false);
        }

        private void AssertStableTargetWinsOverTimeout(bool targetPlaying)
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = targetPlaying;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = targetPlaying;
            var id = NewWorkingTask(targetPlaying);
            _now = _now.AddSeconds(121);

            PlayModeTaskCoordinator.BeforePendingTick();

            AssertCompleted(id, "stable_state_poll", targetPlaying ? "play" : "edit");
        }

        [Test]
        public void TimeoutWithoutStableTarget_FailsTimeout()
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = false;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var id = NewWorkingTask(targetPlaying: true);
            _now = _now.AddSeconds(121);

            PlayModeTaskCoordinator.BeforePendingTick();

            AssertFailed(id, "timeout", "timeout");
        }

        [Test]
        public void PendingTick_DomainReloadRecovery_CompletesBeforeDispatch()
        {
            PlayModeTaskCoordinator.PlayingOverrideForTest = true;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = true;
            var id = NewWorkingTask(targetPlaying: true);
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            TaskRegistry.RestoreForTest();

            PendingActionQueue.TickForTest();

            AssertCompleted(id, "stable_state_poll", "play");
        }

        private static string NewWorkingTask(bool targetPlaying, bool withIntent = true)
        {
            var id = TaskRegistry.Schedule("play_mode");
            TaskRegistry.Start(id);
            if (withIntent) AddStartedIntent(id, targetPlaying);
            return id;
        }

        private static void AddStartedIntent(string id, bool targetPlaying)
        {
            var payload = PlayModeTaskCoordinator.CreatePayload(targetPlaying);
            PendingActionQueue.Enqueue(id, "play_mode", payload,
                PendingActionQueue.PolicyPreserve, "play mode changed");
            var intent = PendingActionQueue.GetIntent(id)!;
            intent.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(id, payload);
        }

        private static void AssertCompleted(string id, string source, string mode)
        {
            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, record.status);
            Assert.AreEqual("reached_target", record.result!["reason"]!.Value<string>());
            Assert.AreEqual(source, record.result["completion_source"]!.Value<string>());
            Assert.AreEqual(mode, record.result["mode"]!.Value<string>());
            Assert.AreEqual(mode == "play", record.result["is_playing"]!.Value<bool>());
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }

        private static void AssertFailed(string id, string errorType, string source)
        {
            var record = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, record.status);
            Assert.AreEqual(errorType, record.error!["type"]!.Value<string>());
            Assert.AreEqual(source, record.result!["completion_source"]!.Value<string>());
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }
    }
}
#endif
