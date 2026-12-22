#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Newtonsoft.Json.Linq;
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// game 视图捕获的新帧保证（2026-10-08 失焦/暂停陈旧帧修复）：
    /// 看护执行器直接同步驱动，覆盖 完成分支（文件落盘 → 帧元数据 + marker）、
    /// 超时分支（诊断报错 + 失败 marker）、未落盘分支（保持挂起不误报）。
    /// 端到端（真实帧泵/暂停兜底）由 BioMed 活编辑器实测覆盖——同步测试运行器里
    /// editor update 不泵动，无法驱动跨帧状态机。
    /// </summary>
    [TestFixture]
    public class ScreenshotGameViewFrameTests
    {
        private readonly List<(string condition, LogType type)> _logs = new();
        private long _frame;

        [SetUp]
        public void SetUp()
        {
            _logs.Clear();
            TaskRegistry.ClearForTest();
            ScreenshotCommands.ClearGameViewWatchesForTest();
            _frame = 1_000_000;
            ScreenshotCommands.FrameCountOverrideForTest = () => _frame;
            ScreenshotCommands.OffscreenCaptureOverrideForTest = null;
            Application.logMessageReceived += Capture;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Capture;
            // 同步测试不泵 update——挂着的看护会在交互 runner 泵动后误报超时，必须拆除
            ScreenshotCommands.ClearGameViewWatchesForTest();
            ScreenshotCommands.FrameCountOverrideForTest = null;
            ScreenshotCommands.OffscreenCaptureOverrideForTest = null;
            TaskRegistry.ClearForTest();
        }

        private void Capture(string condition, string stackTrace, LogType type) => _logs.Add((condition, type));

        private static string TempCapturePath(string name)
            => Path.Combine(Path.GetTempPath(), name);

        private static string SerializePayload(ScreenshotCommands.GameViewCapturePayload payload)
            => JsonUtility.ToJson(payload);

        private static PendingActionQueue.PendingIntent MakeIntent(ScreenshotCommands.GameViewCapturePayload payload)
            => new PendingActionQueue.PendingIntent
            {
                id = "test-" + Guid.NewGuid().ToString("N"),
                kind = "screenshot_gameview",
                payloadJson = SerializePayload(payload),
            };

        private static PendingActionQueue.PendingIntent MakeRegisteredIntent(
            string taskId, ScreenshotCommands.GameViewCapturePayload payload)
        {
            PendingActionQueue.Enqueue(taskId, "screenshot_gameview", SerializePayload(payload),
                PendingActionQueue.PolicyAbortMarker, "screenshot_gameview finished");
            var intent = PendingActionQueue.GetIntent(taskId)!;
            intent.status = PendingActionQueue.StatusStarted;
            PendingActionQueue.UpdatePayload(taskId, intent.payloadJson!);
            return intent;
        }

        /// <summary>LogAssert.Expect 消化故意触发的 LogError；反射直跑 runner 无日志作用域时跳过注册。</summary>
        private static void ExpectErrorLog()
        {
            try
            {
                LogAssert.Expect(LogType.Error, new Regex(@"screenshot_gameview TIMEOUT"));
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }

        private static void DriveOnce(PendingActionQueue.PendingIntent intent)
        {
            ScreenshotCommands.ExecuteGameViewScreenshot(intent);
            ScreenshotCommands.ClearGameViewWatchesForTest();
        }

        [Test]
        public void FrameCounter_NonDecreasing_EditMode()
        {
            // Time.frameCount 在编辑模式不推进；staleness 元数据用 renderedFrameCount，
            // 至少必须单调不回退（编辑模式两次调用间无渲染也允许相等）
            ScreenshotCommands.FrameCountOverrideForTest = null;
            var a = ScreenshotCommands.MonotonicFrameCount();
            var b = ScreenshotCommands.MonotonicFrameCount();
            Assert.GreaterOrEqual(b, a, "帧计数必须单调不回退");
        }

        [Test]
        public void OverlayCleanup_WaitsForCaptureTerminalThenTwoUpdates()
        {
            var overlay = new GameObject("UnityUse_OverlayCleanup_Test");
            try
            {
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                TaskRegistry.Start(taskId);
                var cleanup = ScreenshotCommands.ScheduleOverlayCleanup(overlay, null, taskId);
                Assert.AreEqual(1, ScreenshotCommands.PendingOverlayCleanupCount);

                cleanup();
                Assert.IsTrue(overlay != null, "捕获仍进行中时必须保留 overlay，等待普通帧或离屏兜底");
                Assert.AreEqual(1, ScreenshotCommands.PendingOverlayCleanupCount);

                TaskRegistry.Complete(taskId, TaskRegistry.StatusCompleted);
                cleanup();
                Assert.IsTrue(overlay != null, "捕获终态后的第一轮 update 必须保留 overlay");
                Assert.AreEqual(1, ScreenshotCommands.PendingOverlayCleanupCount);

                cleanup();
                Assert.IsTrue(overlay == null, "捕获终态后的第二轮 update 必须销毁 overlay");
                Assert.AreEqual(0, ScreenshotCommands.PendingOverlayCleanupCount, "完成后必须移除静态记录并退订");

                cleanup();
                Assert.AreEqual(0, ScreenshotCommands.PendingOverlayCleanupCount, "重复进入已完成回调不得产生副作用");
            }
            finally
            {
                if (overlay != null) UnityEngine.Object.DestroyImmediate(overlay);
            }
        }

        [Test]
        public void OverlayCleanup_MultipleCapturesHaveIndependentLifetimes()
        {
            var first = new GameObject("UnityUse_OverlayCleanup_First");
            var second = new GameObject("UnityUse_OverlayCleanup_Second");
            try
            {
                var firstTask = TaskRegistry.Schedule("capture_screenshot");
                var secondTask = TaskRegistry.Schedule("capture_screenshot");
                TaskRegistry.Start(firstTask);
                TaskRegistry.Start(secondTask);
                var firstCleanup = ScreenshotCommands.ScheduleOverlayCleanup(first, null, firstTask);
                var secondCleanup = ScreenshotCommands.ScheduleOverlayCleanup(second, null, secondTask);
                Assert.AreEqual(2, ScreenshotCommands.PendingOverlayCleanupCount);

                firstCleanup();
                secondCleanup();
                Assert.IsTrue(first != null && second != null);

                TaskRegistry.Complete(firstTask, TaskRegistry.StatusCompleted);
                firstCleanup();
                secondCleanup();
                Assert.IsTrue(first != null, "第一个 Task 终态后仍需等两个 update");
                Assert.IsTrue(second != null, "第二个 Task 仍进行中，不得开始拆除倒计时");

                firstCleanup();
                Assert.IsTrue(first == null);
                Assert.IsTrue(second != null);
                Assert.AreEqual(1, ScreenshotCommands.PendingOverlayCleanupCount);

                TaskRegistry.Complete(secondTask, TaskRegistry.StatusCompleted);
                secondCleanup();
                Assert.IsTrue(second != null);
                secondCleanup();
                Assert.IsTrue(second == null);
                Assert.AreEqual(0, ScreenshotCommands.PendingOverlayCleanupCount);
            }
            finally
            {
                if (first != null) UnityEngine.Object.DestroyImmediate(first);
                if (second != null) UnityEngine.Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void Payload_RoundTrip()
        {
            var payload = new ScreenshotCommands.GameViewCapturePayload
            {
                file_path = "Temp/x.png",
                requested_at_ticks = DateTime.UtcNow.Ticks,
                frame_before = 12345,
                paused_at_request = true,
                unpause_applied = true,
                fallback_applied = true,
                fallback_succeeded = true,
                stale_frame_rejected = true,
                stale_file_write_ticks = 456,
            };
            var intent = MakeIntent(payload);
            var back = JsonUtility.FromJson<ScreenshotCommands.GameViewCapturePayload>(intent.payloadJson!);

            Assert.IsNotNull(back);
            Assert.AreEqual(payload.file_path, back!.file_path);
            Assert.AreEqual(payload.requested_at_ticks, back.requested_at_ticks);
            Assert.AreEqual(payload.frame_before, back.frame_before);
            Assert.IsTrue(back.paused_at_request);
            Assert.IsTrue(back.unpause_applied);
            Assert.IsTrue(back.fallback_applied);
            Assert.IsTrue(back.fallback_succeeded);
            Assert.IsTrue(back.stale_frame_rejected);
            Assert.AreEqual(456, back.stale_file_write_ticks);
        }

        [Test]
        public void CaptureFileLanded_RequiresFreshWrite()
        {
            var path = TempCapturePath("unityuse_capture_landed_test.png");
            try
            {
                var requestedAt = DateTime.UtcNow;

                // 旧文件（写入时间早于请求）不算落盘——防残留伪造完成信号
                File.WriteAllText(path, "stale");
                File.SetLastWriteTimeUtc(path, requestedAt.AddHours(-1));
                Assert.IsFalse(ScreenshotCommands.CaptureFileLanded(path, requestedAt), "残留旧文件不得判为已落盘");

                // 新写入（晚于请求）才算
                File.SetLastWriteTimeUtc(path, requestedAt.AddSeconds(5));
                Assert.IsTrue(ScreenshotCommands.CaptureFileLanded(path, requestedAt));

                Assert.IsFalse(ScreenshotCommands.CaptureFileLanded(path + ".missing", requestedAt), "不存在的文件未落盘");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_FileLanded_CompletesWithFrameMetadata()
        {
            var path = TempCapturePath("unityuse_capture_done_test.png");
            try
            {
                File.WriteAllText(path, "png");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));

                var intent = MakeIntent(new ScreenshotCommands.GameViewCapturePayload
                {
                    file_path = path,
                    requested_at_ticks = DateTime.UtcNow.AddSeconds(-1).Ticks,
                    frame_before = 100,
                });

                var staysPending = ScreenshotCommands.ExecuteGameViewScreenshot(intent);

                Assert.IsTrue(staysPending, "完成分支返回 true（Complete 已由执行器自行调用）");
                var logText = string.Join("\n", _logs.Select(l => l.condition));
                StringAssert.Contains("[UnityUse] capture frame=", logText, "必须输出帧元数据行");
                StringAssert.Contains("paused=", logText);
                StringAssert.Contains(path, logText);
                StringAssert.Contains("screenshot_gameview finished: success=true", logText, "完成 marker");
                StringAssert.Contains("frame_after=", logText, "完成 marker 带帧元数据");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_RegisteredTask_CompletesWithFileResult()
        {
            var path = TempCapturePath("unityuse_capture_task_test.png");
            try
            {
                File.WriteAllText(path, "png");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                var intent = new PendingActionQueue.PendingIntent
                {
                    id = taskId,
                    kind = "screenshot_gameview",
                    payloadJson = SerializePayload(new ScreenshotCommands.GameViewCapturePayload
                    {
                        file_path = path,
                        requested_at_ticks = DateTime.UtcNow.AddSeconds(-1).Ticks,
                        frame_before = 10,
                    }),
                };

                ScreenshotCommands.ExecuteGameViewScreenshot(intent);

                var task = TaskRegistry.Get(taskId)!;
                Assert.AreEqual(TaskRegistry.StatusCompleted, task.status);
                Assert.AreEqual(path, task.result!["file_path"]!.Value<string>());
                StringAssert.Contains($"task_id={taskId}",
                    string.Join("\n", _logs.Select(l => l.condition)));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_CachedFrame_UsesSuccessfulOffscreenFallback()
        {
            var path = TempCapturePath("unityuse_capture_cached_fallback_test.png");
            try
            {
                _frame = 7;
                File.WriteAllText(path, "cached");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                var intent = MakeRegisteredIntent(taskId, new ScreenshotCommands.GameViewCapturePayload
                {
                    file_path = path,
                    requested_at_ticks = DateTime.UtcNow.AddMilliseconds(-100).Ticks,
                    frame_before = _frame,
                });
                var fallbackCalls = 0;
                ScreenshotCommands.OffscreenCaptureOverrideForTest = (string p, out string ui, out string sizeSource, out int capW, out int capH) =>
                {
                    sizeSource = "camera";
                    capW = 64;
                    capH = 32;
                    fallbackCalls++;
                    File.WriteAllText(p, "fresh-offscreen");
                    ui = "composited";
                    return null;
                };

                DriveOnce(intent);
                Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(taskId)!.status,
                    "兜底成功后的下一 tick 才完成");
                Assert.AreEqual(1, fallbackCalls, "发现缓存帧应立即触发一次离屏兜底");

                DriveOnce(intent);
                var task = TaskRegistry.Get(taskId)!;
                Assert.AreEqual(TaskRegistry.StatusCompleted, task.status);
                Assert.AreEqual("manual_rt", task.result!["backend"]!.Value<string>());
                Assert.AreEqual("composited", task.result["ui"]!.Value<string>());
                Assert.AreEqual(1, fallbackCalls);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_CachedFrameAndFallbackFailure_FailsInsteadOfSucceedingWithOldFile()
        {
            var path = TempCapturePath("unityuse_capture_cached_failure_test.png");
            try
            {
                _frame = 42;
                File.WriteAllText(path, "cached");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                var intent = MakeRegisteredIntent(taskId, new ScreenshotCommands.GameViewCapturePayload
                {
                    file_path = path,
                    requested_at_ticks = DateTime.UtcNow.AddSeconds(-6).Ticks,
                    frame_before = _frame,
                });
                var fallbackCalls = 0;
                ScreenshotCommands.OffscreenCaptureOverrideForTest = (string p, out string ui, out string sizeSource, out int capW, out int capH) =>
                {
                    sizeSource = "camera";
                    capW = 64;
                    capH = 32;
                    fallbackCalls++;
                    ui = "none";
                    return "forced fallback failure";
                };

                ExpectErrorLog();
                DriveOnce(intent);

                var task = TaskRegistry.Get(taskId)!;
                Assert.AreEqual(TaskRegistry.StatusFailed, task.status);
                Assert.AreEqual("timeout", task.error!["type"]!.Value<string>());
                Assert.AreEqual(1, fallbackCalls);
                StringAssert.DoesNotContain("screenshot_gameview finished: success=true",
                    string.Join("\n", _logs.Select(l => l.condition)), "旧文件不得换成 manual_rt 标签后报成功");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_MainFrameRecoveryAfterStaleRejection_RequiresFileOverwrite()
        {
            var path = TempCapturePath("unityuse_capture_main_recovery_test.png");
            try
            {
                _frame = 7;
                File.WriteAllText(path, "cached");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                var intent = MakeRegisteredIntent(taskId, new ScreenshotCommands.GameViewCapturePayload
                {
                    file_path = path,
                    requested_at_ticks = DateTime.UtcNow.AddMilliseconds(-100).Ticks,
                    frame_before = _frame,
                });
                var fallbackCalls = 0;
                ScreenshotCommands.OffscreenCaptureOverrideForTest = (string p, out string ui, out string sizeSource, out int capW, out int capH) =>
                {
                    sizeSource = "camera";
                    capW = 64;
                    capH = 32;
                    fallbackCalls++;
                    ui = "none";
                    return "forced fallback failure";
                };

                DriveOnce(intent);
                Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(taskId)!.status);

                _frame++;
                DriveOnce(intent);
                Assert.AreEqual(TaskRegistry.StatusWorking, TaskRegistry.Get(taskId)!.status,
                    "帧号前进但旧文件未覆写，仍不得把缓存帧当成新帧");

                File.WriteAllText(path, "fresh-main-frame");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
                DriveOnce(intent);

                var task = TaskRegistry.Get(taskId)!;
                Assert.AreEqual(TaskRegistry.StatusCompleted, task.status);
                Assert.AreEqual("screencapture", task.result!["backend"]!.Value<string>());
                Assert.AreEqual(1, fallbackCalls, "主路径恢复后不得重复调用兜底");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Executor_Timeout_ReportsDiagnosticsAndFailureMarker()
        {
            var path = TempCapturePath("unityuse_capture_timeout_test.png"); // 故意不创建文件
            var intent = MakeIntent(new ScreenshotCommands.GameViewCapturePayload
            {
                file_path = path,
                requested_at_ticks = DateTime.UtcNow.AddSeconds(-6).Ticks, // 已超过 5s 总超时
                frame_before = 42,
                fallback_applied = true, // 离屏兜底视为已触发——本测试只看超时分支（否则 2.5s 兜底会先写文件）
            });

            ExpectErrorLog();
            var staysPending = ScreenshotCommands.ExecuteGameViewScreenshot(intent);

            Assert.IsTrue(staysPending);
            // 只认自己的诊断行——batchmode 下窗口相关操作可能产生无关的 Unity 内部错误日志
            var errors = _logs.Where(l => l.type == LogType.Error && l.condition.Contains("screenshot_gameview TIMEOUT"))
                .Select(l => l.condition).ToList();
            Assert.AreEqual(1, errors.Count, "超时应报一条诊断错误");
            StringAssert.Contains("TIMEOUT", errors[0]);
            StringAssert.Contains("isPaused=", errors[0], "诊断须含暂停状态");
            StringAssert.Contains("editorFocused=", errors[0], "诊断须含焦点状态");
            StringAssert.Contains("runInBackground=", errors[0], "诊断须含后台运行状态");
            StringAssert.Contains("fallbackApplied=true", errors[0], "诊断须披露离屏兜底是否已触发");
            StringAssert.Contains(path, errors[0]);

            var logText = string.Join("\n", _logs.Select(l => l.condition));
            StringAssert.Contains("screenshot_gameview finished: success=false error=timeout", logText,
                "超时也必须有终态 marker（轮询方拿到明确失败而非无限等待）");
        }

        [Test]
        public void Executor_NoFileYetWithinTimeout_StaysPendingSilently()
        {
            var path = TempCapturePath("unityuse_capture_pending_test.png"); // 不创建文件
            var intent = MakeIntent(new ScreenshotCommands.GameViewCapturePayload
            {
                file_path = path,
                requested_at_ticks = DateTime.UtcNow.AddMilliseconds(-100).Ticks, // 刚请求，远未超时
                frame_before = 7,
            });

            var staysPending = ScreenshotCommands.ExecuteGameViewScreenshot(intent);

            Assert.IsTrue(staysPending, "未落盘且未超时应保持挂起（继续泵动等待）");
            Assert.AreEqual(0, _logs.Count(l => l.type == LogType.Error), "等待期不得报错");
            StringAssert.DoesNotContain("screenshot_gameview finished", string.Join("\n", _logs.Select(l => l.condition)),
                "等待期不得发终态 marker");
        }

        [Test]
        public void ManualOffscreenCapture_WritesFileOrReportsReason()
        {
            // 跨环境约定：有图形（交互 runner / -WithGraphics 无头）时必须落盘成有效 PNG；
            // -nographics 无头下 GetTemporary 不可用，须返回失败原因且不写半截文件。
            // 真实像素内容（后台/前焦/URP 合成正确性）由活编辑器狗食覆盖。
            var path = TempCapturePath("unityuse_capture_manual_rt_test.png");
            try
            {
                var error = ScreenshotCommands.TryManualOffscreenCapture(path, out var uiDisclosure,
                    out var sizeSource, out var capW, out var capH);

                if (error == null)
                {
                    Assert.IsTrue(File.Exists(path), "成功路径必须落盘");
                    var bytes = File.ReadAllBytes(path);
                    Assert.Greater(bytes.Length, 8, "PNG 不能是空文件");
                    Assert.AreEqual(0x89, bytes[0], "PNG 魔数");
                    Assert.AreEqual('P', (char)bytes[1], "PNG 魔数");
                    Assert.IsNotEmpty(uiDisclosure, "UI 披露必须非空（composited/none/partial 三态）");
                    // NU-141：尺寸披露必须有来源且为正——相机可用时 camera（真实 Game 视图同源），
                    // 无相机回退 screen（Game 标签页不可见时 Screen.* 是默认 640×480，但披露了来源）
                    Assert.IsTrue(sizeSource == "camera" || sizeSource == "screen", $"size_source={sizeSource}");
                    Assert.Greater(capW, 0, "成功路径必须报告实际宽度");
                    Assert.Greater(capH, 0, "成功路径必须报告实际高度");
                }
                else
                {
                    Assert.IsNotEmpty(error, "失败原因不能为空串");
                    Assert.IsFalse(File.Exists(path), "失败路径不得写半截文件");
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        #region PostProcessingDisclosure（NU-146：Edit 模式 Game 截图不含 URP 后处理的回执披露）

        [Test]
        public void PostProcessingDisclosure_EditModeScreencapture_FalseWithPlayModeGuidance()
        {
            var (included, note) = ScreenshotCommands.PostProcessingDisclosure("screencapture", false, null);
            Assert.IsFalse(included);
            StringAssert.Contains("Play mode", note);
            StringAssert.Contains("post-processing", note);
        }

        [Test]
        public void PostProcessingDisclosure_PlayModeScreencapture_True()
        {
            var (included, note) = ScreenshotCommands.PostProcessingDisclosure("screencapture", true, null);
            Assert.IsTrue(included);
            Assert.AreEqual("", note);
        }

        [Test]
        public void PostProcessingDisclosure_ManualRt_ReflectsCameraFlag()
        {
            var (on, noteOn) = ScreenshotCommands.PostProcessingDisclosure("manual_rt", false, true);
            Assert.IsTrue(on);
            Assert.AreEqual("", noteOn);

            var (off, noteOff) = ScreenshotCommands.PostProcessingDisclosure("manual_rt", false, false);
            Assert.IsFalse(off);
            StringAssert.Contains("renderPostProcessing", noteOff);

            var (unknown, noteUnknown) = ScreenshotCommands.PostProcessingDisclosure("manual_rt", false, null);
            Assert.IsNull(unknown);
            StringAssert.Contains("unknown", noteUnknown);
        }

        #endregion
    }
}
