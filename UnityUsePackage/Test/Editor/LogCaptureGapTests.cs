#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 退出 Play 的日志黑障回归。实测（Unity 2022.3，2026-12-24）：退出 Play 不重载域，
    /// 原生侧在 ExitingPlayMode 处理器返回后停止向仍订阅着的 logMessageReceived /
    /// logMessageReceivedThreaded 派发，直到下一次有人订阅该事件才恢复——退出方向的
    /// play_mode 完成标记正落在窗口里，get_logs / await_log 永远等不到。
    /// 黑障无法在测试里真实触发（要一次真实的 Play 退出过渡），用"摘掉事件、托管侧仍
    /// 以为订阅着"等价模拟；每条用唯一标记，不与真实日志流交叉。
    /// </summary>
    [TestFixture]
    public class LogCaptureGapTests
    {
        private string _tag = null!;

        [SetUp]
        public void SetUp()
        {
            _tag = "gap_" + Guid.NewGuid().ToString("N");
            PendingActionQueue.ClearForTest();
        }

        [TearDown]
        public void TearDown()
        {
            LogCommands.RestoreCaptureForTest();
            PlayModeTaskCoordinator.PlayingOverrideForTest = null;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = null;
            PendingActionQueue.ClearForTest();
        }

        private static int Count(string message) =>
            LogCommands.SnapshotEntries().Count(e => e.message == message);

        private static int CountPrefix(string prefix) =>
            LogCommands.SnapshotEntries().Count(e => e.message.StartsWith(prefix, StringComparison.Ordinal));

        [Test]
        public void LogCaptured_CallbackAlive_IngestsExactlyOnce()
        {
            // 回调正常送达：走正常采集路径，直达路径不得再入一次（重复标记会让 await_log --count 双计）
            var message = $"{_tag} plain";
            LogCommands.LogCaptured(message);
            Assert.AreEqual(1, Count(message));
        }

        [Test]
        public void LogCaptured_DuringCaptureGap_StillReachesRing()
        {
            LogCommands.SimulateCaptureLossForTest();
            var plain = $"{_tag} lost-plain";
            Debug.Log(plain);
            Assert.AreEqual(0, Count(plain), "前置：模拟黑障期间普通日志确实不进环");

            var marker = $"{_tag} task completed id=play_mode_20261224T000000000Z";
            LogCommands.LogCaptured(marker);
            Assert.AreEqual(1, Count(marker), "黑障窗口内的标记必须进环，且只入一次");
        }

        [Test]
        public void LogCaptured_DuringCaptureGap_RearmsCaptureForLaterLogs()
        {
            LogCommands.SimulateCaptureLossForTest();
            LogCommands.LogCaptured($"{_tag} marker");

            var later = $"{_tag} later-plain";
            Debug.Log(later);
            Assert.AreEqual(1, Count(later), "标记之后的普通日志恢复采集（不再等下一条命令来复活）");
        }

        [Test]
        public void EnteredEditMode_RearmsCapture()
        {
            LogCommands.SimulateCaptureLossForTest();
            LogCommands.RaisePlayModeStateChangedForTest(PlayModeStateChange.EnteredEditMode);

            var after = $"{_tag} after-entered-edit-mode";
            Debug.Log(after);
            Assert.AreEqual(1, Count(after));
        }

        [Test]
        public void OtherPlayModeStates_LeaveCaptureIntact()
        {
            LogCommands.RaisePlayModeStateChangedForTest(PlayModeStateChange.EnteredPlayMode);
            LogCommands.RaisePlayModeStateChangedForTest(PlayModeStateChange.ExitingEditMode);

            var message = $"{_tag} still-captured";
            Debug.Log(message);
            Assert.AreEqual(1, Count(message));
        }

        [Test]
        public void TaskRegistry_Marker_EmitterIsWiredToVerifiedPath()
        {
            // 桥接由 [InitializeOnLoad] 注入；任务标记是 agent await_log 的锚点，
            // 漏接就会退回裸 Debug.Log（黑障里丢）
            var verified = typeof(LogCommands).GetMethod(nameof(LogCommands.LogCaptured),
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(TaskRegistry.LogEmitterForTest?.Method, Is.EqualTo(verified));
        }

        [Test]
        public void TaskRegistry_Markers_SurviveCaptureGap()
        {
            Assume.That(TaskRegistry.LogEmitterForTest, Is.Not.Null, "TaskRegistryEditorBridge 尚未注入发射器");
            LogCommands.SimulateCaptureLossForTest();

            var id = TaskRegistry.Schedule("play_mode");
            var scheduled = $"[UnityUse] task scheduled id={id} kind=play_mode";
            var completedPrefix = $"[UnityUse] task completed id={id} kind=play_mode status={TaskRegistry.StatusCompleted}: ";
            Assert.IsTrue(TaskRegistry.Complete(id, TaskRegistry.StatusCompleted, new { reason = "reached_target" }),
                "前置：任务本次首次落终态（标记才会发出）");

            var entries = LogCommands.SnapshotEntries();
            var completed = entries.FirstOrDefault(e => e.message.StartsWith(completedPrefix, StringComparison.Ordinal));
            Assert.IsNotNull(completed, "退出方向的 task completed 标记在黑障里也必须进日志环");
            StringAssert.Contains("\"reason\":\"reached_target\"", completed!.message);
            Assert.AreEqual(LogType.Log.ToString(), completed.level, "直达路径与回调路径的条目形状一致");
            Assert.AreEqual(1, CountPrefix(completedPrefix));
            Assert.AreEqual(1, Count(scheduled), "scheduled 等非终态行同样不丢");
        }

        [Test]
        public void PlayModeCoordinator_ExitCompletion_LineSurvivesCaptureGap()
        {
            // 退出方向：目标 edit，完成发生在 EnteredEditMode 事件里（completion_source=play_mode_state_changed）——
            // 真实环境里这正是黑障窗口
            LogCommands.SimulateCaptureLossForTest();
            PlayModeTaskCoordinator.PlayingOverrideForTest = false;
            PlayModeTaskCoordinator.PlayingOrWillChangeOverrideForTest = false;
            var id = TaskRegistry.Schedule("play_mode");
            TaskRegistry.Start(id);
            var payload = PlayModeTaskCoordinator.CreatePayload(false);
            PendingActionQueue.Enqueue(id, "play_mode", payload, PendingActionQueue.PolicyPreserve, "play mode changed");
            PendingActionQueue.GetIntent(id)!.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(id, payload);

            PlayModeTaskCoordinator.HandlePlayModeStateChanged(PlayModeStateChange.EnteredEditMode);

            var prefix = $"[UnityUse] play mode changed mode=edit task_id={id} ";
            var entries = LogCommands.SnapshotEntries();
            var line = entries.FirstOrDefault(e => e.message.StartsWith(prefix, StringComparison.Ordinal));
            Assert.IsNotNull(line, "退出方向的 play mode changed 标记必须进日志环");
            StringAssert.Contains("completion_source=play_mode_state_changed", line!.message);
            Assert.AreEqual(1, CountPrefix(prefix));
            Assert.AreEqual(1, CountPrefix($"[UnityUse] task completed id={id} kind=play_mode status={TaskRegistry.StatusCompleted}: "));
        }
    }
}
#endif
