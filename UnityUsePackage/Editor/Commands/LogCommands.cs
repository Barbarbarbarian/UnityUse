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

		// NU-84：最近一次域边界（域加载/重载）时间戳——get_logs --since=reload 的锚。
		// SessionState 持久（重载存活）；本域尚无记录时取当前时刻（编辑器启动后的首次
		// 域加载即"编辑器起点"，语义自洽）
		private const string DomainReloadBoundaryKey = "UnityUse.Logs.DomainReloadBoundary";

		// 采集武装态（退出 Play 的日志黑障）：Unity 2022.3 退出 Play 不重载域，而原生侧在
		// ExitingPlayMode 处理器返回后停止向仍订阅着的 logMessageReceived / …Threaded 派发
		// （2026-12-24 探针实测：EnteredEditMode 处理器里的 Debug.Log 进 Editor.log，两个回调
		// 都不被调用；静默 16 秒约 220 帧全丢）。采集要到下一次有人订阅该事件才复活——此前
		// 实际复活点是下一条 execute_* 自己的 CaptureUnityLog 订阅，所以退出后第一条命令的
		// execute_code 回显行也总是缺失。play_mode 退出方向的 task completed 标记正落在黑障里，
		// await_log 按工具指示去等就只能等满超时。
		// 两道修复：① EnteredEditMode 时重新武装（退订再订阅，让之后的普通日志恢复采集）；
		// ② LogCaptured：发完核对回调是否送达，未送达就直接入环——agent 要等的标记不依赖
		// 事件派发顺序，也不依赖原生是否已恢复派发。
		private static readonly int _mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
		private static bool _captureSubscribed;
		private static string? _awaitingDelivery;
		private static bool _deliverySeen;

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
			SubscribeCapture();
			EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

			// NU-84：域边界锚。beforeAssemblyReload 在 LogRingPersistence Flush 之前的同事件
			// 序里盖章（重载前的最后时刻）——重载后即"最近一次重载边界之后"；
			// 无重载的域（编辑器启动首次加载）首次落到当前时刻
			if (string.IsNullOrEmpty(SessionState.GetString(DomainReloadBoundaryKey, "")))
				SessionState.SetString(DomainReloadBoundaryKey, DateTime.Now.ToString("o"));
			AssemblyReloadEvents.beforeAssemblyReload +=
				() => SessionState.SetString(DomainReloadBoundaryKey, DateTime.Now.ToString("o"));
			UnityUse.Runtime.RuntimeCommands.GetLogsCore.SinceAnchorResolver = ResolveSinceAnchor;
		}

		/// <summary>NU-84："reload" 锚 → 最近一次域边界时间戳（SessionState，重载存活）。</summary>
		private static DateTime? ResolveSinceAnchor(string anchor) {
			if (anchor != "reload") return null;
			var stored = SessionState.GetString(DomainReloadBoundaryKey, "");
			return DateTime.TryParse(stored, out var boundary) ? boundary : null;
		}

		/// <summary>
		/// 获取 Unity Console 日志
		/// </summary>
		public static GetLogsResult GetLogs(string? parametersJson) {
			if (!UnityUse.Runtime.RuntimeCommands.GetLogsCore.TryPrepare(parametersJson, out var count, out var requestedCount, out var level,
				    out var sinceTime, out var filterByTime, out var filterRegex, out var excludeRegex, out var error)) {
				return new GetLogsResult { success = false, error = error };
			}

			var result = new GetLogsResult { success = true };

			try {
				// 获取缓存的日志（从最新到最旧遍历）。匹配计数扫满整个缓冲区：
				// total_matches 让"返回 N 条"和"缓冲区里共有 M 条匹配"可区分（截断可见），
				// 缓冲区上限 1000 条，多扫一遍的代价可忽略
				lock (_lock) {
					UnityUse.Runtime.RuntimeCommands.GetLogsCore.Filter(_logHistory, count, level, sinceTime, filterByTime, filterRegex, excludeRegex, out var logs, out var totalMatches);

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
		/// 测试用：模拟退出 Play 的黑障——原生侧不再派发，而托管侧仍以为订阅着
		///（只摘掉事件，不动 _captureSubscribed）。测完用 <see cref="RestoreCaptureForTest"/> 复位。
		/// </summary>
		internal static void SimulateCaptureLossForTest() {
			Application.logMessageReceived -= OnLogMessageReceived;
		}

		/// <summary>测试用：模拟一次 playModeStateChanged（EnteredEditMode 会重新武装采集）。</summary>
		internal static void RaisePlayModeStateChangedForTest(PlayModeStateChange state) => OnPlayModeStateChanged(state);

		/// <summary>测试用：无条件恢复采集订阅。</summary>
		internal static void RestoreCaptureForTest() => SubscribeCapture(force: true);

		/// <summary>
		/// 发一条必须进环的日志（任务标记、play mode 变更行）。
		/// Debug.Log 之后核对采集回调是否送达；未送达（退出 Play 的黑障窗口内）就重新武装
		/// 采集并把这一条直接入环——Unity 的 Console/Editor.log 照常有这一行，get_logs /
		/// await_log 也能立即查到。主线程之外 Debug.Log 的回调不保证同步送达，退回普通日志。
		/// </summary>
		internal static void LogCaptured(string message) {
			if (System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThreadId) {
				Debug.Log(message);
				return;
			}

			lock (_lock) {
				_awaitingDelivery = message;
				_deliverySeen = false;
			}
			bool delivered;
			try {
				Debug.Log(message);
			}
			finally {
				lock (_lock) {
					delivered = _deliverySeen;
					_awaitingDelivery = null;
					_deliverySeen = false;
				}
			}

			if (delivered) return;
			SubscribeCapture(force: true);
			Ingest(message, "", LogType.Log);
		}

		private static void OnPlayModeStateChanged(PlayModeStateChange state) {
			// 退出过渡结束时重新武装：黑障从 ExitingPlayMode 处理器返回后开始，在这里
			// 退订再订阅是最早的可靠复位点（更早的 ExitingPlayMode 里订阅会被黑障一并吃掉）
			if (state == PlayModeStateChange.EnteredEditMode)
				SubscribeCapture(force: true);
		}

		private static void SubscribeCapture(bool force = false) {
			if (!force && _captureSubscribed) return;
			Application.logMessageReceived -= OnLogMessageReceived;
			Application.logMessageReceived += OnLogMessageReceived;
			_captureSubscribed = true;
		}

		/// <summary>
		/// 日志回调
		/// </summary>
		private static void OnLogMessageReceived(string condition, string stackTrace, LogType type) {
			lock (_lock) {
				if (condition == _awaitingDelivery) _deliverySeen = true;
			}
			Ingest(condition, stackTrace, type);
		}

		/// <summary>一条日志入环（采集回调与 LogCaptured 的直达路径共用）。</summary>
		private static void Ingest(string condition, string stackTrace, LogType type) {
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
		/// <summary>Editor 侧条目：在共享基类（timestamp/level/message/stack_trace，
		/// 见 RuntimeCommands.LogEntry）上仅补 frame。</summary>
		public class LogEntry : UnityUse.Runtime.RuntimeCommands.LogEntry {
			/// <summary>所属 Profiler 帧号（与 profile_analyze 的 frame_index 同域）。
			/// 仅录制期间打的日志有值；未录制 / 旧环数据为 null。Editor only。</summary>
			public int? frame;
		}

		#endregion
	}
}
