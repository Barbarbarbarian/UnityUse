#nullable enable
using UnityUse.Editor.Utils;
using UnityUse.InputScript;
using UnityEditor;
using System.Linq;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace UnityUse.InputScript.Editor
{
    /// <summary>
    /// UIS 编辑态宿主与编辑器接线：
    /// - EditorApplication.update 驱动调度器（仅编辑态；播放态由 UisSchedulerHost 驱动，双宿主互斥）
    /// - pause_on_finish：时间线 drain 完 → isPaused（"世界只在脚本驱动期间前进"，§8）
    /// - pauseStateChanged：外部（用户手动）暂停运行中的脚本 → 异常终止
    /// - 域重载：SessionState 标记 + PendingActionQueue 意图——重载后合成 aborted/domain_reload 终态 + marker 日志
    /// </summary>
    [InitializeOnLoad]
    public static class UisEditorHost
    {
        private const string KindInputScript = "input_script";
        private const string MarkerName = "input_script finished";
        private const string WasRunningKey = "UnityUse.UIS.WasRunning";
        internal const string PendingPlayStartKey = "UnityUse.InputRecorder.PendingPlayStart";
        private const string LastPathKey = "UnityUse.UIS.LastPath";

        private static bool _wePaused;
        private static string? _pendingIntentId;

        static UisEditorHost()
        {
            // 域重载后合成终态（status 不凭空消失，§5.5）
            if (SessionState.GetBool(WasRunningKey, false))
            {
                InputScriptScheduler.Instance.SynthesizeDomainReloadTerminal(SessionState.GetString(LastPathKey, null));
                SessionState.EraseBool(WasRunningKey);
                SessionState.EraseString(LastPathKey);
            }

            PendingActionQueue.RegisterExecutor(KindInputScript, intent =>
            {
                // 重载后意图仍挂着 = 脚本死于域重载（自然结束时已 Complete）
                InputScriptScheduler.Instance.SynthesizeDomainReloadTerminal(intent.payloadJson);
                _pendingIntentId = null;
                return false;   // 同步完成
            });

            EditorApplication.update += () =>
            {
                if (!Application.isPlaying)
                    InputScriptScheduler.Instance.Tick();
            };

            EditorApplication.pauseStateChanged += state =>
            {
                if (state == PauseState.Paused && InputScriptScheduler.Instance.IsRunning && !_wePaused)
                {
                    Debug.LogWarning("[UIS] external pause detected while script running — aborting script (paused player loop starves the scheduler)");
                    InputScriptScheduler.Instance.RequestAbort();
                }
                if (state == PauseState.Unpaused)
                    _wePaused = false;
            };

            // 订阅 Runtime 钩子（Runtime 程序集不能反向引用 Editor 程序集，依赖在此接通）
            UisEditorHooks.ScriptStarting = () =>
            {
                if (Application.isPlaying && EditorApplication.isPaused)
                {
                    EditorApplication.isPaused = false;
                    _wePaused = false;
                }
            };
            UisEditorHooks.ScriptStarted = OnScriptStarted;
            UisEditorHooks.ScriptFinished = OnScriptFinished;

            UisEditorHooks.GetRecorderSettings = () => UisRecorderSettings.ToGeneralization();
            UisEditorHooks.GetRecorderOutputDir = () => UisRecorderSettings.OutputDir;
            UisEditorHooks.GetDefaultBackend = () => UisRecorderSettings.DefaultBackend;
            UisEditorHooks.GetMaxDurationSec = () => InputScriptSettings.MaxDurationSec;
            UisEditorHooks.GetMaxEvents = () => InputScriptSettings.MaxEvents;

            // 录制器的 Play 联动（常驻宿主——面板关闭时延迟启动与退出自动保存仍生效；
            // 面板实例字段不跨域重载，意图走 SessionState）
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredPlayMode
                    && SessionState.GetBool(PendingPlayStartKey, false))
                {
                    SessionState.EraseBool(PendingPlayStartKey);
                    var err = UisRecorder.Instance.Start(UisRecorderSettings.ToGeneralization());
                    if (err != null) Debug.LogWarning($"[Recorder] {err}");
                }
                else if (change == PlayModeStateChange.ExitingPlayMode)
                {
                    UisRecorder.Instance.NotifyExitingPlay();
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
                    UisRecorder.Instance.SetHotkeyFilter(null);
                    return;
                }
                var keys = new System.Collections.Generic.List<string>();
                var mods = combo.modifiers;
                if ((mods & ShortcutModifiers.Alt) != 0) keys.Add("LeftAlt");
                if ((mods & ShortcutModifiers.Shift) != 0) keys.Add("LeftShift");
                if ((mods & ShortcutModifiers.Control) != 0
                    || (mods & ShortcutModifiers.Action) != 0) keys.Add("LeftCtrl");
                keys.Add(combo.keyCode.ToString());
                UisRecorder.Instance.SetHotkeyFilter(keys.ToArray());
            }
            catch
            {
                UisRecorder.Instance.SetHotkeyFilter(null);
            }
        }

        private static void OnScriptStarted(string? scriptPath)
        {
            SessionState.SetBool(WasRunningKey, true);
            if (!string.IsNullOrEmpty(scriptPath)) SessionState.SetString(LastPathKey, scriptPath!);
            _pendingIntentId = PendingActionQueue.Enqueue(KindInputScript, scriptPath,
                PendingActionQueue.PolicyAbortMarker, MarkerName);
        }

        private static void OnScriptFinished(UisRunSnapshot snapshot, bool pauseOnFinish)
        {
            if (_pendingIntentId != null)
            {
                PendingActionQueue.Complete(_pendingIntentId);
                _pendingIntentId = null;
            }
            SessionState.EraseBool(WasRunningKey);
            SessionState.EraseString(LastPathKey);

            // 顺序不变式（§8）：时间线 drain 完 → 再暂停；绝不反过来
            if (pauseOnFinish && Application.isPlaying && snapshot.status != "running")
            {
                _wePaused = true;
                EditorApplication.isPaused = true;
            }
        }
    }
}
