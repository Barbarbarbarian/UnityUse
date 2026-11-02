#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace UnityUse.Runtime.Tasks
{
    /// <summary>
    /// Player 截图帧末落盘看护：ScreenCapture 只提交请求，文件稍后才出现。
    /// 每帧由 UnityUseRuntimeServer.Update 驱动，成功/超时各只产生一次 Task 终态。
    /// </summary>
    internal static class RuntimeScreenshotWatcher
    {
        private sealed class Watch
        {
            public string TaskId = "";
            public string FilePath = "";
            public DateTime RequestedAtUtc;
        }

        private static readonly Dictionary<string, Watch> _byPath = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _finished = new();

        public static bool HasActivePath(string filePath) =>
            _byPath.ContainsKey(Path.GetFullPath(filePath));

        public static void Begin(string taskId, string filePath)
        {
            var key = Path.GetFullPath(filePath);
            _byPath[key] = new Watch
            {
                TaskId = taskId,
                FilePath = filePath,
                RequestedAtUtc = DateTime.UtcNow,
            };
        }

        public static void Tick()
        {
            if (_byPath.Count == 0) return;
            _finished.Clear();
            foreach (var watch in _byPath.Values)
            {
                if (TaskRegistry.Get(watch.TaskId)?.status != TaskRegistry.StatusWorking)
                {
                    _finished.Add(watch.FilePath);
                    continue;
                }

                try
                {
                    var info = new FileInfo(watch.FilePath);
                    if (info.Exists && info.Length > 0 &&
                        info.LastWriteTimeUtc >= watch.RequestedAtUtc.AddSeconds(-2))
                    {
                        TaskRegistry.Complete(
                            watch.TaskId, TaskRegistry.StatusCompleted,
                            new
                            {
                                file_path = watch.FilePath,
                                file_size_bytes = info.Length,
                                elapsed_ms = Math.Round((DateTime.UtcNow - watch.RequestedAtUtc).TotalMilliseconds, 1),
                            });
                        _finished.Add(watch.FilePath);
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    TaskRegistry.Complete(watch.TaskId, TaskRegistry.StatusFailed,
                        new { file_path = watch.FilePath }, "watch_exception", ex.Message);
                    _finished.Add(watch.FilePath);
                    continue;
                }

                if (DateTime.UtcNow - watch.RequestedAtUtc > TimeSpan.FromSeconds(10))
                {
                    TaskRegistry.Complete(watch.TaskId, TaskRegistry.StatusFailed,
                        new { file_path = watch.FilePath }, "timeout",
                        "Runtime screenshot did not produce a non-empty file within 10s.");
                    _finished.Add(watch.FilePath);
                }
            }

            foreach (var path in _finished)
                _byPath.Remove(Path.GetFullPath(path));
        }

        public static void ClearForTest() => _byPath.Clear();
    }
}
