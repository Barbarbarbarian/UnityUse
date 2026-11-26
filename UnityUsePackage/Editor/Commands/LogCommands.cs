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
	internal static class LogCommands {
		// 日志缓存
		private static readonly List<LogEntry> _logHistory = new List<LogEntry>();
		private static readonly object _lock = new object();

		// 静态构造函数 - 在编辑器加载时初始化日志回调
		static LogCommands() {
			// 注意:子进程(import worker)不守卫这里——订阅只写内存缓冲(随进程死亡,无害),
			// 有害的是落盘,那道守卫在 LogRingPersistence(阻止 worker 日志写进共享文件)。
				// 先从落盘文件回灌历史（域重载后内存缓冲为空，回灌保证 --since 轮询契约不断裂）
				try {
					_logHistory.AddRange(LogRingPersistence.LoadTail(4000));
			}
			catch (Exception ex) {
				// 回灌失败不影响启动，但 --since 轮询契约依赖这条连续性——不能全静默：
				// 同文件 GetLogs 对 since 解析失败显式报错是同一纪律（静默跳过会让轮询方
				// 拿上一轮 marker 当本轮结果）。留一条警告，agent 才能解释为何要重读完整日志。
				Debug.LogWarning($"[UnityUse] log tail backfill failed, get_logs --since continuity may break across domain reloads: {ex.Message}");
			}
			Application.logMessageReceived += OnLogMessageReceived;
		}

		/// <summary>
		/// 获取 Unity Console 日志
		/// </summary>
		public static GetLogsResult GetLogs(string? parametersJson) {
			var count = 50;
			var requestedCount = 50;
			var level = "all";
			string? since = null;
			string? filter = null;
			string? exclude = null;

			if (!string.IsNullOrEmpty(parametersJson)) {
				try {
					var parsed = JsonConvert.DeserializeObject<GetLogsParams>(parametersJson!);
					if (parsed != null) {
						if (parsed.count > 0) {
							requestedCount = parsed.count;
							// 钳制上限 500：requested_count 回显原始请求，让调用方能看出返回被削减
							count = Math.Min(parsed.count, 500);
						}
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

			// since：ISO 8601 时间戳。解析失败按协议错误返回——静默跳过时间过滤会让
			// stub+marker 轮询方(run_tests/scan_test)拿到上一轮的同名 marker 当本轮结果
			DateTime sinceTime = DateTime.MinValue;
			var filterByTime = !string.IsNullOrEmpty(since);
			if (filterByTime && !DateTime.TryParse(since, out sinceTime)) {
				return new GetLogsResult { success = false, error = $"Invalid since timestamp: '{since}' (expected ISO 8601, e.g. 2026-01-01T12:00:00.1234567+08:00)" };
			}

			var result = new GetLogsResult { success = true };

			try {
				// 获取缓存的日志（从最新到最旧遍历）。匹配计数扫满整个缓冲区：
				// total_matches 让"返回 N 条"和"缓冲区里共有 M 条匹配"可区分（截断可见），
				// 缓冲区上限 1000 条，多扫一遍的代价可忽略
				lock (_lock) {
					var logs = new List<LogEntry>();
					var totalMatches = 0;

					for (var i = _logHistory.Count - 1; i >= 0; i--) {
						var entry = _logHistory[i];

						// 过滤级别
						if (level != "all" && !entry.level.Equals(level, StringComparison.OrdinalIgnoreCase)) {
							continue;
						}

						// 过滤时间：只保留 since 之后；时间戳无法解析的条目按"早于 since"处理
						// （宁缺勿旧——旧条目混入会破坏轮询切分契约）
						if (filterByTime && (!DateTime.TryParse(entry.timestamp, out var entryTime) || entryTime < sinceTime)) {
							continue;
						}

						// 按 regex 过滤消息
						if (filterRegex != null && !filterRegex.IsMatch(entry.message ?? "")) {
							continue;
						}

						// 按 exclude regex 排除消息（去噪：每帧重复的 audio listener / event system 警告）
						if (excludeRegex != null && excludeRegex.IsMatch(entry.message ?? "")) {
							continue;
						}

						totalMatches++;
						if (logs.Count < count) logs.Add(entry);
					}

					// 输出保持遍历序：最新在前（2026-10-29 翻转，评测后拍板）——越新越有价值，
					// 且消费端截断（agent 上下文/终端回滚）砍的是尾部，旧正序把最新条目置于最危险的位置。
					// 需要正序的消费者：每条带时间戳可自排，--json 下 jq '.result.logs |= reverse' 一行复原

					result.logs = logs;
					result.count = logs.Count;
					result.requested_count = requestedCount;
					result.total_matches = totalMatches;
					result.truncated = totalMatches > logs.Count;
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
		/// 缓冲区快照（lock 内复制）。供 profiler 帧级 join（frame_logs）用，不改 GetLogs 语义。
		/// </summary>
		public static List<LogEntry> SnapshotEntries() {
			lock (_lock) {
				return new List<LogEntry>(_logHistory);
			}
		}

		/// <summary>
		/// 日志回调
		/// </summary>
		private static void OnLogMessageReceived(string condition, string stackTrace, LogType type) {
			// 注 Profiler 帧号（录制中才有值；与 profile_analyze 的 frame_index 同域，用于帧级 join）。
			// 放 lock 外：ProfilerDriver 读取不触碰日志状态，避免无谓持锁
			int? frame = null;
			if (UnityUse.Editor.Utils.ProfilerDriverAdapter.TryGetCurrentFrameIndex(out var f)) {
				frame = f;
			}

			lock (_lock) {
				var entry = new LogEntry {
					timestamp = DateTime.Now.ToString("o"),
					level = type.ToString(),
					message = condition,
					frame = frame
				};

				// Error 和 Exception 级别加入 StackTrace
				if (type == LogType.Error || type == LogType.Exception) {
					entry.stack_trace = stackTrace;
				}

				_logHistory.Add(entry);

				// 限制缓存大小（1000→4000，2026-10-29 评测：run_tests 的框架输出能单轮刷爆
				// 1000 条环，诊断日志晚一步就被挤出）
				while (_logHistory.Count > 4000) {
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
			/// <summary>调用方请求的条数（钳制前；单次上限 500，超出部分静默削减——此字段让削减可见）。</summary>
			public int requested_count;
			/// <summary>缓冲区内满足全部过滤条件的日志总数（可能大于返回条数）。</summary>
			public int total_matches;
			/// <summary>true = 缓冲区里还有更多匹配未返回（total_matches > count）。</summary>
			public bool truncated;
			public string? error;
		}

		[Serializable]
		public class LogEntry {
			public string timestamp = null!;
			public string level = null!;
			public string message = null!;
			public string? stack_trace;

			/// <summary>所属 Profiler 帧号（与 profile_analyze 的 frame_index 同域）。
			/// 仅录制期间打的日志有值；未录制 / 旧环数据为 null。Editor only。</summary>
			public int? frame;
		}

		#endregion
	}
}
