#nullable enable
using UnityUse.Editor.Commands;
using UnityUse.Editor.Utils;
using UnityUse.Usl;
using UnityEditor;
using System;
using System.IO;
using System.Linq;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace UnityUse.Usl.Editor
{
    /// <summary>
    /// UIS 编辑态宿主与编辑器接线：
    /// - EditorApplication.update 驱动调度器（仅编辑态；播放态由 UslSchedulerHost 驱动，双宿主互斥）
    /// - pause_on_finish：时间线 drain 完 → isPaused（"世界只在脚本驱动期间前进"，§8）
    /// - pauseStateChanged：外部（用户手动）暂停运行中的脚本 → 异常终止
    /// - 域重载：SessionState 标记 + PendingActionQueue 意图——重载后合成 aborted/domain_reload 终态 + marker 日志
    /// </summary>
    [InitializeOnLoad]
    internal static class UslEditorHost
    {
        private const string KindUsl = "usl";
        private const string MarkerName = "usl finished";
        private const string WasRunningKey = "UnityUse.USL.WasRunning";
        internal const string PendingPlayStartKey = "UnityUse.InputRecorder.PendingPlayStart";
        private const string LastPathKey = "UnityUse.USL.LastPath";
        private const string LastTaskIdKey = "UnityUse.USL.LastTaskId";

        // 录制域重载恢复（对照 WasRunningKey 模式）：SessionState 标记 + 周期部分转储。
        // 录制状态全在静态单例，播放中脚本重编译（Recompile And Continue Playing）触发域重载
        // 后归零——无此机制则整段录制静默丢失。恢复粒度 = 最近一次周期转储（~1s）。
        private const string RecorderActiveKey = "UnityUse.USL.RecorderWasActive";
        private const string FlushFileName = "UslRecorder_partial.usl";
        private const double FlushIntervalSec = 1.0;

        // 面板 "Enter Play Mode & Replay" 组合宏的延迟回放意图（与 PendingPlayStartKey 同款模式）
        public const string PendingReplayKey = "UnityUse.InputRecorder.PendingReplayPath";

        private static bool _wePaused;
        private static string? _pendingIntentId;
        private static bool _recorderWasActive;
        private static double _lastRecorderFlushAt;

        static UslEditorHost()
        {
            // 域重载后合成终态（status 不凭空消失，§5.5）
            if (SessionState.GetBool(WasRunningKey, false))
            {
                UslScheduler.Instance.SynthesizeDomainReloadTerminal(
                    SessionState.GetString(LastPathKey, null),
                    SessionState.GetString(LastTaskIdKey, null));
                SessionState.EraseBool(WasRunningKey);
                SessionState.EraseString(LastPathKey);
                SessionState.EraseString(LastTaskIdKey);
            }

            // 域重载前在录制 → 转储文件捞回到输出目录（重载后静态状态已归零，文件是唯一幸存者）
            if (SessionState.GetBool(RecorderActiveKey, false))
            {
                SessionState.EraseBool(RecorderActiveKey);
                RecoverInterruptedRecording();
                _recorderWasActive = false;
            }

            PendingActionQueue.RegisterExecutor(KindUsl, intent => ExecutePendingIntent(intent));

            EditorApplication.update += () =>
            {
                if (!Application.isPlaying)
                    UslScheduler.Instance.Tick();
                TickDeferredReplay();
                PollRecorderRecoveryState();
            };

            EditorApplication.pauseStateChanged += state =>
            {
                if (state == PauseState.Paused && UslScheduler.Instance.IsRunning && !_wePaused)
                {
                    Debug.LogWarning("[USL] external pause detected while script running — aborting script (paused player loop starves the scheduler)");
                    UslScheduler.Instance.RequestAbort();
                }
                if (state == PauseState.Unpaused)
                    _wePaused = false;
            };

            // 订阅 Runtime 钩子（Runtime 程序集不能反向引用 Editor 程序集，依赖在此接通）
            UslEditorHooks.ScriptStarting = () =>
            {
                if (Application.isPlaying && EditorApplication.isPaused)
                {
                    EditorApplication.isPaused = false;
                    _wePaused = false;
                }
            };
            UslEditorHooks.ScriptStarted = OnScriptStarted;
            UslEditorHooks.ScriptFinished = OnScriptFinished;

            UslEditorHooks.GetRecorderSettings = () => UslRecorderSettings.ToGeneralization();
            UslEditorHooks.GetRecorderOutputDir = () => UslRecorderSettings.OutputDir;
            UslEditorHooks.GetDefaultBackend = () => UslRecorderSettings.DefaultBackend;
            UslEditorHooks.GetMaxDurationSec = () => UslSettings.MaxDurationSec;
            UslEditorHooks.GetMaxEvents = () => UslSettings.MaxEvents;

            // 动作动词执行入口（2026-10 批次）：实现镜像 TriggerRuleActions（Editor/Utils，
            // 规则引擎的动作执行器是这套语义的原型）
            UslEditorHooks.RunEditorAction = RunEditorAction;

            // 录制器的 Play 联动（常驻宿主——面板关闭时延迟启动与退出自动保存仍生效；
            // 面板实例字段不跨域重载，意图走 SessionState）
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredPlayMode)
                {
                    // Enter Play Mode Options "Reload Domain: Off" 时，编辑态提交的脚本随静态
                    // 调度器实例直接进 Play：编辑宿主因 isPlaying 停摆、播放宿主因提交时未在
                    // 播放态而未建——两头都不 Tick，脚本永久卡死。进 Play 即补建播放宿主。
                    if (UslScheduler.Instance.IsRunning)
                        UslSchedulerHost.Ensure();

                    if (SessionState.GetBool(PendingPlayStartKey, false))
                    {
                        SessionState.EraseBool(PendingPlayStartKey);
                        SessionState.EraseString(PendingReplayKey);   // 录制/回放意图互斥：别录进合成输入
                        var err = UslRecorder.Instance.Start(UslRecorderSettings.ToGeneralization());
                        if (err != null) Debug.LogWarning($"[Recorder] {err}");
                    }
                    else if (ConsumePendingReplay() is { } replayPath)
                    {
                        // 面板组合宏：进 Play 后提交回放——但不在本回调里同步提交（暖机窗口，
                        // 见 PlayStartGraceSec 注释），经 update 时间戳延迟到期触发
                        DeferReplay(replayPath, PlayStartGraceSec);
                    }
                }
                else if (change == PlayModeStateChange.ExitingPlayMode)
                {
                    // 播放态提交的脚本生命周期绑定 Play 会话（UISUsl.md §13）：
                    // 默认退出 Play 不触发域重载——静态调度器携后端幸存，编辑宿主恢复
                    // Tick 后脚本会在编辑态继续对场景派发输入（直到误导性 timeout/step_failed）。
                    // 终止在下一帧边界生效（Tick 见 _abortRequested → Terminate(aborted)
                    // + ReleaseAllHeld）；编辑态提交的脚本（submitted_in_play=false）不受影响
                    var snap = UslScheduler.Instance.Snapshot;
                    if (snap.submitted_in_play && UslScheduler.Instance.IsRunning)
                        UslScheduler.Instance.RequestAbort();

                    UslRecorder.Instance.NotifyExitingPlay();
                    // 正常退出已 Stop 保存：就绪清掉恢复标记——否则退出引发的域重载后，
                    // static ctor 会把过时的周期转储再捞一份 recovered_*.usl
                    SessionState.EraseBool(RecorderActiveKey);
                    _recorderWasActive = false;
                    TryDeleteFlushFile();
                }
                else if (change == PlayModeStateChange.EnteredEditMode)
                {
                    // Play & Record / Play & Replay 的延迟意图：进 Play 失败（编译错误挡下/取消
                    // 进入）时键会残留——之后任意一次成功进 Play 会意外自动触发。回到编辑态即清。
                    // 正常路径的键已在 EnteredPlayMode 消费，此处只清残留（幂等）。
                    SessionState.EraseBool(PendingPlayStartKey);
                    SessionState.EraseString(PendingReplayKey);
                }
            };

            // 热键组合过滤同步：读 ShortcutManager 实际绑定（用户改键后过滤跟随）
            SyncHotkeyFilter();
            ShortcutManager.instance.shortcutBindingChanged += _ => SyncHotkeyFilter();
        }

        /// <summary>把 Toggle Input Recording 的实际绑定（含修饰键）喂给录制器做采样过滤。</summary>
        private static void SyncHotkeyFilter()
        {
            try
            {
                var binding = ShortcutManager.instance.GetShortcutBinding("NovaUnityUse/Toggle Input Recording");
                // API：keyCombinationSequence 是和弦序列；取末个组合做采样过滤（单组合绑定的常态；
                // 和弦绑定的前缀键仍会入录——已知边界，v1 不处理）
                var combo = binding.keyCombinationSequence?.LastOrDefault() ?? default;
                if (combo.keyCode == KeyCode.None)
                {
                    UslRecorder.Instance.SetHotkeyFilter(null);
                    return;
                }
                var keys = new System.Collections.Generic.List<string>();
                var mods = combo.modifiers;
                if ((mods & ShortcutModifiers.Alt) != 0) keys.Add("LeftAlt");
                if ((mods & ShortcutModifiers.Shift) != 0) keys.Add("LeftShift");
                if ((mods & ShortcutModifiers.Control) != 0
                    || (mods & ShortcutModifiers.Action) != 0) keys.Add("LeftCtrl");
                keys.Add(combo.keyCode.ToString());
                UslRecorder.Instance.SetHotkeyFilter(keys.ToArray());
            }
            catch
            {
                UslRecorder.Instance.SetHotkeyFilter(null);
            }
        }

        // ── PAQ 执行器（P1-A 修复后的 keepPending 契约） ──

        /// <summary>
        /// 取出并清除 "Enter Play Mode &amp; Replay" 的待回放路径（SessionState 意图，
        /// 无则返回 null）。测试直调验证状态机；EnteredPlayMode 消费。
        /// </summary>
        public static string? ConsumePendingReplay()
        {
            var path = SessionState.GetString(PendingReplayKey, "");
            if (string.IsNullOrEmpty(path)) return null;
            SessionState.EraseString(PendingReplayKey);
            return path;
        }

        // ── 组合宏回放的延迟提交（输入模块暖机缓冲；静态字段——域重载即弃，见注释） ──

        /// <summary>
        /// 进 Play 后的输入模块暖机窗口（秒）：模块处理首个输入更新前，虚拟设备的 down/up
        /// 会在其首个处理窗口内合并、onClick 不触发。1s——冷启动（刚编译完的首次进 Play、
        /// 重场景）会超过 0.5s，余量上限不可测，取宽不取窄。面板直回放与组合宏共用。
        /// </summary>
        public const double PlayStartGraceSec = 1.0;
        private static string? _deferredReplayPath;
        private static double _deferredReplayAt;

        /// <summary>延迟提交回放：到期由 update 时钟触发（组合宏进 Play 后 / 面板在暖机窗口内直回放）。</summary>
        public static void DeferReplay(string path, double delaySec)
        {
            _deferredReplayPath = path;
            _deferredReplayAt = EditorApplication.timeSinceStartup + delaySec;
        }

        private static void TickDeferredReplay()
        {
            if (_deferredReplayPath == null || EditorApplication.timeSinceStartup < _deferredReplayAt) return;
            var path = _deferredReplayPath;
            _deferredReplayPath = null;

            // 缓冲窗口内退出了 Play（组合宏被取消）：编辑态提交会脱离"回放测试"语境，弃单
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[Replay] play mode exited before the deferred replay started — replay dropped");
                return;
            }
            var result = UslCommands.ReplayScript(path, pauseOnFinish: false);
            if (result is { success: false })
                Debug.LogWarning($"[Replay] {result.error}");
        }


        /// <summary>
        /// PAQ 执行器契约：脚本运行中 = keepPending（意图留队镜像进 SessionState，
        /// 域重载后由 abort-marker 恢复矩阵发 "usl finished" marker；
        /// 正常/失败收尾由 OnScriptFinished 的 Complete 完成）。
        /// 不在跑 = 同步完成（快脚本先于 PAQ 分发自然结束——此时 OnScriptFinished 已
        /// Complete 移除意图，这里只作兜底，不合成任何终态）。
        /// 旧实现无条件 return false 且当场合成终态：意图在提交后一帧内被移出恢复矩阵，
        /// 脚本运行中发生域重载时 marker 永不出现——而 run 响应承诺了 marker 轮询路径。
        /// </summary>
        public static bool ExecutePendingIntent(PendingActionQueue.PendingIntent intent)
            => UslScheduler.Instance.IsRunning;

        // ── 录制域重载恢复（PollRecorderRecoveryState 驱动标记与周期转储） ──

        /// <summary>
        /// 轮询录制器激活态（属性访问，editor update 每帧零成本）：翻转时维护 SessionState
        /// 标记；录制中每 ~1s 非侵入式部分转储（DumpPartial 不 flush 挂起状态）。
        /// 覆盖全部启停入口（命令/热键/面板/Play 联动自动启动）。
        /// </summary>
        private static void PollRecorderRecoveryState()
        {
            var active = UslRecorder.Instance.IsActive;
            if (active != _recorderWasActive)
            {
                _recorderWasActive = active;
                if (active)
                    SessionState.SetBool(RecorderActiveKey, true);
                else
                {
                    SessionState.EraseBool(RecorderActiveKey);
                    TryDeleteFlushFile();
                }
                return;   // 状态翻转帧不转储
            }
            if (!active) return;
            if (EditorApplication.timeSinceStartup - _lastRecorderFlushAt < FlushIntervalSec) return;
            _lastRecorderFlushAt = EditorApplication.timeSinceStartup;

            var partial = UslRecorder.Instance.DumpPartial();
            if (partial == null) return;
            try { File.WriteAllText(FlushFilePath(), partial); }
            catch (Exception ex) { Debug.LogWarning($"[Recorder] periodic flush failed: {ex.Message}"); }
        }

        private static string FlushFilePath() => Path.Combine(Application.temporaryCachePath, FlushFileName);

        private static void TryDeleteFlushFile()
        {
            try { if (File.Exists(FlushFilePath())) File.Delete(FlushFilePath()); }
            catch { /* 转储文件清理失败不影响任何主流程 */ }
        }

        /// <summary>域重载后恢复：转储文件 → 录制输出目录（recovered_ 前缀，注明中断与粒度）。</summary>
        private static void RecoverInterruptedRecording()
        {
            try
            {
                var flushPath = FlushFilePath();
                if (!File.Exists(flushPath)) return;
                var script = File.ReadAllText(flushPath);

                var dir = UslRecorderSettings.OutputDir;
                if (!Path.IsPathRooted(dir))
                    dir = Path.Combine(Path.GetDirectoryName(Application.dataPath)!, dir);
                Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, $"recovered_{DateTime.Now:yyyyMMdd_HHmmss}.usl");
                File.WriteAllText(target,
                    script.TrimEnd() + "\n// ── interrupted by domain reload (script recompile during play); " +
                    "recovered to last periodic flush (~1s granularity) ──\n");
                Debug.LogWarning($"[Recorder] recording interrupted by domain reload; partial script recovered -> {target}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Recorder] recovery of interrupted recording failed: {ex.Message}");
            }
            TryDeleteFlushFile();
        }

        // ── 动作动词执行器（UslEditorHooks.RunEditorAction 的接线端；实现镜像 TriggerRuleActions） ──

        private static UslResult RunEditorAction(string verb, object?[] args)
        {
            try
            {
                switch (verb)
                {
                    case "pause_editor":
                    {
                        // 脚本自暂停：必须先置 _wePaused 再暂停，否则 pauseStateChanged 的
                        // 外部暂停守卫会把运行中的脚本当场 abort（冻结 player loop 饿死调度器）
                        var target = args.Length > 0 && args[0] is bool b ? b : true;
                        _wePaused = target;
                        EditorApplication.isPaused = target;
                        return UslResult.Ok();
                    }

                    case "stop_play":
                        // 脚本生命周期绑定 Play 会话（§13）：动词执行后本脚本由 ExitingPlayMode
                        // 裁决按 aborted 收尾——设计行为，不是动词失败
                        EditorApplication.isPlaying = false;
                        return UslResult.Ok();

                    case "profiler_record":
                    {
                        var sessionFile = args.Length > 0 ? args[0] as string : null;
                        if (!string.IsNullOrEmpty(sessionFile))
                        {
                            var path = sessionFile!;
                            if (!Path.IsPathRooted(path))
                                path = Path.Combine(Path.GetDirectoryName(Application.dataPath)!, path);
                            if (!ProfilerDriverAdapter.TryStartSessionRecording(path))
                                return UslResult.Fail($"profiler session start failed for '{path}' — falling back to in-memory buffer is NOT automatic here; check the path/Profiler window");
                        }
                        else
                        {
                            ProfilerDriverAdapter.SetRecordingEnabled(true);
                        }
                        return UslResult.Ok();
                    }

                    case "profiler_stop":
                        ProfilerDriverAdapter.StopRecording();
                        return UslResult.Ok();

                    case "screenshot":
                    {
                        // 薄封装 ScreenshotCommands（默认 game 视图；输出路径可选）。
                        // Game 视图异步帧末落盘——脚本里跟一句 wait 10f 再读文件
                        var outputPath = args.Length > 0 ? args[0] as string : null;
                        var json = outputPath != null
                            ? $"{{\"view\":\"game\",\"output_path\":\"{outputPath.Replace("\\", "\\\\")}\"}}"
                            : "{\"view\":\"game\"}";
                        var result = ScreenshotCommands.CaptureScreenshot(json);
                        if (!result.success)
                            return UslResult.Fail(result.error ?? "screenshot failed");
                        // NU-137：动词回执进快照 note——此前只回 Ok，agent 拿不到捕获任务号，
                        // backend/帧号回执（在捕获任务的终态 marker 里）无从取回比对
                        var detail = $"screenshot -> {result.file_path} (capture task {result.task_id}; " +
                                     "backend/frame receipt: status --task-id " + result.task_id + ")";
                        return UslResult.Ok(detail: detail);
                    }

                    default:
                        return UslResult.Fail($"unknown editor action verb '{verb}'");
                }
            }
            catch (Exception ex)
            {
                return UslResult.Fail($"{verb} threw: {ex.Message}");
            }
        }

        private static void OnScriptStarted(string? scriptPath, string? taskId)
        {
            SessionState.SetBool(WasRunningKey, true);
            if (!string.IsNullOrEmpty(scriptPath)) SessionState.SetString(LastPathKey, scriptPath!);
            var intentId = !string.IsNullOrEmpty(taskId) ? taskId! :
                PendingActionQueue.Enqueue(KindUsl, scriptPath, PendingActionQueue.PolicyAbortMarker, MarkerName);
            if (!string.IsNullOrEmpty(taskId))
            {
                SessionState.SetString(LastTaskIdKey, taskId!);
                intentId = PendingActionQueue.Enqueue(intentId, KindUsl, scriptPath,
                    PendingActionQueue.PolicyAbortMarker, MarkerName);
            }
            _pendingIntentId = intentId;
        }

        private static void OnScriptFinished(UslRunSnapshot snapshot, bool pauseOnFinish)
        {
            if (_pendingIntentId != null)
            {
                PendingActionQueue.Complete(_pendingIntentId);
                _pendingIntentId = null;
            }
            SessionState.EraseBool(WasRunningKey);
            SessionState.EraseString(LastPathKey);
            SessionState.EraseString(LastTaskIdKey);

            // 顺序不变式（§8）：时间线 drain 完 → 再暂停；绝不反过来
            if (pauseOnFinish && Application.isPlaying && snapshot.status != "running")
            {
                _wePaused = true;
                EditorApplication.isPaused = true;
            }
        }
    }
}
