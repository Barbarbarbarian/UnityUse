#nullable enable
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Test.Runtime
{
    [TestFixture]
    public class RuntimeScreenshotWatcherTests
    {
        [SetUp]
        public void SetUp()
        {
            TaskRegistry.ClearForTest();
            RuntimeScreenshotWatcher.ClearForTest();
        }

        [TearDown]
        public void TearDown() => SetUp();

        [Test]
        public void FreshFile_CompletesTaskOnce()
        {
            var path = Path.Combine(Path.GetTempPath(), "unityuse_runtime_watch_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                TaskRegistry.Start(taskId);
                RuntimeScreenshotWatcher.Begin(taskId, path);
                Assert.IsTrue(RuntimeScreenshotWatcher.HasActivePath(path));

                File.WriteAllText(path, "png");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));
                RuntimeScreenshotWatcher.Tick();

                var task = TaskRegistry.Get(taskId)!;
                Assert.AreEqual(TaskRegistry.StatusCompleted, task.status);
                Assert.AreEqual(path, task.result!["file_path"]!.Value<string>());
                Assert.IsFalse(RuntimeScreenshotWatcher.HasActivePath(path));

                RuntimeScreenshotWatcher.Tick();
                Assert.AreEqual(task.completed_at, TaskRegistry.Get(taskId)!.completed_at);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void TerminalTask_RemovesWatchWithoutCompletingAgain()
        {
            var path = Path.Combine(Path.GetTempPath(), "unityuse_runtime_watch_done_" + Guid.NewGuid().ToString("N") + ".png");
            var taskId = TaskRegistry.Schedule("capture_screenshot");
            TaskRegistry.Start(taskId);
            RuntimeScreenshotWatcher.Begin(taskId, path);
            TaskRegistry.Complete(taskId, TaskRegistry.StatusCancelled, null, "test", "cancelled");

            RuntimeScreenshotWatcher.Tick();

            Assert.IsFalse(RuntimeScreenshotWatcher.HasActivePath(path));
            Assert.AreEqual(TaskRegistry.StatusCancelled, TaskRegistry.Get(taskId)!.status);
        }
    }
}
