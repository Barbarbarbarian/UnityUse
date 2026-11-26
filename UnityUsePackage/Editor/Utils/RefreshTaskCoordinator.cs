#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Tasks;
using Debug = UnityEngine.Debug;

namespace UnityUse.Editor.Utils
{
    /// <summary>
    /// refresh_assets 的跨帧/跨域续办器。PAQ 保存内部状态，TaskRegistry 保存公开真值；
    /// compilationFinished 不是完成，成功 reload 后必须重新采集 post-state。
    /// </summary>
    [InitializeOnLoad]
    internal static class RefreshTaskCoordinator
    {
        private const string PhaseImport = "import";
        private const string PhaseCompile = "compile";
        private const string PhaseReload = "reload";
        private const string PhaseWaitingForEdit = "waiting_for_edit";
        private const string NoOpStreakKey = "UnityUse.Refresh.NoOpStreak";
        private static readonly TimeSpan NoCompileQuietAfter = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan NoReloadQuietAfter = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan StallTimeoutAfter = TimeSpan.FromSeconds(120);
        private static bool _recovered;
        internal static bool? PlayingOverrideForTest;
        internal static bool? PlayingOrWillChangeOverrideForTest;
        public static Action? ImportOverrideForTest;

        [Serializable]
        private sealed class RefreshTaskState
        {
            public string preState = "";
            public string playModeBefore = "edit";
            public string playModeAction = "none";
            public bool exitRequested;
            public string exitRequestedUtc = "";
            public bool compileFinished;
            public bool reloadExpected;
            public bool unexpectedReload;
            public bool recoveredAfterReload;
            public string compileRequestedUtc = "";
            public string compileFinishedUtc = "";
            public string reloadStartedUtc = "";
            public long importMs;
            public long compileMs;
        }

        [Serializable]
        private sealed class RefreshTaskResult
        {
            public string reason = "";
            public RefreshCompileNote.ScriptCompileVerdict script_compile = new();
            public string play_mode_before = "edit";
            public string play_mode_action = "none";
            public string play_mode_after = "edit";
            public bool will_resume;
            public long import_ms;
            public long compile_ms;
            public long reload_ms;
        }

        static RefreshTaskCoordinator()
        {
            if (SessionInfo.IsSubprocess()) return;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        internal static string CreatePayload(string? preState, string playModeBefore) =>
            JsonConvert.SerializeObject(new RefreshTaskState
            {
                preState = preState ?? "",
                playModeBefore = playModeBefore,
                playModeAction = playModeBefore == "playing" ? "stop_for_refresh" : "none",
            });

        internal static bool Execute(PendingActionQueue.PendingIntent intent)
        {
            var taskId = intent.id;
            var state = ReadState(intent);
            try
            {
                if (ContinueStopForRefresh(taskId, state)) return true;

                TaskRegistry.SetPhase(taskId, PhaseImport);
                Debug.Log($"[UnityUse] ===== {SceneCommands.MarkerRefreshTriggered} id={taskId} @ {DateTime.Now:o} =====");

                var importSw = Stopwatch.StartNew();
                if (ImportOverrideForTest != null) ImportOverrideForTest();
                else AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                state.importMs = importSw.ElapsedMilliseconds;
                var importSanity = state.importMs > 60000 ? " (measurement may span a suspend gap)" : "";
                Debug.Log($"[UnityUse] refresh import completed in {state.importMs}ms id={taskId}{importSanity} — compile requested next");

                state.compileRequestedUtc = UtcNow().ToString("o");
                Save(taskId, state);
                TaskRegistry.SetPhase(taskId, PhaseCompile);
                EditorCompileGate.MarkRequested(taskId);
                RefreshStallWatchdog.Arm(taskId);
                CompilationPipeline.RequestScriptCompilation();
                return true;
            }
            catch (Exception ex)
            {
                var verdict = SafeVerdict();
                Complete(taskId, state, TaskRegistry.StatusFailed, "refresh_failed",
                    verdict, ex.Message, "refresh_failed");
                return false;
            }
        }

        internal static void OnCompilationFinished(IReadOnlyCollection<string> taskIds)
        {
            foreach (var taskId in taskIds)
            {
                var record = TaskRegistry.Get(taskId);
                var intent = PendingActionQueue.GetIntent(taskId);
                if (record == null || record.status != TaskRegistry.StatusWorking || intent == null) continue;

                var state = ReadState(intent);
                state.compileFinished = true;
                state.compileFinishedUtc = UtcNow().ToString("o");
                state.compileMs = ElapsedMs(state.compileRequestedUtc, state.compileFinishedUtc);
                RefreshStallWatchdog.Disarm(taskId);

                var verdict = SafeVerdict();
                if (verdict.state == RefreshCompileNote.StateFailed)
                {
                    Complete(taskId, state, TaskRegistry.StatusFailed, "compile_failed",
                        verdict, verdict.first_error, "compile_failed");
                    continue;
                }

                state.reloadExpected = true;
                Save(taskId, state);
                TaskRegistry.SetPhase(taskId, PhaseReload);
            }
        }

        /// <summary>PAQ 恢复 intent 后、任何 queued executor 分发前调用。</summary>
        internal static void BeforePendingTick()
        {
            if (!_recovered)
            {
                _recovered = true;
                RecoverStartedTasks();
            }

            foreach (var record in ActiveRefreshTasks())
            {
                var intent = PendingActionQueue.GetIntent(record.task_id);
                if (intent == null || intent.status != PendingActionQueue.StatusStarted) continue;
                TickStarted(record.task_id, ReadState(intent));
            }
        }

        private static void RecoverStartedTasks()
        {
            foreach (var record in ActiveRefreshTasks())
            {
                var intent = PendingActionQueue.GetIntent(record.task_id);
                if (intent == null || intent.status != PendingActionQueue.StatusStarted) continue;
                var state = ReadState(intent);

                if (state.compileFinished && state.reloadExpected && !state.unexpectedReload)
                {
                    state.recoveredAfterReload = true;
                    Save(record.task_id, state);
                    FinalizeAfterReload(record.task_id, state);
                }
                else if (state.playModeAction == "stop_for_refresh" && state.exitRequested)
                {
                    // 等待退出期间的 reload 不清算为失败；稳定状态由 TickStarted 继续判断。
                    if (IsPlaying && !IsPlayingOrWillChange)
                    {
                        var verdict = SafeVerdict();
                        Complete(record.task_id, state, TaskRegistry.StatusFailed, "stop_play_failed",
                            verdict, "Play mode did not exit before its domain reload completed.", "stop_play_failed");
                    }
                }
                else
                {
                    var verdict = SafeVerdict();
                    Complete(record.task_id, state, TaskRegistry.StatusFailed, "domain_reload",
                        verdict, "Refresh was interrupted by domain reload before compilation completed.", "domain_reload");
                }
            }
        }

        /// <summary>退出 Play 是一个独立、可持久化阶段；稳定回到 Edit 前绝不 import。</summary>
        private static bool ContinueStopForRefresh(string taskId, RefreshTaskState state)
        {
            if (state.playModeAction != "stop_for_refresh") return false;
            if (!IsPlaying && !IsPlayingOrWillChange)
                return false;

            if (!state.exitRequested)
            {
                state.exitRequested = true;
                state.exitRequestedUtc = UtcNow().ToString("o");
                Save(taskId, state);
                TaskRegistry.SetPhase(taskId, PhaseWaitingForEdit);
                EditorApplication.isPlaying = false;
            }

            if (Elapsed(state.exitRequestedUtc) >= StallTimeoutAfter)
            {
                var verdict = SafeVerdict();
                Complete(taskId, state, TaskRegistry.StatusFailed, "stop_play_timeout",
                    verdict, "Timed out waiting for the editor to leave Play mode before refresh.", "stop_play_timeout");
            }
            return true;
        }

        private static void TickStarted(string taskId, RefreshTaskState state)
        {
            if (state.recoveredAfterReload) return;
            if (ContinueStopForRefresh(taskId, state)) return;

            // Execute 首轮只发出退出请求；稳定 Edit 后由 Tick 从持久化状态续进 import。
            if (state.playModeAction == "stop_for_refresh" && state.exitRequested &&
                state.compileRequestedUtc.Length == 0)
            {
                var intent = PendingActionQueue.GetIntent(taskId);
                if (intent != null) Execute(intent);
                return;
            }

            if (state.compileFinished)
            {
                if (Elapsed(state.compileFinishedUtc) < NoReloadQuietAfter ||
                    EditorBusy) return;

                // 部分 Unity 管线在 compilationFinished 后不做 reload；确认 DLL 已干净后允许同域收口。
                var verdict = SafeVerdict();
                if (verdict.state == RefreshCompileNote.StateUpToDate)
                {
                    Complete(taskId, state, TaskRegistry.StatusCompleted, "no_reload", verdict);
                }
                else if (verdict.state == RefreshCompileNote.StateFailed)
                {
                    Complete(taskId, state, TaskRegistry.StatusFailed, "compile_failed",
                        verdict, verdict.first_error, "compile_failed");
                }
                else if (Elapsed(state.compileFinishedUtc) >= StallTimeoutAfter)
                {
                    Complete(taskId, state, TaskRegistry.StatusFailed, "timeout",
                        verdict, "Post-compile state did not settle within 120s.", "timeout");
                }
                return;
            }

            if (state.compileRequestedUtc.Length == 0) return;
            var requestAge = Elapsed(state.compileRequestedUtc);
            if (requestAge < NoCompileQuietAfter || EditorBusy) return;

            var post = SafeVerdict();
            if (post.state == RefreshCompileNote.StateFailed)
            {
                Complete(taskId, state, TaskRegistry.StatusFailed, "compile_failed",
                    post, post.first_error, "compile_failed");
                return;
            }
            if (post.state == RefreshCompileNote.StateUpToDate)
            {
                Complete(taskId, state, TaskRegistry.StatusCompleted, "no_compile", post);
                return;
            }
            if (requestAge >= StallTimeoutAfter)
            {
                Complete(taskId, state, TaskRegistry.StatusFailed, "timeout",
                    post, "Compilation was requested but did not start within 120s.", "timeout");
            }
        }

        private static void OnBeforeAssemblyReload()
        {
            foreach (var record in ActiveRefreshTasks())
            {
                var intent = PendingActionQueue.GetIntent(record.task_id);
                if (intent == null || intent.status != PendingActionQueue.StatusStarted) continue;
                var state = ReadState(intent);
                if (state.compileFinished && state.reloadExpected)
                    state.reloadStartedUtc = UtcNow().ToString("o");
                else if (state.playModeAction == "stop_for_refresh" && state.exitRequested)
                {
                    // 退出 Play 自己引发的 reload 是预期路径，续办 waiting_for_edit，而非失败。
                }
                else
                    state.unexpectedReload = true;
                Save(record.task_id, state);
            }
        }

        private static void FinalizeAfterReload(string taskId, RefreshTaskState state)
        {
            var verdict = SafeVerdict();
            var reloadMs = ElapsedMs(state.reloadStartedUtc, UtcNow().ToString("o"));
            if (reloadMs >= 0)
                Debug.Log($"[UnityUse] domain reload completed in {reloadMs}ms id={taskId}");

            if (verdict.state == RefreshCompileNote.StateUpToDate)
                Complete(taskId, state, TaskRegistry.StatusCompleted, "reloaded", verdict, reloadMs: reloadMs);
            else if (verdict.state == RefreshCompileNote.StateFailed)
                Complete(taskId, state, TaskRegistry.StatusFailed, "compile_failed",
                    verdict, verdict.first_error, "compile_failed", reloadMs);
            else
                Complete(taskId, state, TaskRegistry.StatusFailed, "post_reload_stale",
                    verdict, PostReloadStaleMessage(verdict), "post_reload_stale", reloadMs);
        }

        /// <summary>
        /// 编译后仍 stale 的错误文案。旧文案 "Sources remain newer than compiled dlls" 读起来像编译没
        /// 生效，曾把 agent 推进 touch 死循环（2026-11-05 BioMed）。窗口台账下，本次构建后仍 stale 只能是
        /// 编译起点之后落盘的编辑：raced 点名，其余归因编译/重载期间保存——动作唯一：再 refresh。
        /// </summary>
        internal static string PostReloadStaleMessage(RefreshCompileNote.ScriptCompileVerdict verdict) =>
            verdict.raced_assemblies.Count > 0
                ? $"A source was saved while this refresh was compiling (raced: {string.Join(", ", verdict.raced_assemblies)}); " +
                  "the compile read the old content, so the dll lacks that edit. Refresh again."
                : "Sources are still newer than this refresh's compile — most likely saved during the compile or the " +
                  "domain reload. Refresh again.";

        private static void Complete(
            string taskId,
            RefreshTaskState state,
            string status,
            string reason,
            RefreshCompileNote.ScriptCompileVerdict verdict,
            string? errorMessage = null,
            string? errorType = null,
            long reloadMs = -1)
        {
            var existing = TaskRegistry.Get(taskId);
            if (existing == null || existing.status != TaskRegistry.StatusWorking) return;

            EditorCompileGate.ClearRequest(taskId);
            RefreshStallWatchdog.Disarm(taskId);

            // ILPP 等项目即使无可编译也会 reload：只有 pre/post 都 up_to_date 才是空刷；
            // 真实编译（pre stale/never/failed）必须清零，不能靠 reason=reloaded 区分。
            if (status == TaskRegistry.StatusCompleted &&
                verdict.state == RefreshCompileNote.StateUpToDate &&
                state.preState == RefreshCompileNote.StateUpToDate)
            {
                var streak = SessionState.GetInt(NoOpStreakKey, 0) + 1;
                SessionState.SetInt(NoOpStreakKey, streak);
                verdict.note += RefreshCompileNote.NoOpPointer(streak);
            }
            else
            {
                SessionState.SetInt(NoOpStreakKey, 0);
            }

            var result = new RefreshTaskResult
            {
                reason = reason,
                script_compile = verdict,
                play_mode_before = state.playModeBefore,
                play_mode_action = state.playModeAction,
                play_mode_after = IsPlaying ? "playing" : "edit",
                will_resume = false,
                import_ms = state.importMs,
                compile_ms = state.compileMs,
                reload_ms = reloadMs,
            };
            TaskRegistry.Complete(taskId, status, result, errorType, errorMessage);
        }

        private static List<TaskRecord> ActiveRefreshTasks() =>
            TaskRegistry.ListActiveAndRecent()
                .Where(r => r.kind == SceneCommands.KindRefreshAssets && r.status == TaskRegistry.StatusWorking)
                .ToList();

        private static RefreshTaskState ReadState(PendingActionQueue.PendingIntent intent)
        {
            if (!string.IsNullOrEmpty(intent.payloadJson))
            {
                try { return JsonConvert.DeserializeObject<RefreshTaskState>(intent.payloadJson!) ?? new RefreshTaskState(); }
                catch (Exception ex) { Debug.LogWarning($"[UnityUse] invalid refresh task payload id={intent.id}: {ex.Message}"); }
            }
            return new RefreshTaskState();
        }

        private static void Save(string taskId, RefreshTaskState state) =>
            PendingActionQueue.UpdatePayload(taskId, JsonConvert.SerializeObject(state));

        private static RefreshCompileNote.ScriptCompileVerdict SafeVerdict()
        {
            if (VerdictOverrideForTest != null) return VerdictOverrideForTest();
            try { return SceneCommands.BuildScriptCompileVerdict(preState: false); }
            catch (Exception ex)
            {
                return new RefreshCompileNote.ScriptCompileVerdict
                {
                    state = RefreshCompileNote.StateUnavailable,
                    note = $"post-refresh compile verdict unavailable: {ex.Message}",
                };
            }
        }

        private static bool IsPlaying => PlayingOverrideForTest ?? EditorApplication.isPlaying;
        private static bool IsPlayingOrWillChange => PlayingOrWillChangeOverrideForTest ?? EditorApplication.isPlayingOrWillChangePlaymode;

        private static bool EditorBusy =>
            (IsCompilingOverrideForTest ?? EditorApplication.isCompiling) ||
            (IsUpdatingOverrideForTest ?? EditorApplication.isUpdating);

        private static DateTime UtcNow() => UtcNowOverrideForTest?.Invoke() ?? DateTime.UtcNow;

        private static TimeSpan Elapsed(string utc)
        {
            if (!DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                return TimeSpan.Zero;
            var elapsed = UtcNow() - at.ToUniversalTime();
            return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        }

        private static long ElapsedMs(string startUtc, string endUtc)
        {
            if (!DateTime.TryParse(startUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start) ||
                !DateTime.TryParse(endUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var end))
                return -1;
            return Math.Max(0, (long)(end.ToUniversalTime() - start.ToUniversalTime()).TotalMilliseconds);
        }

        public static Func<RefreshCompileNote.ScriptCompileVerdict>? VerdictOverrideForTest;
        public static Func<DateTime>? UtcNowOverrideForTest;
        public static bool? IsCompilingOverrideForTest;
        public static bool? IsUpdatingOverrideForTest;
        public static void SetRecoveryForTest(bool recovered) => _recovered = recovered;
    }
}
