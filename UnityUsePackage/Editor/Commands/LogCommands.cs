#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
using UnityUse.Editor;
using UnityUse.Editor.Utils;

namespace UnityUse.Editor.Commands {
	/// <summary>
	/// 日志命令处理器
	/// </summary>
	[InitializeOnLoad]
	public static class LogCommands {
		// 日志缓存
		private static readonly List<LogEntry> _logHistory = new List<LogEntry>();
		private static readonly object _lock = new object();

		// 静态构造函数 - 在编辑器加载时初始化日志回调
		static LogCommands() {
			// 先从落盘文件回灌历史（域重载后内存缓冲为空，回灌保证 --since 轮询契约不断裂）
			try {
				_logHistory.AddRange(LogRingPersistence.LoadTail(1000));
			}
			catch (Exception) {
				// 回灌失败不影响启动
			}
			Application.logMessageReceived += OnLogMessageReceived;
		}

		/// <summary>
		/// 获取 Unity Console 日志
		/// </summary>
		public static GetLogsResult GetLogs(string? parametersJson) {
			var count = 50;
			var level = "all";
			string? since = null;
			string? filter = null;
			string? exclude = null;

			if (!string.IsNullOrEmpty(parametersJson)) {
				try {
					var parsed = JsonConvert.DeserializeObject<GetLogsParams>(parametersJson!);
					if (parsed != null) {
						if (parsed.count > 0) count = Math.Min(parsed.count, 500);
						if (!string.IsNullOrEmpty(parsed.level)) level = parsed.level;
						if (!string.IsNullOrEmpty(parsed.since)) since = parsed.since;
						if (!string.IsNullOrEmpty(parsed.filter)) filter = parsed.filter;
						if (!string.IsNullOrEmpty(parsed.exclude)) exclude = parsed.exclude;
					}
				}
				catch {
					// 解析参数失败，使用默认值
				}
			}

			Regex? filterRegex = null;
			if (!string.IsNullOrEmpty(filter)) {
				try {
					filterRegex = new Regex(filter, RegexOptions.IgnoreCase);
				}
				catch (ArgumentException) {
					return new GetLogsResult { success = false, error = $"Invalid regex pattern: {filter}" };
				}
			}

			// exclude：排除正则（用于过滤掉 "There are 2 audio listeners" 这类每帧重复的噪声日志）
			Regex? excludeRegex = null;
			if (!string.IsNullOrEmpty(exclude)) {
				try {
					excludeRegex = new Regex(exclude, RegexOptions.IgnoreCase);
				}
				catch (ArgumentException) {
					return new GetLogsResult { success = false, error = $"Invalid exclude regex pattern: {exclude}" };
				}
			}

			var result = new GetLogsResult { success = true };

			try {
				// 获取缓存的日志（从最新到最旧遍历，取最近 N 条匹配的日志）
				lock (_lock) {
					var logs = new List<LogEntry>();

					for (var i = _logHistory.Count - 1; i >= 0; i--) {
						var entry = _logHistory[i];

						// 过滤级别
						if (level != "all" && !entry.level.Equals(level, StringComparison.OrdinalIgnoreCase)) {
							continue;
						}

						// 过滤时间
						if (!string.IsNullOrEmpty(since)) {
							if (DateTime.TryParse(since, out var sinceTime)) {
								if (DateTime.TryParse(entry.timestamp, out var entryTime)) {
									if (entryTime < sinceTime) {
										continue;
									}
								}
							}
						}

						// 按 regex 过滤消息
						if (filterRegex != null && !filterRegex.IsMatch(entry.message ?? "")) {
							continue;
						}

						// 按 exclude regex 排除消息（去噪：每帧重复的 audio listener / event system 警告）
						if (excludeRegex != null && excludeRegex.IsMatch(entry.message ?? "")) {
							continue;
						}

						logs.Add(entry);

						if (logs.Count >= count) break;
					}

					// 恢复为时间升序（最旧到最新）
					logs.Reverse();

					result.logs = logs;
					result.count = logs.Count;
				}
			}
			catch (Exception ex) {
				result.success = false;
				result.error = ex.Message;
			}

			return result;
		}

		/// <summary>
		/// 清空日志缓存
		/// </summary>
		public static void ClearLogs() {
			lock (_lock) {
				_logHistory.Clear();
			}
			LogRingPersistence.Clear();
		}

		/// <summary>
		/// 日志回调
		/// </summary>
		private static void OnLogMessageReceived(string condition, string stackTrace, LogType type) {
			lock (_lock) {
				var entry = new LogEntry {
					timestamp = DateTime.Now.ToString("o"),
					level = type.ToString(),
					message = condition
				};

				// Error 和 Exception 级别加入 StackTrace
				if (type == LogType.Error || type == LogType.Exception) {
					entry.stack_trace = stackTrace;
				}

				_logHistory.Add(entry);

				// 限制缓存大小
				while (_logHistory.Count > 1000) {
					_logHistory.RemoveAt(0);
				}

				// 落盘（防抖批量写入，域重载后可回灌）
				LogRingPersistence.Append(entry);
			}
		}

		#region Models

		[Serializable]
		public class GetLogsParams {
			public int count = 50;
			public string level = "all";
			public string? filter;
			public string? since;
			public string? exclude;
		}

		[Serializable]
		public class GetLogsResult {
			public bool success;
			public List<LogEntry> logs = new();
			public int count;
			public string? error;
		}

		[Serializable]
		public class LogEntry {
			public string timestamp = null!;
			public string level = null!;
			public string message = null!;
			public string? stack_trace;
		}

		#endregion
	}
}
