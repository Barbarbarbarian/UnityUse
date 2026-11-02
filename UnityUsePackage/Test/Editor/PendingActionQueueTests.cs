#if UNITY_EDITOR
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
    /// <summary>
    /// PendingActionQueue 的登记/持久化/恢复矩阵测试。
    /// 恢复场景通过直接向 SessionState 写入意图列表后调 RecoverForTest 模拟域重载。
    /// </summary>
    [TestFixture]
    public class PendingActionQueueTests
    {
        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
        }

        [TearDown]
        public void TearDown() => SetUp();

        private static void WriteSessionState(params PendingActionQueue.PendingIntent[] intents)
        {
            // PendingActionQueue 用 Newtonsoft 反序列化顶层数组；
            // JsonUtility 按字段原名序列化单个对象，这里手动拼成数组格式
            var parts = intents.Select(JsonUtility.ToJson).ToArray();
            SessionState.SetString(PendingActionQueue.PersistKey, "[" + string.Join(",", parts) + "]");
        }

        private static PendingActionQueue.PendingIntent MakeIntent(string id, string status, string policy, string marker = null)
        {
            return new PendingActionQueue.PendingIntent
            {
                id = id,
                kind = "test_kind",
                enqueuedAt = "2026-01-01T00:00:00.0000000+08:00",
                status = status,
                resumePolicy = policy,
                markerName = marker,
            };
        }

        [Test]
        public void Enqueue_PersistsToSessionState()
        {
            PendingActionQueue.Enqueue("test_kind", null, PendingActionQueue.PolicyRerun, null);

            var json = SessionState.GetString(PendingActionQueue.PersistKey, "");
            StringAssert.Contains("test_kind", json);
            Assert.AreEqual(1, PendingActionQueue.PendingCount);
        }

        [Test]
        public void Complete_RemovesIntent()
        {
            var id = PendingActionQueue.Enqueue("test_kind", null, PendingActionQueue.PolicyRerun, null);

            PendingActionQueue.Complete(id);

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            var json = SessionState.GetString(PendingActionQueue.PersistKey, "");
            StringAssert.DoesNotContain("test_kind", json);
        }

        [Test]
        public void Recover_QueuedRerun_Requeues()
        {
            WriteSessionState(MakeIntent("a", PendingActionQueue.StatusQueued, PendingActionQueue.PolicyRerun));

            PendingActionQueue.RecoverForTest();

            Assert.AreEqual(1, PendingActionQueue.PendingCount);
            // 重新排队后仍是 queued（可被再次执行/恢复）
            var json = SessionState.GetString(PendingActionQueue.PersistKey, "");
            StringAssert.Contains(PendingActionQueue.StatusQueued, json);
        }

        [Test]
        public void Recover_StartedRerun_Dropped()
        {
            WriteSessionState(MakeIntent("b", PendingActionQueue.StatusStarted, PendingActionQueue.PolicyRerun));

            PendingActionQueue.RecoverForTest();

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }

        [Test]
        public void Recover_AbortMarker_EmitsEventAndDrops()
        {
            // queued 与 started 两种状态的 abort-marker 意图都应输出终态并丢弃
            WriteSessionState(MakeIntent("c2", PendingActionQueue.StatusStarted, PendingActionQueue.PolicyAbortMarker, "m finished"),
                              MakeIntent("c3", PendingActionQueue.StatusQueued, PendingActionQueue.PolicyAbortMarker, "m finished"));

            var aborted = new List<string>();
            PendingActionQueue.OnAbortMarker += Handler;
            try
            {
                PendingActionQueue.RecoverForTest();
            }
            finally
            {
                PendingActionQueue.OnAbortMarker -= Handler;
            }

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            CollectionAssert.Contains(aborted, "c2");
            CollectionAssert.Contains(aborted, "c3");

            void Handler(PendingActionQueue.PendingIntent intent) => aborted.Add(intent.id);
        }

        [Test]
        public void Recover_Ignore_DropsSilently()
        {
            WriteSessionState(MakeIntent("d", PendingActionQueue.StatusQueued, PendingActionQueue.PolicyIgnore));

            var aborted = new List<string>();
            PendingActionQueue.OnAbortMarker += Handler;
            try
            {
                PendingActionQueue.RecoverForTest();
            }
            finally
            {
                PendingActionQueue.OnAbortMarker -= Handler;
            }

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            Assert.AreEqual(0, aborted.Count);

            void Handler(PendingActionQueue.PendingIntent intent) => aborted.Add(intent.id);
        }

        [Test]
        public void Enqueue_ExternalTaskId_ReusesIdentity()
        {
            var taskId = TaskRegistry.Schedule("refresh_assets");

            var id = PendingActionQueue.Enqueue(
                taskId, "refresh_assets", "{}", PendingActionQueue.PolicyPreserve, null);

            Assert.AreEqual(taskId, id);
            Assert.AreEqual(taskId, PendingActionQueue.GetIntent(id)!.id);
        }

        [Test]
        public void Recover_QueuedPreserve_RequeuesWithoutChangingId()
        {
            WriteSessionState(MakeIntent("refresh_assets_test", PendingActionQueue.StatusQueued, PendingActionQueue.PolicyPreserve));

            PendingActionQueue.RecoverForTest();

            var intent = PendingActionQueue.GetIntent("refresh_assets_test")!;
            Assert.AreEqual(PendingActionQueue.StatusQueued, intent.status);
        }

        [Test]
        public void Recover_StartedPreserve_KeepsIntentAndPayloadForContinuation()
        {
            var intent = MakeIntent("refresh_assets_test", PendingActionQueue.StatusStarted, PendingActionQueue.PolicyPreserve);
            intent.payloadJson = "{\"compileFinished\":true}";
            WriteSessionState(intent);

            PendingActionQueue.RecoverForTest();

            var restored = PendingActionQueue.GetIntent("refresh_assets_test")!;
            Assert.AreEqual(PendingActionQueue.StatusStarted, restored.status);
            StringAssert.Contains("compileFinished", restored.payloadJson);
        }

        [Test]
        public void Recover_RegisteredStartedRerun_CompletesCancelled()
        {
            var id = TaskRegistry.Schedule("test_kind");
            WriteSessionState(MakeIntent(id, PendingActionQueue.StatusStarted, PendingActionQueue.PolicyRerun));

            PendingActionQueue.RecoverForTest();

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusCancelled, task.status);
            Assert.AreEqual("domain_reload", task.error!["type"]!.Value<string>());
        }

        [Test]
        public void Recover_RegisteredIgnore_CompletesCancelled()
        {
            var id = TaskRegistry.Schedule("test_kind");
            WriteSessionState(MakeIntent(id, PendingActionQueue.StatusStarted, PendingActionQueue.PolicyIgnore));

            PendingActionQueue.RecoverForTest();

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            Assert.AreEqual(TaskRegistry.StatusCancelled, TaskRegistry.Get(id)!.status);
        }

        [Test]
        public void Tick_RegisteredExecutorEndsEarly_CompletesFailed()
        {
            PendingActionQueue.RegisterExecutor("early_kind", _ => false);
            var id = TaskRegistry.Schedule("early_kind");
            PendingActionQueue.Enqueue(id, "early_kind", null, PendingActionQueue.PolicyAbortMarker, "early finished");
            PendingActionQueue.EditorBusyOverrideForTest = false;
            PendingActionQueue.MarkRecoveredForTest();

            PendingActionQueue.TickForTest();

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, task.status);
            Assert.AreEqual("executor_ended_early", task.error!["type"]!.Value<string>());
        }

        [Test]
        public void Tick_RegisteredExecutorMissing_CompletesFailed()
        {
            var id = TaskRegistry.Schedule("missing_executor_kind");
            PendingActionQueue.Enqueue(id, "missing_executor_kind", null, PendingActionQueue.PolicyAbortMarker, "missing finished");
            PendingActionQueue.EditorBusyOverrideForTest = false;
            PendingActionQueue.MarkRecoveredForTest();

            PendingActionQueue.TickForTest();

            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            var task = TaskRegistry.Get(id)!;
            Assert.AreEqual(TaskRegistry.StatusFailed, task.status);
            Assert.AreEqual("executor_missing", task.error!["type"]!.Value<string>());
        }

        [Test]
        public void Recover_EmptyState_NoOp()
        {
            PendingActionQueue.RecoverForTest();
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }
    }
}
#endif
