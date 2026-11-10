#if UNITY_EDITOR
using System;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// abort 一级命令（2026-11-10）的分级单测：USL 真中止（注入点）、排队意图摘除+cancelled+
    /// abort marker、已开始不可取消、未找到/已终态幂等、无参便利形态。USL 调度器是交互编辑器
    /// 真单例，经 TaskAbort 的注入点替代；PAQ 走真实实现。
    /// </summary>
    [TestFixture]
    public class TaskAbortTests
    {
        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            TaskAbort.TryCancelQueuedIntent = PendingActionQueue.TryCancel;
            TaskAbort.UslAbortForTest = null;
            TaskAbort.CurrentUslTaskIdForTest = null;
        }

        [TearDown]
        public void TearDown()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            TaskAbort.TryCancelQueuedIntent = null;
            TaskAbort.UslAbortForTest = null;
            TaskAbort.CurrentUslTaskIdForTest = null;
        }

        private static AbortResult Abort(string? json) => (AbortResult)TaskAbort.Abort(json);

        private static string NewQueuedIntent(string kind)
        {
            var id = TaskRegistry.Schedule(kind);
            PendingActionQueue.Enqueue(id, kind, null, PendingActionQueue.PolicyPreserve, "test marker");
            return id;
        }

        [Test]
        public void NoTaskId_RunningUsl_AbortsIt()
        {
            var uslId = TaskRegistry.Schedule("run_usl");
            TaskRegistry.Start(uslId);
            TaskAbort.CurrentUslTaskIdForTest = () => uslId;
            var aborted = new[] { "" };
            TaskAbort.UslAbortForTest = id => { aborted[0] = id; return true; };

            var r = Abort(null);

            Assert.IsTrue(r.success);
            Assert.AreEqual("abort_requested", r.status);
            Assert.AreEqual(uslId, r.task_id);
            Assert.AreEqual(uslId, aborted[0], "无参形态中止的是当前 USL（usl_abort 的直系继任）");
        }

        [Test]
        public void NoTaskId_NothingRunning_ReportsHonestly()
        {
            var r = Abort(null);
            Assert.IsTrue(r.success);
            Assert.AreEqual("no_abortable_task", r.status);
            StringAssert.Contains("status --tasks", r.message);
        }

        [Test]
        public void QueuedIntent_Removed_CancelledTerminal_AndAbortMarkerEmitted()
        {
            var id = NewQueuedIntent(SceneCommands.KindRefreshAssets);
            var markerFired = false;
            PendingActionQueue.OnAbortMarker += OnMarker;
            try
            {
                var r = Abort(JsonConvert.SerializeObject(new { task_id = id }));
                Assert.IsTrue(r.success);
                Assert.AreEqual("cancelled", r.status);
                Assert.AreEqual(0, PendingActionQueue.PendingCount, "intent 必须已摘除");
                var record = TaskRegistry.Get(id)!;
                Assert.AreEqual(TaskRegistry.StatusCancelled, record.status);
                Assert.AreEqual("aborted_by_user", record.error!["type"]!.ToString());
                Assert.IsTrue(markerFired, "abort marker event must fire for a cancelled intent");
            }
            finally
            {
                PendingActionQueue.OnAbortMarker -= OnMarker;
            }

            void OnMarker(PendingActionQueue.PendingIntent intent) => markerFired = true;
        }

        [Test]
        public void StartedIntent_NotCancellable_SaysSoAndKeepsEverything()
        {
            var id = NewQueuedIntent(SceneCommands.KindRefreshAssets);
            var intent = PendingActionQueue.GetIntent(id)!;
            intent.status = PendingActionQueue.StatusStarted;

            var r = Abort(JsonConvert.SerializeObject(new { task_id = id }));

            Assert.IsFalse(r.success);
            Assert.AreEqual("not_cancellable", r.status);
            StringAssert.Contains("cannot be cancelled", r.message);
            StringAssert.Contains($"task completed id={id}", r.message, "必须指路真终态而不是让人重提交");
            Assert.AreEqual(1, PendingActionQueue.PendingCount, "started intent 不得被摘除");
            Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(id)!.status);
        }

        [Test]
        public void UnknownTaskId_NotFound()
        {
            var r = Abort(JsonConvert.SerializeObject(new { task_id = "nope_123" }));
            Assert.IsFalse(r.success);
            Assert.AreEqual("not_found", r.status);
        }

        [Test]
        public void TerminalTask_IdempotentNoOp()
        {
            var id = TaskRegistry.Schedule("run_usl");
            TaskRegistry.Start(id);
            TaskRegistry.Complete(id, TaskRegistry.StatusCompleted, new { done = true });

            var r = Abort(JsonConvert.SerializeObject(new { task_id = id }));

            Assert.IsTrue(r.success);
            Assert.AreEqual("already_completed", r.status);
        }

        [Test]
        public void UslTaskId_MismatchedScheduler_ReportsNotActive()
        {
            var id = TaskRegistry.Schedule("run_usl");
            TaskRegistry.Start(id);
            TaskAbort.UslAbortForTest = _ => false; // 调度器空闲/已跨终态的窗口

            var r = Abort(JsonConvert.SerializeObject(new { task_id = id }));

            Assert.IsFalse(r.success);
            Assert.AreEqual("not_cancellable", r.status);
        }
    }
}
#endif
