#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Tasks;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 截图命令处理器
    /// </summary>
    internal static class ScreenshotCommands
    {
        private const string KindSceneTargetScreenshot = "screenshot_scene_target";
        private const string KindGameViewScreenshot = "screenshot_gameview";

        // game 视图捕获的看护参数（2026-10-08 陈旧帧修复）：总超时
        private const double GameViewCaptureTimeoutMs = 5000;

        // 同一输出路径同时只允许一个活动捕获：两个 ScreenCapture/相机写盘互相覆盖时，
        // 文件出现信号无法归属，Fresh-file 判定会被先落盘者伪造。
        private static readonly HashSet<string> _activeCapturePaths = new(StringComparer.OrdinalIgnoreCase);

        private static bool TryBeginCapturePath(string filePath, out string normalized)
        {
            normalized = Path.GetFullPath(filePath);
            lock (_activeCapturePaths) return _activeCapturePaths.Add(normalized);
        }

        private static void EndCapturePath(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            lock (_activeCapturePaths) _activeCapturePaths.Remove(Path.GetFullPath(filePath));
        }

        // 后台离屏兜底阈值（2026-10-22 macOS 后台落盘修复）：超过此时间仍无文件即触发
        // 离屏合成。既有实测表明某些 macOS 窗口/播放状态下渲染帧可能不推进；后续实测
        // 也证明失焦和最小化并非必然停绘，因此不能把平台或焦点当作唯一判据。
        // 离屏 RT 渲染不经过窗口（Scene 路径后台一直能成就是因为它）。阈值取总超时
        // 的一半：给主路径(前台/Play+后台运行/已验证可出帧的后台状态)留足先行时间，再兜底不迟到
        private const double GameViewFallbackMs = 2500;

        // scene+target 截图的执行器登记到 PendingActionQueue（域重载可按 rerun 恢复）。
        // 不能用 EditorApplication.delayCall：窗口失焦时可能不触发（薛定谔 bug，见 SceneCommands）。
        // 用 [InitializeOnLoadMethod] 注册：保证首次 update Tick 前执行器必然就绪。
        [InitializeOnLoadMethod]
        private static void RegisterPendingExecutor()
        {
            PendingActionQueue.RegisterExecutor(KindSceneTargetScreenshot, ExecuteSceneTargetScreenshot);
            PendingActionQueue.RegisterExecutor(KindGameViewScreenshot, ExecuteGameViewScreenshot);
        }
        /// <summary>
        /// 捕捉视图截图
        /// </summary>
        public static ScreenshotResult CaptureScreenshot(string? parametersJson)
        {
            // 解析参数
            string? targetPath = null;
            int? targetInstanceId = null;
            string? outputPath = null;
            var view = "scene"; // 默认 Scene View
            int? grid = null;
            float? atX = null, atY = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<ScreenshotParams>(parametersJson!);
                if (parsed != null)
                {
                    targetPath = parsed.target_path;
                    targetInstanceId = parsed.target_instance_id;
                    outputPath = parsed.output_path;
                    if (!string.IsNullOrEmpty(parsed!.view))
                    {
                        view = parsed.view!.Trim().ToLower();
                        if (view != "scene" && view != "game")
                        {
                            // 拼错的 view 此前静默回落成 Scene 视图截图:agent 请求游戏画面
                            // 拿到的是编辑器画面,且响应里毫无提示
                            return new ScreenshotResult
                            {
                                success = false,
                                error = $"Invalid view '{parsed.view}': must be 'scene' or 'game'.",
                            };
                        }
                    }
                    grid = parsed.grid;
                    atX = parsed.at_x;
                    atY = parsed.at_y;
                }
            }

            return CaptureScreenshotInternal(targetPath, targetInstanceId, outputPath, view, grid, atX, atY);
        }

        private static ScreenshotResult CaptureScreenshotInternal(
            string? targetPath,
            int? targetInstanceId,
            string? outputPath,
            string view,
            int? grid = null,
            float? atX = null,
            float? atY = null)
        {
            var result = new ScreenshotResult();

            try
            {
                // 确定输出路径
                var filePath = DetermineOutputPath(outputPath, view);

                // 根据视图类型选择截图方式
                if (view == "game")
                {
                    return CaptureGameView(filePath, grid, atX, atY);
                }
                else
                {
                    if (grid.HasValue || atX.HasValue)
                        Debug.LogWarning("[UnityUse] grid/at annotations only support view=game (grounding annotations target the Game view); ignoring this time");
                    return CaptureSceneView(targetPath, targetInstanceId, filePath);
                }
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Screenshot failed: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// 截取 Game View（截真实 Game View 输出，包含 Screen Space - Overlay UI 和多相机合成结果）。
        /// grid/at 标注（UISUsl.md §9.3）：带坐标标签的网格 + (0,0) 原点标记 + 可选十字线校验环，
        /// 随截图帧渲染、拍完即拆——让视觉 grounding 的坐标约定由图像自身携带。
        /// <para>
        /// 新帧保证（2026-10-08 失焦/暂停陈旧帧修复）：ScreenCapture.CaptureScreenshot 落盘于
        /// "下一个渲染帧"末——Play Mode 失焦且 runInBackground=false，或手动暂停导致帧泵停止时，旧实现要么超时、
        /// 要么拿到状态改变前的陈旧帧（R4 修复轮 ghost 帧事故）。现在：捕获前删除旧文件（防残留
        /// 伪造完成信号）→ 暂停态先解除暂停（BioMed 实测：暂停下 repaint 只能催出陈旧像素的
        /// "新文件"，相机/Overlay UI 均不重渲；解除暂停是拿到真实新帧的唯一可靠路径，结果以
        /// unpaused=true 披露、落盘后恢复暂停）→ 请求捕获 → 立即强制泵动（Repaint +
        /// QueuePlayerLoopUpdate）→ 挂入 PendingActionQueue 跨帧看护：每 tick 继续泵动，
        /// 新鲜主帧或成功离屏兜底落盘才完成并输出帧元数据；总超时 5s，超时报诊断（isPaused/isFocused/
        /// runInBackground 等）而非静默返回陈旧帧。
        /// </para>
        /// </summary>
        private static ScreenshotResult CaptureGameView(string filePath, int? grid, float? atX, float? atY)
        {
            var result = new ScreenshotResult();

            // 获取 Game View 窗口
            var gameView = GetGameView();
            if (gameView == null)
            {
                result.success = false;
                result.error = "No Game view found. Please open a Game view window.";
                return result;
            }

            GameObject? overlay = null;
            if (grid.HasValue || (atX.HasValue && atY.HasValue))
            {
                var crossAt = atX.HasValue && atY.HasValue ? new Vector2(atX.Value, atY.Value) : (Vector2?)null;
                overlay = Usl.Editor.UslScreenshotOverlay.Build(grid ?? 100, crossAt, Screen.width, Screen.height);
                gameView.Repaint();   // 先让 overlay 进入画面，再请求截图
            }

            // 捕获前删除旧文件：ScreenCapture 只覆写；同路径复用时残留旧文件会伪造"已落盘"信号
            try
            {
                if (File.Exists(filePath)) File.Delete(filePath);
            }
            catch (Exception)
            {
                // 删除失败（文件被占用等）由落盘时间戳判定兜底
            }

            // 暂停态前置处理（2026-10-08 BioMed 实测证据）：暂停下 GameView.Repaint +
            // QueuePlayerLoopUpdate 虽能催出"帧末"写盘，但像素是陈旧的——相机/Overlay UI
            // 都不会重渲（全屏红 Overlay 探针 0 命中）。repaint-不步进路径在此版本做不到，
            // 直接降级为"先解除暂停再捕获"：截图反映当前真实状态，代价是捕获窗口内模拟
            // 时间前进（unpaused=true 披露，落盘后恢复暂停）
            var wasPaused = Application.isPlaying && EditorApplication.isPaused;
            if (wasPaused)
            {
                EditorApplication.isPaused = false;
                result.unpaused = true;
                Debug.LogWarning("[UnityUse] capture: unpaused the editor before capturing " +
                    "(paused Game view cannot re-render a fresh frame on this Unity version — a repaint-only " +
                    "capture returns stale pixels). Simulation time advances briefly; will re-pause after the " +
                    "file lands.");
            }

            if (!TryBeginCapturePath(filePath, out _))
            {
                result.success = false;
                result.error = "Another capture for this output_path is already in flight; wait for its task or choose another path.";
                return result;
            }

            var taskId = TaskRegistry.Schedule("capture_screenshot");
            var payload = new GameViewCapturePayload
            {
                file_path = filePath,
                requested_at_ticks = DateTime.UtcNow.Ticks,
                frame_before = MonotonicFrameCount(),
                paused_at_request = wasPaused,
                is_playing_at_request = Application.isPlaying,
                unpause_applied = wasPaused,
            };

            // 副作用（帧末写盘）从这里开始：Task 先 Start，PAQ 后续重复 Start 是 no-op。
            PendingActionQueue.Enqueue(taskId, KindGameViewScreenshot,
                JsonConvert.SerializeObject(payload), PendingActionQueue.PolicyAbortMarker,
                "screenshot_gameview finished");
            TaskRegistry.Start(taskId);

            try
            {
                // ScreenCapture.CaptureScreenshot 在帧末异步写盘，分辨率跟随 Game View 当前大小。
                // 不能用 camera.Render() 手动渲染：Overlay Canvas 不属于任何相机，手动渲染永远拿不到 UI。
                ScreenCapture.CaptureScreenshot(filePath);
                // 强制泵动：命令能执行说明编辑器 update 循环活着（RuntimeThreadDispatcher 挂在它上面），
                // Play Mode 失焦且 runInBackground=false 时，显式请求重绘 + 一次玩家循环更新催出新帧
                gameView.Repaint();
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception ex)
            {
                if (wasPaused && Application.isPlaying) EditorApplication.isPaused = true;
                EndCapturePath(filePath);
                TaskRegistry.Complete(taskId, TaskRegistry.StatusFailed,
                    new { file_path = filePath }, "capture_failed", ex.Message);
                if (overlay != null) ScheduleOverlayCleanup(overlay, gameView, taskId);
                result.success = false;
                result.task_id = taskId;
                result.error = ex.Message;
                return result;
            }

            if (overlay != null)
            {
                // 拆除：等两轮 editor update（确保截图帧已渲染），不污染后续截图
                ScheduleOverlayCleanup(overlay, gameView, taskId);
                result.message = "Screenshot with grid/crosshair overlay (labels + origin marker, bottom-left origin).";
            }
            else
            {
                result.message = "Screenshot scheduled for the NEXT rendered frame; wait for " +
                                 $"task completed id={taskId} or query status --task-id.";
            }

            result.success = true;
            result.task_id = taskId;
            result.status = TaskRegistry.StatusWorking;
            result.completion_marker = $"task completed id={taskId}";
            result.file_path = filePath;
            result.screen_size = new[] { Screen.width, Screen.height };
            result.frame_before = payload.frame_before;
            result.paused = payload.paused_at_request;
            return result;
        }

        /// <summary>
        /// 截图标注清理先等捕获 Task 进入终态，再由 Editor update 驱动两拍。
        /// 失焦 EditMode 不执行 delayCall，不能把一次性续办挂在它上面；等待终态则保证
        /// 普通帧或离屏兜底完成前不会提前拆除。完成后先退订再销毁，避免静态订阅泄漏。
        /// 返回回调供同步测试直接驱动（真实运行由 EditorApplication.update 调用）。
        /// </summary>
        internal static EditorApplication.CallbackFunction ScheduleOverlayCleanup(
            GameObject overlay, EditorWindow? gameView, string taskId)
        {
            var remainingUpdates = 2;
            var finished = false;
            EditorApplication.CallbackFunction? cleanup = null;
            cleanup = () =>
            {
                if (finished) return;
                var task = TaskRegistry.Get(taskId);
                if (task != null && task.status == TaskRegistry.StatusWorking) return;

                remainingUpdates--;
                if (remainingUpdates > 0) return;

                finished = true;
                EditorApplication.update -= cleanup!;
                _overlayCleanupWatches.Remove(cleanup!);
                if (overlay != null) UnityEngine.Object.DestroyImmediate(overlay);
                if (gameView != null) gameView.Repaint();
            };
            _overlayCleanupWatches.Add(cleanup);
            EditorApplication.update += cleanup;
            return cleanup;
        }

        internal static int PendingOverlayCleanupCount => _overlayCleanupWatches.Count;

        [Serializable]
        internal class GameViewCapturePayload
        {
            public string file_path = "";
            /// <summary>请求时刻（UTC ticks）——超时计时与落盘时间戳判定的基准。</summary>
            public long requested_at_ticks;
            /// <summary>请求时帧计数（staleness 基准，两种模式都单调）。</summary>
            public long frame_before;
            public bool paused_at_request;
            /// <summary>请求时是否处于 Play 模式（NU-146：screencapture 路径的后处理披露
            /// 依据——Edit 模式 Game 视图截图不含 URP 后处理，Play 模式含）。</summary>
            public bool is_playing_at_request;
            /// <summary>是否已应用"解除暂停"兜底（完成后需恢复暂停态并在结果披露）。</summary>
            public bool unpause_applied;
            /// <summary>NU-146：manual_rt 兜底所渲染最高深度相机的 URP renderPostProcessing
            /// 标志（反射读；null=无 URP 相机数据/未知）。</summary>
            public bool? rt_post_processing;
            /// <summary>后台离屏兜底是否已触发（只触发一次；不代表成功）。</summary>
            public bool fallback_applied;
            /// <summary>离屏兜底是否确实写出了新图；只有成功才能以 manual_rt 完成。</summary>
            public bool fallback_succeeded;
            /// <summary>是否已拒绝过帧号未前进的 screencapture 文件。</summary>
            public bool stale_frame_rejected;
            /// <summary>被拒绝文件的写入时间；主路径必须覆写后才能重新判为新鲜。</summary>
            public long stale_file_write_ticks;
            /// <summary>离屏兜底的 UI 覆盖披露：composited / none / partial(原因)。随 marker 输出。</summary>
            public string ui_disclosure = "";
            /// <summary>NU-141：manual_rt 截图尺寸来源 camera / screen（Game 标签页不可见时
            /// Screen.* 塌到默认 640×480，RT 尺寸改按相机像素取）。随 marker 输出。</summary>
            public string size_source = "";
            public int size_w;
            public int size_h;
        }

        /// <summary>
        /// game 视图捕获看护执行器。注意 PendingActionQueue.Tick 只调度 queued 状态的意图，
        /// started 后由执行器自驱——这里挂自己的 EditorApplication.update 循环，
        /// 每帧检查一次：主路径要求帧号前进且旧文件已被替换，离屏路径要求确实成功；
        /// 不满足则拒绝缓存帧并进入兜底或明确超时。暂停场景在请求时已前置解除暂停并在终态恢复。
        /// 域重载时按 abort-marker 恢复（跨重载的捕获帧已不可信，直接终态化）。
        /// </summary>
        internal static bool ExecuteGameViewScreenshot(PendingActionQueue.PendingIntent intent)
        {
            if (!_gameViewWatches.ContainsKey(intent.id))
            {
                EditorApplication.CallbackFunction? watch = null;
                watch = () =>
                {
                    if (CheckGameViewCaptureOnce(intent))
                    {
                        EditorApplication.update -= watch!;
                        _gameViewWatches.Remove(intent.id);
                    }
                };
                _gameViewWatches[intent.id] = watch;
                EditorApplication.update += watch;

                // 立即检查一次：快捕获可能已落盘（无需等下一帧）
                if (CheckGameViewCaptureOnce(intent))
                {
                    EditorApplication.update -= watch;
                    _gameViewWatches.Remove(intent.id);
                }
            }
            return true; // started 保持挂起，看护循环自驱，终态时自行 Complete
        }

        /// <summary>测试清理：拆除全部 game 视图看护与 overlay 清理订阅（同步测试不泵 update）。</summary>
        internal static void ClearGameViewWatchesForTest()
        {
            foreach (var watch in _gameViewWatches.Values)
            {
                EditorApplication.update -= watch;
            }
            _gameViewWatches.Clear();
            foreach (var cleanup in _overlayCleanupWatches)
            {
                EditorApplication.update -= cleanup;
            }
            _overlayCleanupWatches.Clear();
        }

        private static readonly Dictionary<string, EditorApplication.CallbackFunction> _gameViewWatches = new();
        private static readonly List<EditorApplication.CallbackFunction> _overlayCleanupWatches = new();

        /// <summary>Task 终态唯一仲裁；旧 marker 仅首次终态补发，兼容未登记的旧 GUID 意图。</summary>
        private static void CompleteGameView(
            PendingActionQueue.PendingIntent intent, bool success, object result,
            string? errorType = null, string? errorMessage = null)
        {
            var first = TaskRegistry.Get(intent.id) == null;
            if (first) PendingActionQueue.Complete(intent.id);
            else first = TaskRegistry.Complete(intent.id,
                success ? TaskRegistry.StatusCompleted : TaskRegistry.StatusFailed,
                result, errorType, errorMessage);
            EndCapturePath((result as GameViewCaptureResult)?.file_path ?? "");
            if (!first) return;

            if (success)
            {
                var r = (GameViewCaptureResult)result;
                Debug.Log($"[UnityUse] ===== screenshot_gameview finished: success=true file={r.file_path} " +
                          $"backend={r.backend} ui={r.ui} frame_before={r.frame_before} frame_after={r.frame_after} " +
                          $"unpaused={(r.unpaused ? "true" : "false")} task_id={intent.id}" +
                          (r.size.Length == 2 ? $" size={r.size[0]}x{r.size[1]} size_source={r.size_source}" : ""));
            }
            else
            {
                Debug.Log("[UnityUse] ===== screenshot_gameview finished: success=false " +
                          $"error={errorType} file={(result as GameViewCaptureResult)?.file_path} task_id={intent.id}");
            }
        }

        [Serializable]
        private sealed class GameViewCaptureResult
        {
            public string file_path = "";
            public string backend = "";
            public string ui = "";
            public long frame_before;
            public long frame_after;
            public bool unpaused;
            /// <summary>NU-141：manual_rt 回执的截图尺寸与来源（camera / screen）。</summary>
            public string size_source = "";
            public int[] size = System.Array.Empty<int>();
            /// <summary>NU-146：这一帧是否包含 URP 后处理（null=未知）。Edit 模式的
            /// Game 视图 screencapture 路径在本 Unity 版本不渲染后处理（Bloom/色调映射/
            /// 暗角缺席而帧本身是新鲜的）；manual_rt 按兜底所渲染相机的
            /// renderPostProcessing 标志如实上报。</summary>
            public bool? post_processing;
            /// <summary>NU-146：后处理缺席/未知时的一句话原因与核对指引。</summary>
            public string post_processing_note = "";
        }

        /// <summary>单次检查：可信新帧 → 完成终态；超时 → 诊断终态；否则泵动并返回 false（继续看护）。</summary>
        private static bool CheckGameViewCaptureOnce(PendingActionQueue.PendingIntent intent)
        {
            GameViewCapturePayload? payload;
            try
            {
                payload = JsonConvert.DeserializeObject<GameViewCapturePayload>(intent.payloadJson ?? "{}");
            }
            catch (Exception)
            {
                payload = null;
            }
            if (payload == null || string.IsNullOrEmpty(payload.file_path))
            {
                CompleteGameView(intent, false, new GameViewCaptureResult(), "invalid_payload",
                    "Game view capture payload is missing or has no file_path.");
                return true; // 非法载荷直接终结
            }

            var requestedAt = new DateTime(payload.requested_at_ticks, DateTimeKind.Utc);
            var elapsedMs = (DateTime.UtcNow - requestedAt).TotalMilliseconds;

            // 1. 完成：文件落盘只是候选条件。screencapture 必须证明帧号前进；
            //    曾被拒绝的旧文件还必须被新写入替换。manual_rt 只在兜底确实成功后可信。
            var fileLanded = CaptureFileLanded(payload.file_path, requestedAt);
            var frameAfter = MonotonicFrameCount();
            var frameAdvanced = frameAfter > payload.frame_before;
            var mainFileRecovered = !payload.stale_frame_rejected ||
                CaptureFileWriteTicks(payload.file_path) > payload.stale_file_write_ticks;
            if (fileLanded && (payload.fallback_succeeded || (frameAdvanced && mainFileRecovered)))
            {
                if (payload.unpause_applied && Application.isPlaying)
                {
                    // 请求时曾解除暂停：恢复用户设定的暂停态（模拟前进量已在请求日志披露）
                    EditorApplication.isPaused = true;
                }
                Debug.Log($"[UnityUse] capture frame={frameAfter} paused={Application.isPlaying && EditorApplication.isPaused} file={payload.file_path}");
                var backendName = payload.fallback_succeeded ? "manual_rt" : "screencapture";
                var (postProcessing, postNote) = PostProcessingDisclosure(backendName,
                    payload.is_playing_at_request, payload.rt_post_processing);
                CompleteGameView(intent, true, new GameViewCaptureResult
                {
                    file_path = payload.file_path,
                    backend = backendName,
                    ui = payload.fallback_succeeded ? (string.IsNullOrEmpty(payload.ui_disclosure) ? "na" : payload.ui_disclosure) : "na",
                    frame_before = payload.frame_before,
                    frame_after = frameAfter,
                    unpaused = payload.unpause_applied,
                    size_source = payload.size_source,
                    size = payload.fallback_succeeded ? new[] { payload.size_w, payload.size_h } : System.Array.Empty<int>(),
                    post_processing = postProcessing,
                    post_processing_note = postNote,
                });
                return true;
            }

            // 1.5. 帧号未前进的文件是缓存帧，不得成功。记录其写入时间，允许主路径以后
            //      用真正的新帧覆写后恢复；只记录一次，避免后台等待期间逐 tick 刷屏。
            if (fileLanded && !frameAdvanced && !payload.stale_frame_rejected)
            {
                payload.stale_frame_rejected = true;
                payload.stale_file_write_ticks = CaptureFileWriteTicks(payload.file_path);
                PendingActionQueue.UpdatePayload(intent.id, JsonConvert.SerializeObject(payload));
                Debug.LogWarning($"[UnityUse] capture: rejected cached screen file without frame advance " +
                                 $"(frame_before={payload.frame_before} frame_now={frameAfter}); " +
                                 "waiting for a new frame or off-screen fallback");
            }

            // 1.6. 无文件超时前先走离屏兜底；发现缓存帧则立即触发，避免多等 2.5s。
            if (!payload.fallback_applied && (elapsedMs > GameViewFallbackMs || (fileLanded && !frameAdvanced)))
                AttemptGameViewFallback(intent, payload);

            // 2. 总超时：报诊断（含暂停/焦点/后台运行状态），不静默返回陈旧帧也不无限挂起
            if (elapsedMs > GameViewCaptureTimeoutMs)
            {
                if (payload.unpause_applied && Application.isPlaying)
                {
                    EditorApplication.isPaused = true;
                }
                Debug.LogError(BuildGameViewCaptureTimeoutDiagnostics(payload, elapsedMs));
                CompleteGameView(intent, false, new GameViewCaptureResult { file_path = payload.file_path },
                    "timeout", "Game view capture did not produce a fresh rendered frame within 5s.");
                return true;
            }

            // 4. 未终态：持续泵动（每帧重绘已存在的 Game View + 一次玩家循环请求）。
            //    不用 GetGameView()——GetWindow 会隐式创建窗口并在 batchmode 下打内部错误日志；
            //    Game View 关闭/隐藏时无窗可泵，留给超时诊断报告 gameViewOpen=false（语义正确）
            var gameViewType = typeof(EditorWindow).Assembly.GetTypes().FirstOrDefault(t => t.Name == "GameView");
            if (gameViewType != null)
            {
                foreach (var window in Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>())
                {
                    window.Repaint();
                }
            }
            EditorApplication.QueuePlayerLoopUpdate();
            return false; // 未终态，看护循环继续
        }

        /// <summary>只尝试一次离屏兜底；applied 是尝试标记，succeeded 才能作为完成依据。</summary>
        private static void AttemptGameViewFallback(
            PendingActionQueue.PendingIntent intent, GameViewCapturePayload payload)
        {
            payload.fallback_applied = true;
            payload.rt_post_processing = ReadTopCameraPostProcessing();
            PendingActionQueue.UpdatePayload(intent.id, JsonConvert.SerializeObject(payload));
            var fallbackError = TryManualOffscreenCapture(payload.file_path, out var uiDisclosure,
                out var sizeSource, out var sizeW, out var sizeH);
            payload.fallback_succeeded = fallbackError == null;
            payload.ui_disclosure = fallbackError == null ? uiDisclosure : "failed (" + uiDisclosure + ")";
            payload.size_source = sizeSource;
            payload.size_w = sizeW;
            payload.size_h = sizeH;
            PendingActionQueue.UpdatePayload(intent.id, JsonConvert.SerializeObject(payload));
            Debug.Log(fallbackError == null
                ? $"[UnityUse] capture: background fallback wrote {payload.file_path} (off-screen camera composite, ui={uiDisclosure})"
                : $"[UnityUse] capture: background fallback FAILED: {fallbackError} — continuing to wait for a fresh main frame / timeout diagnostics");
        }

        /// <summary>
        /// NU-146：截图帧的后处理披露。screencapture 在 Edit 模式拿到的 Game 视图帧不含
        /// URP 后处理（Bloom/色调映射/暗角缺席而帧本身新鲜——BioMed 三通道对照实测：
        /// Edit 截图像素与覆盖无关、相机直渲 RT 与 Play 截图都含），据实上报并给核对指引；
        /// manual_rt 走相机渲染，按兜底时最高深度相机的 renderPostProcessing 标志。
        /// </summary>
        internal static (bool? included, string note) PostProcessingDisclosure(
            string backend, bool wasPlayingAtRequest, bool? rtPostProcessing)
        {
            if (backend == "manual_rt")
            {
                if (rtPostProcessing == null)
                    return (null, "unknown: no URP camera data readable for the off-screen render");
                return rtPostProcessing.Value
                    ? (true, "")
                    : (false, "the camera's renderPostProcessing is disabled — enable it to capture post effects");
            }
            if (!wasPlayingAtRequest)
                return (false,
                    "the Edit-mode Game-view screencapture path skips URP post-processing on this Unity " +
                    "version — the frame is fresh but bloom/tonemapping/vignette are absent; verify volume " +
                    "overrides in Play mode before concluding 'no effect'");
            return (true, "");
        }

        /// <summary>manual_rt 所渲染最高深度相机的 URP renderPostProcessing 标志。
        /// 反射读 UniversalAdditionalCameraData（Editor 程序集不引 URP 程序集）；
        /// 相机/组件/属性缺失 → null=unknown。</summary>
        private static bool? ReadTopCameraPostProcessing()
        {
            try
            {
                var topCam = Camera.allCameras
                    .Where(c => c.enabled && c.targetTexture == null)
                    .OrderBy(c => c.depth)
                    .LastOrDefault();
                if (topCam == null) return null;
                var data = topCam.GetComponent("UniversalAdditionalCameraData");
                if (data == null) return null;
                var prop = data.GetType().GetProperty("renderPostProcessing");
                return prop != null && prop.GetValue(data) is bool b ? b : (bool?)null;
            }
            catch
            {
                return null;
            }
        }

        private static long CaptureFileWriteTicks(string filePath)
        {
            try { return File.Exists(filePath) ? File.GetLastWriteTimeUtc(filePath).Ticks : 0; }
            catch { return 0; }
        }

        /// <summary>捕获文件是否已落盘（出现即本次捕获；时间戳兜底应对删除失败的旧文件）。</summary>
        internal static bool CaptureFileLanded(string filePath, DateTime requestedAtUtc)
        {
            try
            {
                if (!File.Exists(filePath)) return false;
                // 删除失败的旧文件兜底：写入时间必须晚于请求时刻（2s 容忍粗粒度文件系统时钟）
                return File.GetLastWriteTimeUtc(filePath) >= requestedAtUtc.AddSeconds(-2);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 后台离屏兜底捕获（2026-10-22）：把 Game 视图会渲染的显示相机（enabled 且
        /// targetTexture==null，depth 升序——与 Game 视图的相机栈同口径）逐个渲进一张
        /// 临时 RT，ReadPixels 出像素写 PNG。与 Scene 路径的 DoCapture 同款管线，不经
        /// 窗口背缓冲，失焦/最小化下照样出图。
        /// <para>Overlay UI 叠加的可验证性（2026-10-22 评审修订）：Overlay 根 Canvas 的
        /// 真实语义就是"永远在最上"，最后渲染即等价真实叠层——这类可安全切 SSC 叠画。
        /// 但 SSC 根 Canvas 的画面位置由其 worldCamera 决定：SSC 背景UI + Overlay 前景UI
        /// 的组合里，若 SSC 相机恰在世界趟覆盖集内，背景按深度正确出现、前景叠最上，
        /// 合成正确；若不在覆盖集（禁用/绑 targetTexture/未挂相机），背景 UI 会静默
        /// 缺失而前景仍在——一张看似合理实则错误的图比没有 UI 更误导（违背"让半成功
        /// 显形"）。此时不做 Overlay 切换，世界趟照常（被覆盖的 SSC 仍在），uiDisclosure
        /// 披露 ui=partial。</para>
        /// <returns>null = 已写盘（uiDisclosure 披露 UI 覆盖情况，sizeSource/width/height 报告
        /// 实际出图像素尺寸与来源）；否则返回失败原因（进入日志，主路径/超时诊断接管）。</returns>
        /// </summary>
        internal static string? TryManualOffscreenCapture(string filePath, out string uiDisclosure,
            out string sizeSource, out int outWidth, out int outHeight)
        {
            sizeSource = "";
            outWidth = outHeight = 0;
            if (OffscreenCaptureOverrideForTest != null)
                return OffscreenCaptureOverrideForTest(filePath, out uiDisclosure, out sizeSource, out outWidth, out outHeight);

            uiDisclosure = "none";

            // -nographics 守卫（2026-10-24 无头实测）：该模式下 RenderTexture.GetTemporary
            // 并不抛错（2ea8c84 引入时的假设），代码会一路走到 Camera.Render()——在无图形
            // 设备的批处理里这是原生崩溃（CameraScripting::Render，C# 层 catch 不住，
            // 整个 Unity 进程死掉）。必须在触碰渲染管线前显式返回失败原因。
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                return "off-screen capture unavailable: no graphics device (batchmode -nographics) — " +
                       "run the headless suite with -WithGraphics, or capture from a GUI editor";
            }

            // NU-141：Game 视图标签页不可见时 Screen.width/height 塌到默认 640×480（4:3），
            // 而相机的 pixelWidth/Height 仍是最后一次真实渲染的尺寸（16:10 等）——按 Screen.*
            // 取 RT 尺寸会让 HUD 按错误比例重排，布局核对得出错误结论。RT 尺寸改按世界趟
            // 将使用的最高深度相机的像素尺寸取值（与真实 Game 视图渲染同源）；无可用相机
            // 才回退 Screen.*。相机集在此查询一次，下方世界趟复用同一集合（单一真值）
            var cameras = Camera.allCameras
                .Where(c => c.enabled && c.targetTexture == null)
                .OrderBy(c => c.depth)
                .ToArray();
            var width = Mathf.Max(Screen.width, 1);
            var height = Mathf.Max(Screen.height, 1);
            sizeSource = "screen";
            var topCam = cameras.Length > 0 ? cameras[cameras.Length - 1] : null; // depth 升序 → 末位最高
            if (topCam != null && topCam.pixelWidth > 1 && topCam.pixelHeight > 1)
            {
                width = topCam.pixelWidth;
                height = topCam.pixelHeight;
                sizeSource = "camera";
            }

            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var prevActive = RenderTexture.active;
            GameObject? uiCamGo = null;
            var switchedCanvases = new List<Canvas>();
            try
            {
                var capturedSet = new HashSet<Camera>(cameras);

                // 根 Canvas 分拣：Overlay 可安全前景化（语义=永远在最上）；SSC 校验其
                // worldCamera 是否被世界趟覆盖，覆盖不到则整段放弃 UI 叠画并披露
                // （世界趟仍会渲染被覆盖的 SSC 背景UI——深度序保留）；WorldSpace 由
                // 看到它的相机自然渲染，无需处理
                var overlayRoots = new List<Canvas>();
                var uncoveredSsc = new List<string>();
                foreach (var canvas in Resources.FindObjectsOfTypeAll<Canvas>())
                {
                    if (!canvas.enabled || !canvas.gameObject.activeInHierarchy || !canvas.isRootCanvas) continue;
                    if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                    {
                        overlayRoots.Add(canvas);
                    }
                    else if (canvas.renderMode == RenderMode.ScreenSpaceCamera)
                    {
                        var wc = canvas.worldCamera;
                        if (wc == null || !wc.enabled || wc.targetTexture != null || !capturedSet.Contains(wc))
                        {
                            uncoveredSsc.Add(canvas.name);
                        }
                    }
                }
                uiDisclosure = uncoveredSsc.Count > 0
                    ? "partial (SSC canvas camera not captured, overlay NOT composited: " +
                      string.Join(", ", uncoveredSsc) +
                      "; UI hierarchy/components via get_object — derived layout/screen values may be stale while the editor is backgrounded)"
                    : overlayRoots.Count > 0 ? "composited" : "none";

                RenderTexture.active = rt;
                if (cameras.Length == 0)
                {
                    GL.Clear(false, true, new Color(0.19f, 0.19f, 0.19f, 1f));
                }
                foreach (var cam in cameras)
                {
                    var prevTarget = cam.targetTexture;
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = prevTarget;
                }

                // Overlay UI 叠画：SSC 临时切换。cullingMask 从实际切动的 Canvas 及其
                // 子物体所在层动态拼出——UI 不一定在 "UI" 层（new GameObject 默认
                // Default 层，写死 GetMask("UI") 会整个扑空，2026-10-22 活体实测）
                if (overlayRoots.Count > 0)
                {
                    uiCamGo = new GameObject("UnityUseUiCaptureCam") { hideFlags = HideFlags.HideAndDontSave };
                    var uiCam = uiCamGo.AddComponent<Camera>();
                    uiCam.enabled = false;
                    uiCam.orthographic = true;
                    uiCam.orthographicSize = height / 2f;
                    uiCam.nearClipPlane = 0.01f;
                    uiCam.farClipPlane = 200f;
                    uiCam.clearFlags = CameraClearFlags.Nothing;
                    uiCam.targetTexture = rt;
                    uiCamGo.transform.position = new Vector3(0f, 0f, -100f);

                    var mask = 0;
                    foreach (var canvas in overlayRoots)
                    {
                        foreach (var t in canvas.GetComponentsInChildren<Transform>(false))
                        {
                            mask |= 1 << t.gameObject.layer;
                        }
                    }
                    uiCam.cullingMask = mask;
                    foreach (var canvas in overlayRoots)
                    {
                        canvas.worldCamera = uiCam;
                        canvas.planeDistance = 100f;
                        canvas.renderMode = RenderMode.ScreenSpaceCamera;
                        switchedCanvases.Add(canvas);
                    }
                    uiCam.Render();
                    foreach (var canvas in switchedCanvases)
                    {
                        canvas.worldCamera = null;
                        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    }
                }

                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                outWidth = width;
                outHeight = height;
                return null;
            }
            catch (Exception ex)
            {
                // Canvas 切换失败也要还原——否则真实 UI 永远停在 ScreenSpaceCamera
                foreach (var canvas in switchedCanvases)
                {
                    try
                    {
                        canvas.worldCamera = null;
                        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    }
                    catch (Exception) { /* 尽力还原 */ }
                }
                return $"{ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                if (uiCamGo != null) UnityEngine.Object.DestroyImmediate(uiCamGo);
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// 两种模式都单调的帧计数：Time.renderedFrameCount 统计渲染帧（编辑器 repaint 也推进），
        /// 而 Time.frameCount 在编辑模式不推进（玩家循环不走）——staleness 元数据用它。
        /// </summary>
        internal static Func<long>? FrameCountOverrideForTest;
        internal delegate string? OffscreenCaptureHandler(string filePath, out string uiDisclosure,
            out string sizeSource, out int width, out int height);
        internal static OffscreenCaptureHandler? OffscreenCaptureOverrideForTest;
        internal static long MonotonicFrameCount() => FrameCountOverrideForTest?.Invoke() ?? Time.renderedFrameCount;

        /// <summary>game 视图捕获超时诊断：状态快照 + 可能原因 + 后续动作（现象 → 原因 → 修复步骤）。</summary>
        internal static string BuildGameViewCaptureTimeoutDiagnostics(GameViewCapturePayload payload, double elapsedMs)
        {
            return
                $"[UnityUse] screenshot_gameview TIMEOUT after {elapsedMs / 1000:F1}s: no fresh frame landed for {payload.file_path}. " +
                $"State: isPlaying={Application.isPlaying} isPaused={Application.isPlaying && EditorApplication.isPaused} " +
                $"editorFocused={UnityUse.Runtime.Utils.EditorFocusCompat.IsFocused()} runInBackground={Application.runInBackground} " +
                $"gameViewOpen={HasGameViewWindow()} fallbackApplied={payload.fallback_applied} " +
                $"fallbackSucceeded={payload.fallback_succeeded} staleFrameRejected={payload.stale_frame_rejected} " +
                $"frame_before={payload.frame_before} frame_now={MonotonicFrameCount()}. " +
                "Likely causes: Game view closed/hidden, editor minimized while runInBackground=off stops the frame pump, " +
                "or repaint requests not being processed. If fallbackApplied=true, the off-screen fallback was attempted " +
                "and its failure reason (if any) is in the preceding log line. The capture request stays pending and may still land — " +
                "check the file, or focus the editor and Game view and retry.";
        }

        /// <summary>
        /// 探测 Game View 是否存在（不创建窗口——GetWindow 会隐式创建并在 batchmode 下产生内部错误日志，
        /// 诊断路径不能有副作用）。
        /// </summary>
        private static bool HasGameViewWindow()
        {
            var gameViewType = typeof(EditorWindow).Assembly.GetTypes().FirstOrDefault(t => t.Name == "GameView");
            if (gameViewType == null) return false;
            return Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>().Any();
        }

        /// <summary>
        /// 获取 Game View 窗口
        /// </summary>
        private static EditorWindow? GetGameView()
        {
            // 通过反射获取 Game View 类型
            var assembly = typeof(EditorWindow).Assembly;
            var gameViewType = assembly.GetTypes().FirstOrDefault(t => t.Name == "GameView");
            if (gameViewType == null) return null;

            // 尝试获取已有的 Game View
            var gameView = EditorWindow.GetWindow(gameViewType, false, null, false);
            return gameView;
        }

        /// <summary>
        /// 截取 Scene View
        /// </summary>
        private static ScreenshotResult CaptureSceneView(
            string? targetPath,
            int? targetInstanceId,
            string filePath)
        {
            var result = new ScreenshotResult();

            // 获取 Scene 视图
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
            {
                result.success = false;
                result.error = "No active Scene view. Please open a Scene view window.";
                return result;
            }

            var camera = sceneView.camera;
            if (camera == null)
            {
                result.success = false;
                result.error = "Scene view camera not available.";
                return result;
            }

            // 如果指定了目标物体，需要延迟截图以等待相机更新
            if (!string.IsNullOrEmpty(targetPath) || targetInstanceId.HasValue)
            {
                var targetObject = FindTargetObject(targetPath, targetInstanceId);
                if (targetObject == null)
                {
                    result.success = false;
                    result.error = !string.IsNullOrEmpty(targetPath)
                        ? $"Target object not found at path: {targetPath}"
                        : $"Target object not found with instance_id: {targetInstanceId}";
                    return result;
                }

                // 登记意图：聚焦相机 + 等一帧截图 + 恢复状态，由 PendingActionQueue 执行
                if (!TryBeginCapturePath(filePath, out _))
                {
                    result.success = false;
                    result.error = "Another capture for this output_path is already in flight; wait for its task or choose another path.";
                    return result;
                }
                var taskId = TaskRegistry.Schedule("capture_screenshot");
                var payload = new SceneTargetPayload
                {
                    file_path = filePath,
                    target_path = targetPath,
                    target_instance_id = targetInstanceId ?? 0,
                    frame_before = MonotonicFrameCount(),
                };
                PendingActionQueue.Enqueue(taskId, KindSceneTargetScreenshot,
                    JsonConvert.SerializeObject(payload), PendingActionQueue.PolicyRerun,
                    "screenshot_scene_target finished");

                result.success = true;
                result.task_id = taskId;
                result.status = TaskRegistry.StatusWorking;
                result.completion_marker = $"task completed id={taskId}";
                result.file_path = filePath;
                result.message = "Screenshot is written asynchronously after the camera update; wait for " +
                                 $"task completed id={taskId} or query status --task-id.";
                return result;
            }

            // 无目标物体，直接截图
            return CaptureSceneImmediate(sceneView, camera, filePath);
        }

        [Serializable]
        private class SceneTargetPayload
        {
            public string file_path = "";
            public string? target_path;
            public int target_instance_id;
            /// <summary>请求时帧计数（NU-86：失焦冻结时 frame_before==frame_after 即"零帧出图"判据，随 marker 披露）。</summary>
            public long frame_before;

            // 域重载重跑支持:首轮聚焦前把用户原始相机状态存进载荷(局部变量活不过重载),
            // 重跑时先还原孤儿聚焦状态再重新走完整流程;has_original 为 false 表示首轮或已还原。
            // 注意:Vector3/Quaternion 不能直接做 JSON 载荷字段——Vector3.normalized 等属性
            // 返回自身类型,反射序列化无限递归(self-referencing loop),必须用 float 分量 DTO
            public bool has_original;
            public bool original_orthographic;
            public float original_size;
            public Vector3Data original_pivot = new();
            public QuaternionData original_rotation = new();
        }

        /// <summary>
        /// scene+target 截图执行器：聚焦目标 → 等一帧（SceneView 相机参数生效）→ 截图 → 恢复状态。
        /// 返回 true 直到续帧截图完成（Complete 在续帧里调用）。
        /// 域重载后按 PolicyRerun 重新入队:载荷里的原始相机状态先把上一轮的孤儿聚焦还原掉,
        /// 再重新聚焦重截——而不是把 SceneView 留在对焦状态 + 轮询方无终态。
        /// </summary>
        /// <summary>scene+target 的唯一终态口；旧 JSON marker 只在首次终态时输出。</summary>
        private static void CompleteSceneTarget(
            PendingActionQueue.PendingIntent intent, bool success, string filePath,
            string? error = null, string? errorType = null)
        {
            var first = TaskRegistry.Get(intent.id) == null;
            if (first) PendingActionQueue.Complete(intent.id);
            else first = TaskRegistry.Complete(intent.id,
                success ? TaskRegistry.StatusCompleted : TaskRegistry.StatusFailed,
                new { success, file_path = filePath, error }, errorType, error);
            EndCapturePath(filePath);
            if (!first) return;

            // NU-86：失焦冻结时 frame_before==frame_after 即"零帧出图"——画面可能是
            // 陈旧残影或不含仅靠 Update 提交的绘制；backend 让 Scene 路径与 Game 路径
            // 的 marker 元数据对齐（D8/D19）。frame_before 从 intent 载荷取（注册时刻）
            var scenePayload = JsonConvert.DeserializeObject<SceneTargetPayload>(intent.payloadJson ?? "{}");
            var marker = JsonConvert.SerializeObject(new
            {
                success,
                file_path = filePath,
                error,
                task_id = intent.id,
                backend = "scene_camera",
                frame_before = scenePayload?.frame_before ?? 0,
                frame_after = MonotonicFrameCount(),
            });
            Debug.Log($"[UnityUse] ===== screenshot_scene_target finished: {marker} =====");
        }

        private static bool ExecuteSceneTargetScreenshot(PendingActionQueue.PendingIntent intent)
        {
            var payload = JsonConvert.DeserializeObject<SceneTargetPayload>(intent.payloadJson ?? "{}");
            if (payload == null) return false;

            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                // 抛出而非 LogError+return:执行器异常路径会补发 abort marker,
                // 轮询方(get_logs --filter)才能拿到终态而不是无限等
                throw new InvalidOperationException("screenshot_scene_target: no active Scene view.");
            }

            // 域重载重跑:还原上一轮孤儿聚焦的相机状态(重跑本身会重新快照)
            if (payload.has_original)
            {
                try
                {
                    sceneView.orthographic = payload.original_orthographic;
                    sceneView.size = payload.original_size;
                    sceneView.pivot = payload.original_pivot.ToVector3();
                    sceneView.rotation = payload.original_rotation.ToQuaternion();
                    sceneView.Repaint();
                }
                catch { /* 还原尽力而为,不阻断重跑 */ }
                payload.has_original = false;
            }

            var camera = sceneView.camera;
            var target = FindTargetObject(payload.target_path,
                payload.target_instance_id != 0 ? payload.target_instance_id : null);
            if (target == null)
            {
                throw new InvalidOperationException(
                    "screenshot_scene_target: target not found (instance_id becomes invalid after a domain reload; use a path instead).");
            }

            // 保存原始相机状态(同时写入载荷,域重载后重跑据此还原)
            var originalOrthographic = camera.orthographic;
            var originalSize = sceneView.size;
            var originalPivot = sceneView.pivot;
            var originalRotation = sceneView.rotation;
            var originalTargetTexture = camera.targetTexture;

            payload.has_original = true;
            payload.original_orthographic = originalOrthographic;
            payload.original_size = originalSize;
            payload.original_pivot = Vector3Data.From(originalPivot);
            payload.original_rotation = QuaternionData.From(originalRotation);
            PendingActionQueue.UpdatePayload(intent.id, JsonConvert.SerializeObject(payload));

            // 调整相机对准目标
            FocusOnTarget(sceneView, target);

            var filePath = payload.file_path;
            // 等一帧让相机参数生效，再截图并恢复状态
            EditorApplication.update += CaptureNextFrame;
            return true;

            void CaptureNextFrame()
            {
                EditorApplication.update -= CaptureNextFrame;
                Exception? captureError = null;
                Exception? restoreError = null;
                try
                {
                    DoCapture(camera, filePath);
                }
                catch (Exception ex)
                {
                    captureError = ex;
                    Debug.LogError($"[UnityUse] screenshot_scene_target capture failed: {ex.Message}");
                }

                try
                {
                    // 恢复 Scene 视图状态；恢复失败同样是任务失败（相机被留在聚焦态）。
                    camera.targetTexture = originalTargetTexture;
                    sceneView.orthographic = originalOrthographic;
                    sceneView.size = originalSize;
                    sceneView.pivot = originalPivot;
                    sceneView.rotation = originalRotation;
                    sceneView.Repaint();
                }
                catch (Exception ex)
                {
                    restoreError = ex;
                    Debug.LogError($"[UnityUse] screenshot_scene_target restore failed: {ex.Message}");
                }

                var error = restoreError ?? captureError;
                CompleteSceneTarget(intent, error == null, filePath,
                    error?.Message, restoreError != null ? "restore_failed" : "capture_failed");
            }
        }

        /// <summary>
        /// 立即截图 Scene View
        /// </summary>
        private static ScreenshotResult CaptureSceneImmediate(SceneView sceneView, Camera camera, string filePath)
        {
            var result = new ScreenshotResult();

            // 保存原始相机状态
            var originalTargetTexture = camera.targetTexture;

            try
            {
                DoCapture(camera, filePath);
                result.success = true;
                result.file_path = filePath;
            }
            catch (Exception ex)
            {
                result.success = false;
                result.error = $"Screenshot failed: {ex.Message}";
            }
            finally
            {
                // 恢复 RenderTexture
                camera.targetTexture = originalTargetTexture;
            }

            return result;
        }

        /// <summary>
        /// 执行截图（分辨率取相机当前像素大小）
        /// </summary>
        private static void DoCapture(Camera camera, string filePath)
        {
            // -nographics 守卫（2026-10-24）：无图形设备时 Camera.Render() 是原生崩溃
            // （C# 的 catch(Exception) 挡不住，进程直接死）。抛托管异常，由场景捕获的
            // 调用方转成 result.error 报告给 agent。
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                throw new InvalidOperationException(
                    "capture unavailable: no graphics device (batchmode -nographics) — " +
                    "run headless with -WithGraphics, or capture from a GUI editor");
            }

            var width = Mathf.Max(camera.pixelWidth, 1);
            var height = Mathf.Max(camera.pixelHeight, 1);

            // 渲染到 RenderTexture
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            try
            {
                camera.targetTexture = rt;
                camera.Render();

                // 读取到 Texture2D
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                // 保存为 PNG
                var bytes = tex.EncodeToPNG();
                File.WriteAllBytes(filePath, bytes);

                // 清理 Texture2D
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                // 恢复 RenderTexture 状态
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// 查找目标物体
        /// </summary>
        private static GameObject? FindTargetObject(string? path, int? instanceId)
        {
            // 优先使用 instance_id
            if (instanceId.HasValue)
            {
                return ScenePathUtil.GetGameObjectById(instanceId.Value);
            }

            // 使用路径查找
            if (!string.IsNullOrEmpty(path))
            {
                return ScenePathUtil.GetGameObject(path!);
            }

            return null;
        }

        /// <summary>
        /// 调整相机对准目标物体
        /// </summary>
        private static void FocusOnTarget(SceneView sceneView, GameObject target)
        {
            var rectTransform = target.GetComponent<RectTransform>();
            var spriteRenderer = target.GetComponent<SpriteRenderer>();
            var canvas = target.GetComponentInParent<Canvas>();

            // 检测是否为 2D/UI 物体
            var is2DObject = rectTransform != null || spriteRenderer != null || canvas != null;

            // 计算包围盒
            var bounds = CalculateBounds(target);

            // 使用 Scene 视图相机的实际宽高比
            var screenshotAspect = sceneView.camera.aspect;

            if (is2DObject)
            {
                // 2D/UI：切换正交模式
                sceneView.orthographic = true;

                // 计算视口大小（使用截图宽高比）
                var orthoSize = CalculateOrthographicSize(bounds, screenshotAspect);
                sceneView.size = orthoSize;

                // 设置相机位置（正交模式下从正前方看）
                sceneView.pivot = bounds.center;
                sceneView.rotation = Quaternion.LookRotation(Vector3.forward);
            }
            else
            {
                // 3D 物体：透视模式
                sceneView.orthographic = false;

                // 计算相机距离：基于包围盒大小和 FOV
                var maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                var fov = sceneView.camera.fieldOfView * Mathf.Deg2Rad;

                // 我们希望物体占视口约 70%，留 30% 边距
                const float fillRatio = 0.9f;
                // distance = (物体大小 / 2) / tan(FOV / 2) / fillRatio
                var distance = (maxExtent / 2f) / Mathf.Tan(fov / 2f) / fillRatio;

                // 设置相机位置和旋转
                sceneView.pivot = bounds.center;
                sceneView.size = distance;
                // 保持当前旋转角度，只改变位置
            }

            // 强制重绘 Scene 视图
            sceneView.Repaint();
        }

        /// <summary>
        /// 计算物体的包围盒
        /// </summary>
        private static Bounds CalculateBounds(GameObject obj)
        {
            // 先尝试使用 Renderer（适用于 3D 物体）
            var renderers = obj.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var bounds = renderers[0].bounds;
                for (var i = 1; i < renderers.Length; i++)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
                return bounds;
            }

            // 对于 UI 物体，使用 RectTransform 计算包围盒
            var rectTransforms = obj.GetComponentsInChildren<RectTransform>();
            if (rectTransforms.Length > 0)
            {
                // 使用 Unity 内置方法计算 RectTransform 的本地包围盒
                var localBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(obj.transform);

                // 转换到世界空间（考虑 Canvas 缩放）
                var center = obj.transform.TransformPoint(localBounds.center);
                // size 需要乘以 lossyScale 来得到世界空间尺寸
                var scale = obj.transform.lossyScale;
                var worldSize = new Vector3(
                    localBounds.size.x * scale.x,
                    localBounds.size.y * scale.y,
                    localBounds.size.z * scale.z
                );

                return new Bounds(center, worldSize);
            }

            // 回退：使用 Transform 位置
            return new Bounds(obj.transform.position, Vector3.one);
        }

        /// <summary>
        /// 计算正交视口大小
        /// </summary>
        private static float CalculateOrthographicSize(Bounds bounds, float aspectRatio)
        {
            // orthographicSize 是视口高度的一半
            // 我们希望物体占视口约 70%，留 30% 边距
            const float fillRatio = 0.7f;

            var height = bounds.size.y;
            var width = bounds.size.x;

            // orthographicSize = (物体高度 / 2) / fillRatio
            var sizeBasedOnHeight = (height / 2f) / fillRatio;
            var sizeBasedOnWidth = (width / aspectRatio / 2f) / fillRatio;

            return Mathf.Max(sizeBasedOnHeight, sizeBasedOnWidth);
        }

        /// <summary>
        /// 获取项目 Temp 目录路径（与 Assets 平级）
        /// </summary>
        private static string GetProjectTempPath()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectRoot))
            {
                // 回退到系统临时目录
                return Application.temporaryCachePath;
            }
            return Path.Combine(projectRoot, "Temp");
        }

        /// <summary>
        /// 确定输出文件路径
        /// </summary>
        private static string DetermineOutputPath(string? outputPath, string view = "scene")
        {
            string directory;
            string fileName;
            var projectTempPath = GetProjectTempPath();

            if (!string.IsNullOrEmpty(outputPath))
            {
                // 如果是绝对路径，直接使用
                if (Path.IsPathRooted(outputPath))
                {
                    directory = Path.GetDirectoryName(outputPath) ?? projectTempPath;
                    fileName = Path.GetFileName(outputPath);
                }
                else
                {
                    // 相对路径，相对于项目根目录
                    var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? projectTempPath;
                    directory = Path.Combine(projectRoot, Path.GetDirectoryName(outputPath) ?? "");
                    fileName = Path.GetFileName(outputPath);
                }

                // 确保目录存在
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            else
            {
                // 默认使用项目 Temp 目录
                directory = projectTempPath;
                fileName = GenerateTimestampFileName(view);

                // 确保 Temp 目录存在
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }

            // 确保文件名有 .png 扩展名
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".png";
            }

            return Path.Combine(directory, fileName);
        }

        /// <summary>
        /// 生成时间戳文件名
        /// </summary>
        private static string GenerateTimestampFileName(string view = "scene")
        {
            var prefix = view == "game" ? "game_screenshot" : "scene_screenshot";
            return $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
        }
    }

    #region Parameter and Result Classes

    [Serializable]
    internal class ScreenshotParams
    {
        public string? target_path;
        public int? target_instance_id;
        public string? output_path;
        public string? view; // "scene" or "game"
        /// <summary>网格标注间距（像素，view=game 专属；默认 100）。</summary>
        public int? grid;
        /// <summary>十字线校验环坐标（屏幕像素，左下原点）。</summary>
        public float? at_x;
        public float? at_y;
    }

    [Serializable]
    internal class ScreenshotResult
    {
        public bool success;
        public string task_id = "";
        public string status = "";
        public string completion_marker = "";
        public string? file_path;
        public string? error;
        /// <summary>
        /// 异步截图时的提示信息（文件在帧末才写盘，需稍候再读取）
        /// </summary>
        public string? message;
        /// <summary>截图时 Game View 分辨率 [w,h]（grounding 上下文）。</summary>
        public int[]? screen_size;
        /// <summary>
        /// 请求时刻的帧计数（Time.renderedFrameCount，编辑/播放两模式单调）。
        /// staleness 基准：完成日志的 frame_after 应大于它；两次捕获的 frame 相等说明帧没变（2026-10-08 陈旧帧修复）
        /// </summary>
        public long frame_before;
        /// <summary>请求时刻是否处于 play+paused。</summary>
        public bool paused;
        /// <summary>
        /// 捕获时是否自动解除了暂停（结果披露）：暂停下 GameView 无法重渲出新帧（repaint 只得陈旧像素），
        /// 捕获前解除暂停、落盘后恢复——捕获窗口内模拟时间前进了，依赖帧计数的验证需知悉。
        /// </summary>
        public bool unpaused;
    }

    #endregion
}
