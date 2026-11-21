#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Commands;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// Editor 日志环落盘：把 LogCommands 捕获的日志条目以 JSONL 追加到
    /// &lt;项目根&gt;/.unityuse/logs/editor_ring.jsonl，域重载（黑障）后从文件回灌，
    /// 保证 get_logs --since 的轮询契约跨重载不断裂。
    ///
    /// 写入策略：防抖（50 条或 5 秒，EditorApplication.update 驱动）；
    /// beforeAssemblyReload / quitting 时强制 flush（黑障边缘不丢）。
    /// 文件超 8000 行时轮转保留末尾 4000 行（与内存环 4000 条对齐——2026-11-01 修复：
    /// 旧封顶 2000→1000 是环升级 4000 时漏改的，跨重载回灌只恢复了宣称窗口的 25-50%）。
    /// 所有 IO 异常静默吞掉——日志落盘绝不允许影响日志主链路。
    /// </summary>
    [InitializeOnLoad]
    internal static class LogRingPersistence
    {
        private const string LogSubDir = ".unityuse/logs";
        private const string FileName = "editor_ring.jsonl";
        internal const int RotateKeepLines = 4000;
        internal const int RotateTriggerLines = 8000;
        private const int FlushEveryEntries = 50;
        private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);

        private static readonly List<LogCommands.LogEntry> _writeQueue = new();
        private static readonly object _lock = new();
        private static DateTime _lastFlush = DateTime.MinValue;

        /// <summary>测试用：覆盖输出目录（默认项目根）。</summary>
        public static string? DirectoryOverride;

        static LogRingPersistence()
        {
            // 子进程守卫:import worker 的日志会经共享落盘文件回灌主编辑器的 get_logs 缓冲,
            // 并发写同一文件还会让一方 IOException 静默丢批
            if (SessionInfo.IsSubprocess()) return;

            EditorApplication.update += TickFlush;
            AssemblyReloadEvents.beforeAssemblyReload += Flush;
            EditorApplication.quitting += Flush;
        }

        private static string GetFilePath()
        {
            var root = DirectoryOverride ?? Directory.GetParent(Application.dataPath)!.FullName;
            return Path.Combine(root, LogSubDir, FileName);
        }

        /// <summary>排队一条日志写入（防抖，不立即落盘）。</summary>
        public static void Append(LogCommands.LogEntry entry)
        {
            lock (_lock)
            {
                _writeQueue.Add(entry);
            }
        }

        /// <summary>读取文件末尾最多 max 条（用于启动时回灌）。文件不存在返回空列表。</summary>
        public static List<LogCommands.LogEntry> LoadTail(int max)
        {
            var result = new List<LogCommands.LogEntry>();
            try
            {
                var path = GetFilePath();
                if (!File.Exists(path)) return result;

                var lines = File.ReadAllLines(path);
                var start = Math.Max(0, lines.Length - max);
                for (var i = start; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    var entry = JsonConvert.DeserializeObject<LogCommands.LogEntry>(lines[i]);
                    if (entry != null) result.Add(entry);
                }
            }
            catch (Exception)
            {
                // 文件损坏/IO 失败：当作无历史，不影响启动
            }
            return result;
        }

        /// <summary>立即把待写队列落盘（追加模式）。</summary>
        public static void Flush()
        {
            List<LogCommands.LogEntry> batch;
            lock (_lock)
            {
                if (_writeQueue.Count == 0) return;
                batch = new List<LogCommands.LogEntry>(_writeQueue);
                _writeQueue.Clear();
                _lastFlush = DateTime.Now;
            }

            try
            {
                var path = GetFilePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                using (var writer = File.AppendText(path))
                {
                    foreach (var entry in batch)
                    {
                        writer.WriteLine(JsonConvert.SerializeObject(entry));
                    }
                }

                RotateIfNeeded(path);
            }
            catch (Exception)
            {
                // 落盘失败：静默，丢弃本批次
            }
        }

        /// <summary>清空落盘文件（ClearLogs 时同步）。</summary>
        public static void Clear()
        {
            lock (_lock)
            {
                _writeQueue.Clear();
            }
            try
            {
                var path = GetFilePath();
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // 静默
            }
        }

        private static void TickFlush()
        {
            lock (_lock)
            {
                if (_writeQueue.Count == 0) return;
                if (_writeQueue.Count < FlushEveryEntries &&
                    DateTime.Now - _lastFlush < FlushInterval) return;
            }
            Flush();
        }

        /// <summary>文件超 RotateTriggerLines 行时保留末尾 RotateKeepLines 行重写。</summary>
        private static void RotateIfNeeded(string path)
        {
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length <= RotateTriggerLines) return;

                var keep = new string[RotateKeepLines];
                Array.Copy(lines, lines.Length - RotateKeepLines, keep, 0, RotateKeepLines);
                File.WriteAllLines(path, keep);
            }
            catch (Exception)
            {
                // 轮转失败不致命（下次再试）
            }
        }
    }
}
