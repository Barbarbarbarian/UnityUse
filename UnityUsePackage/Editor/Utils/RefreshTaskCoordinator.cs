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
        private const string PhasePackageCatchup = "package_catchup";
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
            /// <summary>NU-87：本任务是否已跑过缺包 catch-up 补刷（每任务至多一次，防循环）。</summary>
            public bool packageCatchupDone;
            /// <summary>本次刷新的起点（import 之前）。完成裁决据此判断有没有 dll 被重建（NU-118）；
            /// 早于本字段加入的 payload 为空，此时退回 compileRequestedUtc。</summary>
            public string taskStartedUtc = "";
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

                // 必须早于 import：import 本身就可能触发编译并重写 dll（NU-118）
                state.taskStartedUtc = UtcNow().ToString("o");
                RunImportAndCompile(taskId, state);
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

        /// <summary>
        /// import + 编译请求（Execute 首轮与 NU-87 缺包 catch-up 补刷共用）。catch-up 场景下
        /// 必须清掉首轮的编译完成标志——TickStarted 会拿旧 compileFinishedUtc 判"已静默"，
        /// 不清就会在补刷编译启动前的空窗把任务提前收口。
        /// </summary>
        private static void RunImportAndCompile(string taskId, RefreshTaskState state)
        {
            var importSw = Stopwatch.StartNew();
            if (ImportOverrideForTest != null) ImportOverrideForTest();
            else AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            state.importMs = importSw.ElapsedMilliseconds;
            var importSanity = state.importMs > 60000 ? " (measurement may span a suspend gap)" : "";
            Debug.Log($"[UnityUse] refresh import completed in {state.importMs}ms id={taskId}{importSanity} — compile requested next");

            state.compileFinished = false;
            state.reloadExpected = false;
            state.compileFinishedUtc = "";
            state.compileRequestedUtc = UtcNow().ToString("o");
            Save(taskId, state);
            TaskRegistry.SetPhase(taskId, PhaseCompile);
            EditorCompileGate.MarkRequested(taskId);
            RefreshStallWatchdog.Arm(taskId);
            CompilationPipeline.RequestScriptCompilation();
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

            // NU-87：完成前对账——Packages/ 下有包不在编辑器编译集（新增/改名 embedded 包的注册
            // 与编译不同步，实测一轮 refresh 注册了包但编译没带上它）。同任务内先补一轮
            // import+compile（至多一次）；补过仍缺失则不阻塞完成，裁决披露（run_tests 假绿防线）。
            string? missingDisclosure = null;
            if (status == TaskRegistry.StatusCompleted)
            {
                var missing = PackageResolutionScan.FindPackagesMissingFromCompile();
                if (missing.Count > 0 && !state.packageCatchupDone)
                {
                    state.packageCatchupDone = true;
                    Save(taskId, state);
                    TaskRegistry.SetPhase(taskId, PhasePackageCatchup);
                    Debug.Log($"[UnityUse] refresh: {missing.Count} package(s) missing from this compile " +
                              $"({string.Join(", ", missing.Take(3))}) — running a catch-up import+compile id={taskId}");
                    RunImportAndCompile(taskId, state);
                    return;
                }
                if (missing.Count > 0)
                {
                    verdict.missing_packages = missing;
                    missingDisclosure = RefreshCompileNote.MissingPackagesNote(missing);
                }
            }

            // NU-118：完成裁决里陈述这次刷新到底编译了什么。pre-state 对磁盘上尚未导入的新文件是盲的
            //（新建 asmdef 时 pre 与 post 都是 up_to_date），只有 dll 是否被重写能证明真编译发生过。
            var compiled = CollectCompiledAssemblies(state, status);
            if (compiled.Count > 0)
            {
                verdict.compiled_assemblies = compiled;
                if (verdict.state == RefreshCompileNote.StateUpToDate)
                    verdict.note = RefreshCompileNote.CompiledRefreshNote(compiled);
            }
            // NU-87 披露在 compiled note 之后追加（上面的赋值语义是"本轮编译了什么"，不覆盖缺包事实）
            if (missingDisclosure != null)
                verdict.note = (verdict.note.Length > 0 ? verdict.note + " " : "") + missingDisclosure;

            // ILPP 等项目即使无可编译也会 reload：只有 pre/post 都 up_to_date 且没有任何 dll 被重建
            // 才是空刷；真实编译（pre stale/never/failed，或本次有 dll 重建）必须清零，不能靠
            // reason=reloaded 区分。有缺包披露时也不是空刷——"nothing to compile" 指针会把 agent
            // 引离真正的动作（再来一轮 refresh 补包）。
            if (status == TaskRegistry.StatusCompleted &&
                verdict.state == RefreshCompileNote.StateUpToDate &&
                state.preState == RefreshCompileNote.StateUpToDate &&
                compiled.Count == 0 &&
                verdict.missing_packages.Count == 0)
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

        /// <summary>本次刷新起点之后被重建的程序集；非完成态、起点未知或采集失败时为空（退回旧判定）。</summary>
        private static List<string> CollectCompiledAssemblies(RefreshTaskState state, string status)
        {
            if (status != TaskRegistry.StatusCompleted) return new List<string>();
            var sinceText = state.taskStartedUtc.Length > 0 ? state.taskStartedUtc : state.compileRequestedUtc;
            if (sinceText.Length == 0 ||
                !DateTime.TryParse(sinceText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since))
                return new List<string>();
            try
            {
                var sinceUtc = since.ToUniversalTime();
                return CompiledAssembliesOverrideForTest != null
                    ? CompiledAssembliesOverrideForTest(sinceUtc)
                    : SceneCommands.AssembliesCompiledSince(sinceUtc);
            }
            catch (Exception ex)
            {
                // 采集故障不拖垮完成裁决（与 SafeVerdict 同一 fail-open 策略）；代价只是这次没有
                // 重建证据，按空刷处理——与 NU-118 之前的行为一致
                Debug.LogWarning($"[UnityUse] script_compile: compiled-assembly scan failed: {ex.Message}");
                return new List<string>();
            }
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
        /// <summary>替换"任务起点之后被重建的程序集"的磁盘采集（单测不得依赖测试工程 Library 的真实 mtime）。</summary>
        public static Func<DateTime, List<string>>? CompiledAssembliesOverrideForTest;
        public static Func<DateTime>? UtcNowOverrideForTest;
        public static bool? IsCompilingOverrideForTest;
        public static bool? IsUpdatingOverrideForTest;
        public static void SetRecoveryForTest(bool recovered) => _recovered = recovered;
    }
}
