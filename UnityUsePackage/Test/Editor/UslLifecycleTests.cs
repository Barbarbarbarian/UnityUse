#if UNITY_EDITOR
#nullable enable
using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;
using UnityUse.Usl;
using UnityUse.Usl.Editor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UIS 域重载/Play 生命周期回归（2026-10 批次）：
    /// - P1-A：PAQ 意图 keepPending 契约——旧实现无条件 return false，意图提交后一帧即被
    ///   移出恢复矩阵，脚本运行中域重载时 "usl finished" marker 永不出现
    /// - P2-A：域重载终态合成只从 idle——快脚本先完成的 completed 不可被覆写
    /// - P1-B：submitted_in_play 提交宿主标记（true 分支由活编辑器验收）
    /// - P3-C1：播放宿主清理先禁用再 Destroy（Destroy 延迟一帧，防同帧双 Tick）
    /// </summary>
    [TestFixture]
    public class UslLifecycleTests
    {
        // 镜像 UslEditorHost 私有常量（改键名时同步此处）
        private const string WasRunningKey = "UnityUse.USL.WasRunning";

        [SetUp]
        public void SetUp()
        {
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            if (UslScheduler.Instance.IsRunning)
            {
                UslScheduler.Instance.RequestAbort();
                UslScheduler.Instance.Tick();
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (UslScheduler.Instance.IsRunning)
            {
                UslScheduler.Instance.RequestAbort();
                UslScheduler.Instance.Tick();
            }
            // 闭环本次测试可能登记的 PAQ 意图与 SessionState 标记
            UslEditorHooks.ScriptFinished?.Invoke(UslScheduler.Instance.Snapshot, false);
            PendingActionQueue.ClearForTest();
            TaskRegistry.ClearForTest();
            SessionState.EraseBool(WasRunningKey);
        }

        // ── P1-A：执行器 keepPending 契约 ──

        [Test]
        public void PendingIntent_RunningScript_StaysPending()
        {
            var (timeline, _) = UslDriver.Parse("wait 50f");
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _));

            var intent = new PendingActionQueue.PendingIntent { kind = "usl", markerName = "usl finished" };
            Assert.IsTrue(UslEditorHost.ExecutePendingIntent(intent),
                "运行中 = keepPending：意图留队镜像进 SessionState，域重载后由 abort-marker 矩阵发 marker");
        }

        [Test]
        public void PendingIntent_IdleScheduler_CompletesImmediately()
        {
            var intent = new PendingActionQueue.PendingIntent { kind = "usl" };
            Assert.IsFalse(UslEditorHost.ExecutePendingIntent(intent),
                "不在跑 = 同步完成（不合成任何终态——快脚本先于分发完成的场景 marker 已由正常收尾发出）");
        }

        [Test]
        public void ScriptLifecycle_HooksDrivePaqIntent_Bookkeeping()
        {
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
            UslEditorHooks.ScriptStarted?.Invoke("lifecycle-test.usl", null);
            Assert.AreEqual(1, PendingActionQueue.PendingCount, "提交即登记意图");
            Assert.IsTrue(SessionState.GetBool(WasRunningKey, false), "域重载恢复标记置位");

            var (timeline, _) = UslDriver.Parse("wait 2f");
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _));
            var ticks = 0;
            while (UslScheduler.Instance.IsRunning && ticks++ < 500) UslScheduler.Instance.Tick();

            UslEditorHooks.ScriptFinished?.Invoke(UslScheduler.Instance.Snapshot, false);
            Assert.AreEqual(0, PendingActionQueue.PendingCount, "自然收尾 Complete 意图");
            Assert.IsFalse(SessionState.GetBool(WasRunningKey, false), "标记清除");
        }

        [Test]
        public void TrackedRun_UsesOneTaskIdAndCompletesWithSnapshot()
        {
            var (timeline, _) = UslDriver.Parse("wait 2f");
            var options = new UslRunOptions { TimeoutSec = 30, TrackTask = true };
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), options, "task-test.usl", out _));
            var taskId = UslScheduler.Instance.Snapshot.task_id;
            StringAssert.StartsWith("run_usl_", taskId);

            UslEditorHooks.ScriptStarted?.Invoke("task-test.usl", taskId);
            Assert.AreEqual(1, PendingActionQueue.PendingCount);
            var ticks = 0;
            while (UslScheduler.Instance.IsRunning && ticks++ < 500) UslScheduler.Instance.Tick();

            var task = TaskRegistry.Get(taskId)!;
            Assert.AreEqual(TaskRegistry.StatusCompleted, task.status);
            Assert.AreEqual("completed", task.result!["status"]!.Value<string>());
            Assert.AreEqual("end", task.result["finished_reason"]!.Value<string>());
            Assert.AreEqual(0, PendingActionQueue.PendingCount);
        }

        [Test]
        public void TrackedRun_DomainReload_KeepsSameIdAndCancels()
        {
            var (timeline, _) = UslDriver.Parse("wait 50f");
            var options = new UslRunOptions { TimeoutSec = 30, TrackTask = true };
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), options, "reload-task.usl", out _));
            var taskId = UslScheduler.Instance.Snapshot.task_id;
            UslEditorHooks.ScriptStarted?.Invoke("reload-task.usl", taskId);

            var mirror = SessionState.GetString(PendingActionQueue.PersistKey, "");
            PendingActionQueue.ClearMemoryForTest();
            TaskRegistry.ClearMemoryForTest();
            SessionState.SetString(PendingActionQueue.PersistKey, mirror);
            TaskRegistry.RestoreForTest();

            UslScheduler.Instance.SynthesizeDomainReloadTerminal("reload-task.usl", taskId);
            PendingActionQueue.RecoverForTest();

            var task = TaskRegistry.Get(taskId)!;
            Assert.AreEqual(TaskRegistry.StatusCancelled, task.status);
            Assert.AreEqual("domain_reload", task.error!["type"]!.Value<string>());
            Assert.AreEqual(taskId, UslScheduler.Instance.Snapshot.task_id);
        }

        [Test]
        public void DomainReloadSimulation_PendingIntent_EmitsAbortMarker()
        {
            PendingActionQueue.PendingIntent? observed = null;
            void Handler(PendingActionQueue.PendingIntent i) => observed = i;
            PendingActionQueue.OnAbortMarker += Handler;
            try
            {
                UslEditorHooks.ScriptStarted?.Invoke("lifecycle-test.usl", null);

                // 模拟重载：内存队列清空，SessionState 镜像作为唯一幸存者走恢复矩阵
                var mirror = SessionState.GetString(PendingActionQueue.PersistKey, "");
                Assert.IsNotEmpty(mirror, "意图应已镜像进 SessionState");
                PendingActionQueue.ClearForTest();
                SessionState.SetString(PendingActionQueue.PersistKey, mirror);

                PendingActionQueue.RecoverForTest();

                Assert.IsNotNull(observed, "运行中脚本的挂起意图必须触发 abort marker（run 响应承诺的轮询路径）");
                Assert.AreEqual("usl", observed!.kind);
                Assert.AreEqual("usl finished", observed.markerName);
                Assert.AreEqual(0, PendingActionQueue.PendingCount);
            }
            finally
            {
                PendingActionQueue.OnAbortMarker -= Handler;
            }
        }

        // ── P2-A：域重载终态合成只从 idle ──

        private static UslScheduler NewScheduler()
            => (UslScheduler)Activator.CreateInstance(typeof(UslScheduler), nonPublic: true)!;

        [Test]
        public void SynthesizeDomainReload_FromIdle_SynthesizesAborted()
        {
            var exec = NewScheduler();
            Assert.AreEqual("idle", exec.Snapshot.status);

            exec.SynthesizeDomainReloadTerminal("lifecycle-test.usl");

            var snap = exec.Snapshot;
            Assert.AreEqual("aborted", snap.status);
            Assert.AreEqual("domain_reload", snap.finished_reason);
            Assert.AreEqual("lifecycle-test.usl", snap.script_path);
        }

        [Test]
        public void SynthesizeDomainReload_NeverOverwritesCompletedTerminal()
        {
            var exec = NewScheduler();
            var (timeline, _) = UslDriver.Parse("wait 2f");
            Assert.IsTrue(exec.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _));
            var ticks = 0;
            while (exec.IsRunning && ticks++ < 500) exec.Tick();
            Assert.AreEqual("completed", exec.Snapshot.status);

            exec.SynthesizeDomainReloadTerminal("lifecycle-test.usl");

            Assert.AreEqual("completed", exec.Snapshot.status,
                "快脚本先于重载自然完成的终态不可被覆写（marker 与 usl_status 两通道一致）");
            Assert.AreEqual("end", exec.Snapshot.finished_reason);
        }

        // ── P1-B：提交宿主标记 ──

        [Test]
        public void SubmittedInPlay_FlaggedAtSubmitTime()
        {
            Assert.IsFalse(Application.isPlaying, "headless 前提：编辑态");
            var (timeline, _) = UslDriver.Parse("wait 2f");
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _));

            Assert.IsFalse(UslScheduler.Instance.Snapshot.submitted_in_play,
                "编辑态提交 = false（跨 Play 继续跑是设计行为，退出 Play 不终止）");
        }

        // ── 面板 Replay：待回放意图状态机 + 类型化命令管道 ──

        [Test]
        public void PendingReplayIntent_ConsumeIsOneShot()
        {
            SessionState.SetString(UslEditorHost.PendingReplayKey, "");
            Assert.IsNull(UslEditorHost.ConsumePendingReplay(), "无意图 → null");

            SessionState.SetString(UslEditorHost.PendingReplayKey, "C:/rec/demo.usl");
            Assert.AreEqual("C:/rec/demo.usl", UslEditorHost.ConsumePendingReplay(), "消费返回路径");
            Assert.IsNull(UslEditorHost.ConsumePendingReplay(), "消费即清除（一次性意图，不会重复回放）");
        }

        [Test]
        public void ReplayScript_TypedResult_CommandPlumbing()
        {
            // 双模式：headless/批处理 = 命令层整体拒绝（无 player loop）；交互编辑器 =
            // 文件不存在的拒绝（路径解析在 batchmode 检查之后）。两形态都验证类型化管道
            // 与失败形状（面板据此渲染错误）；started 路径由活编辑器验收
            var result = UslCommands.ReplayScript("whatever.usl");
            Assert.IsNotNull(result);
            Assert.IsFalse(result.success);
            Assert.IsNotNull(result.error);
            if (Application.isBatchMode)
                StringAssert.Contains("batchmode", result.error);
            else
                StringAssert.Contains("not found", result.error);
        }

        // ── P3-C1：播放宿主清理（编辑态 = DestroyImmediate 立即清，播放态 = 先禁用防同帧双 Tick） ──

        [Test]
        public void Ensure_CleansUpStaleHostsImmediatelyInEditMode()
        {
            var staleGo = new GameObject("StaleHostProbe");
            var stale = staleGo.AddComponent<UslSchedulerHost>();
            Assert.IsTrue(stale.enabled);

            UslSchedulerHost.Ensure();

            // 编辑态：Destroy 是 no-op 错误（真实 Test Runner 会按 LogError 挂测试），
            // 清理必须 DestroyImmediate 立即生效
            Assert.IsTrue(stale == null, "编辑态清理应 DestroyImmediate 立即销毁旧宿主");

            var fresh = 0;
            foreach (var h in UnityEngine.Object.FindObjectsOfType<UslSchedulerHost>(true))
                if (h != null) fresh++;
            Assert.GreaterOrEqual(fresh, 1, "清理后应创建新宿主");

            foreach (var h in UnityEngine.Object.FindObjectsOfType<UslSchedulerHost>(true))
                if (h != null) UnityEngine.Object.DestroyImmediate(h.gameObject);
        }
    }
}
#endif
