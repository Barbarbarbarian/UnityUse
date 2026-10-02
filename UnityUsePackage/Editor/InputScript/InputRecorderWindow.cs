#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityUse.InputScript;

namespace UnityUse.InputScript.Editor
{
    /// <summary>
    /// Input Recorder 面板（Tools/NovaUnityUse/Input Recorder）——录制三入口之一。
    /// 词汇表（捕获域四元组）：Record / Pause⇄Resume / Stop（原子带保存）/ Discard；
    /// Play 仅出现在组合宏 "Play & Record"（先进 Play 再延迟启动录制）。
    /// 面板/热键/CLI 命令共享 UisRecorder 单例——面板状态实时反映其他入口的发起。
    /// </summary>
    public sealed class InputRecorderWindow : EditorWindow
    {
        private static readonly Color RecColor = new(0.92f, 0.25f, 0.25f);
        private static readonly Color PauseColor = new(0.9f, 0.7f, 0.2f);
        private Vector2 _feedScroll;

        [MenuItem("Tools/NovaUnityUse/Input Recorder")]
        public static void Open() => GetWindow<InputRecorderWindow>("Input Recorder");

        // 二元热键（start/stop 切换）；注册进 Shortcuts 窗口（NovaUnityUse 分类），用户可改键——
        // 改键后捕获过滤自动跟随（UisEditorHost 同步把实际绑定喂给 recorder）
        [Shortcut("NovaUnityUse/Toggle Input Recording", KeyCode.R, ShortcutModifiers.Alt | ShortcutModifiers.Control)]
        private static void ToggleHotkey()
        {
            var rec = UisRecorder.Instance;
            if (rec.IsActive)
            {
                var dir = UisRecorderSettings.OutputDir;
                var (err, _, path) = rec.Stop(dir);
                if (err != null) Debug.LogWarning($"[Recorder] stop failed: {err}");
                else AfterStopAction(path);
            }
            else
            {
                StartRecordingOrAfterPlay();
            }
        }

        private static void StartRecordingOrAfterPlay()
        {
            // 与回放互斥（反向）：录制会捕获回放的合成输入（设备状态就是采样源）。
            // 编辑器面板/菜单交互不受影响——编辑器输入路由不进游戏设备状态
            if (InputScriptScheduler.Instance.IsRunning)
            {
                Debug.LogWarning("[Recorder] an input script is replaying — abort it before recording (synthetic input would be captured)");
                return;
            }

            var err = UisRecorder.Instance.Start(UisRecorderSettings.ToGeneralization());
            if (err == null) return;

            if (!Application.isPlaying && err.Contains("requires play mode"))
            {
                // 组合宏：意图走 SessionState（实例字段不跨域重载），进 Play 后由常驻宿主延迟启动
                SessionState.SetBool(UisEditorHost.PendingPlayStartKey, true);
                EditorApplication.isPlaying = true;
            }
            else Debug.LogWarning($"[Recorder] {err}");   // 其余失败（如无 Input System）已进面板 HelpBox
        }

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private static void AfterStopAction(string path)
        {
            switch (UisRecorderSettings.AfterStop)
            {
                case UisRecorderSettings.AfterStopMode.Reveal:
                    EditorUtility.RevealInFinder(path);
                    break;
                case UisRecorderSettings.AfterStopMode.OpenScript:
                    EditorUtility.OpenWithDefaultApp(path);
                    break;
            }
        }

        private void OnEditorUpdate()
        {
            // 录制中刷新计时/动作流；回放中刷新行进度/状态
            if (UisRecorder.Instance.IsActive || InputScriptScheduler.Instance.IsRunning)
                Repaint();
        }

        private void OnGUI()
        {
            var rec = UisRecorder.Instance;
            var settings = UisRecorderSettings.ToGeneralization();

            // ── 状态头 ──
            var style = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            if (rec.State == "recording")
            {
                style.normal.textColor = RecColor;
                EditorGUILayout.LabelField($"● RECORDING   {rec.NetMs / 1000:00:00}   ·  {rec.Compiler?.Actions.Count ?? 0} actions", style);
            }
            else if (rec.State == "paused")
            {
                style.normal.textColor = PauseColor;
                EditorGUILayout.LabelField($"⏸ PAUSED   {rec.NetMs / 1000:00:00}   ·  {rec.Compiler?.Actions.Count ?? 0} actions", style);
            }
            else
            {
                EditorGUILayout.LabelField("○ IDLE", style);
                if (UisRecorder.Instance.LastError is { Length: > 0 } lastErr)
                    EditorGUILayout.HelpBox(lastErr, MessageType.Warning);
            }

            EditorGUILayout.Space(6);

            // ── 主控按钮 ──
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(rec.IsActive || InputScriptScheduler.Instance.IsRunning))
            {
                if (GUILayout.Button("Enter Play Mode & Record", GUILayout.Height(28))) StartRecordingOrAfterPlay();
            }
            using (new EditorGUI.DisabledScope(rec.State != "recording" && rec.State != "paused"))
            {
                if (rec.State == "paused")
                {
                    if (GUILayout.Button("Resume Recording", GUILayout.Height(28))) rec.Resume();
                }
                else
                {
                    if (GUILayout.Button("Pause Recording", GUILayout.Height(28))) rec.Pause();
                }
                if (GUILayout.Button("Stop Recording & Save", GUILayout.Height(28)))
                {
                    var (err, _, path) = rec.Stop(UisRecorderSettings.OutputDir);
                    if (err != null) Debug.LogWarning($"[Recorder] {err}");
                    else AfterStopAction(path);
                }
            }
            EditorGUILayout.EndHorizontal();

            if (rec.IsActive && GUILayout.Button("Discard", GUILayout.Height(18)))
                rec.Discard();

            EditorGUILayout.Space(4);

            // ── 输出 ──
            EditorGUILayout.LabelField("Output:", EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                rec.LastOutputPath != null ? rec.LastOutputPath : CombineDefault(),
                EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
            if (rec.LastOutputPath != null && GUILayout.Button("Reveal", EditorStyles.miniButton, GUILayout.Width(50)))
                EditorUtility.RevealInFinder(rec.LastOutputPath);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);

            // ── Replay（录制成品的就地回放测试；与 CLI input_script 同一条命令路径）──
            DrawReplaySection(rec);

            EditorGUILayout.Space(6);

            // ── 实时动作流（最近 8 条）──
            var actions = rec.Compiler?.Actions;
            if (actions is { Count: > 0 })
            {
                EditorGUILayout.LabelField("Live feed", EditorStyles.boldLabel);
                _feedScroll = EditorGUILayout.BeginScrollView(_feedScroll, GUILayout.Height(120));
                var start = Mathf.Max(0, actions.Count - 8);
                for (var i = start; i < actions.Count; i++)
                    EditorGUILayout.LabelField($"▸ {actions[i]}", EditorStyles.miniLabel);
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.Space(6);

            // ── Settings 折叠区 ──
            if (GUILayout.Button("Settings", EditorStyles.foldoutHeader))
                _settingsOpen = !_settingsOpen;
            if (_settingsOpen) DrawSettings();

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Customize Hotkey…", EditorStyles.miniButton))
                EditorApplication.ExecuteMenuItem("Window/General/Shortcuts");
            EditorGUILayout.LabelField("Ctrl+Alt+R (default)", EditorStyles.miniLabel, GUILayout.Width(120));
            EditorGUILayout.EndHorizontal();
        }

        private bool _settingsOpen;

        // ── Replay 状态（_replayPath 随窗口序列化，跨域重载存活）──
        [SerializeField] private string _replayPath = "";
        private string? _replayFeedback;   // 提交期错误/守卫警告（message 通道）

        private void DrawReplaySection(UisRecorder rec)
        {
            EditorGUILayout.LabelField("Replay", EditorStyles.boldLabel);
            var snap = InputScriptScheduler.Instance.Snapshot;
            var running = snap.status == "running";

            // 文件选择：输出目录 .uis（新→旧）置底列表，当前选择置顶（可能在目录外）
            var candidates = GetReplayCandidates();
            if (candidates.Length > 0 && (string.IsNullOrEmpty(_replayPath) || !File.Exists(_replayPath)))
                _replayPath = candidates[0];
            if (candidates.Length > 0)
            {
                EditorGUILayout.BeginHorizontal();
                var index = Mathf.Max(0, Array.IndexOf(candidates, _replayPath));
                var next = EditorGUILayout.Popup(index, candidates.Select(Path.GetFileName).ToArray());
                if (candidates[next] != _replayPath) _replayPath = candidates[next];
                if (GUILayout.Button("Browse…", EditorStyles.miniButton, GUILayout.Width(64)))
                {
                    var picked = EditorUtility.OpenFilePanel("Select UIS script", ResolveOutputDirAbs(), "uis");
                    if (!string.IsNullOrEmpty(picked)) _replayPath = picked;
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_replayPath) || !File.Exists(_replayPath)))
                {
                    if (GUILayout.Button("Open", EditorStyles.miniButton, GUILayout.Width(48)))
                        EditorUtility.OpenWithDefaultApp(_replayPath);
                }
                EditorGUILayout.EndHorizontal();
            }
            else
                EditorGUILayout.HelpBox($"No .uis files in <project>/{UisRecorderSettings.OutputDir} — record one first, or Browse… to pick any script.", MessageType.None);

            // 主按钮：录制中禁用（合成输入会被录进下一段录制）；运行中切换为 Abort
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(running || rec.IsActive || string.IsNullOrEmpty(_replayPath) || !File.Exists(_replayPath)))
            {
                if (GUILayout.Button("Replay Input", GUILayout.Height(26))) SubmitReplay(enterPlay: false);
                if (GUILayout.Button("Enter Play Mode & Replay Input", GUILayout.Height(26))) SubmitReplay(enterPlay: true);
            }
            if (running)
            {
                if (GUILayout.Button("Abort", GUILayout.Height(26)))
                    InputScriptScheduler.Instance.RequestAbort();
            }
            EditorGUILayout.EndHorizontal();
            if (rec.IsActive && !running)
                EditorGUILayout.HelpBox("Recording is active — stop it before replaying (synthetic input would be captured into the recording).", MessageType.Warning);

            // 运行态 / 终态展示
            if (running)
            {
                EditorGUILayout.HelpBox(
                    $"▶ RUNNING   line {snap.current_line}/{snap.total_lines}   {snap.elapsed_ms / 1000:F1}s   events {snap.events_dispatched}   backend: {snap.backend}",
                    MessageType.Info);
            }
            else if (snap.status != "idle")
            {
                var ok = snap.status == "completed";
                EditorGUILayout.HelpBox(
                    $"{(ok ? "✔" : "✖")} {snap.status} ({snap.finished_reason})   line {snap.current_line}/{snap.total_lines}   {snap.elapsed_ms / 1000:F1}s",
                    ok ? MessageType.Info : MessageType.Warning);
                if (snap.error != null)
                    EditorGUILayout.LabelField($"L{snap.error.line} ({snap.error.verb}): {snap.error.message}", EditorStyles.miniLabel);
                foreach (var f in snap.failures)
                    EditorGUILayout.LabelField(f, EditorStyles.miniLabel);
            }
            if (_replayFeedback is { Length: > 0 })
                EditorGUILayout.HelpBox(_replayFeedback, MessageType.Warning);
        }

        private void SubmitReplay(bool enterPlay)
        {
            _replayFeedback = null;
            if (enterPlay && !Application.isPlaying)
            {
                // 组合宏（与 Play & Record 同款模式）：意图走 SessionState，进 Play 后由常驻宿主
                // 延迟到暖机窗口外提交
                SessionState.SetString(UisEditorHost.PendingReplayKey, _replayPath);
                EditorApplication.isPlaying = true;
                return;
            }
            if (Application.isPlaying && Time.unscaledTime < UisEditorHost.PlayStartGraceSec)
            {
                // 手动"先进 Play 再回放"路径的暖机保护：进 Play 头一秒内模块尚未处理首个输入
                // 更新，立即提交会丢首击（组合宏同款防护；unscaledTime 自 Play 起，不受 timeScale 影响）
                UisEditorHost.DeferReplay(_replayPath, UisEditorHost.PlayStartGraceSec - Time.unscaledTime);
                return;
            }
            var result = InputScriptCommands.ReplayScript(_replayPath, pauseOnFinish: false);
            if (result is { success: false })
                _replayFeedback = result.error;
            else if (result.parse_errors is { Count: > 0 })
                _replayFeedback = string.Join("\n", result.parse_errors.Select(e => $"L{e.line}: {e.message}" + (e.hint != null ? $"（{e.hint}）" : "")));
            else if (result.message != null && result.message.Contains("⚠"))
                _replayFeedback = result.message;   // 模块兼容守卫等提交期警告（守卫自身已入日志，不重复打）

            // 提交期失败必须同时进 Console：面板可能被盖住/合上，HelpBox 不能是唯一去向
            if (_replayFeedback is { Length: > 0 } && !(_replayFeedback.Contains('⚠')))
                Debug.LogWarning($"[Replay] {_replayFeedback}");
        }

        private static string ResolveOutputDirAbs()
        {
            var dir = UisRecorderSettings.OutputDir;
            if (string.IsNullOrEmpty(dir)) dir = UisRecorder.DefaultOutputDir;
            return Path.IsPathRooted(dir) ? dir : Path.Combine(Path.GetDirectoryName(Application.dataPath)!, dir);
        }

        private string[] GetReplayCandidates()
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(_replayPath) && File.Exists(_replayPath))
                list.Add(_replayPath);   // 当前选择置顶（可能在输出目录外；已删除的失效路径不占位）
            try
            {
                var dir = ResolveOutputDirAbs();
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*.uis").OrderByDescending(File.GetLastWriteTime))
                        if (!list.Contains(f)) list.Add(f);
            }
            catch { /* 目录列举失败：退化为仅当前选择 */ }
            return list.ToArray();
        }

        private static string CombineDefault() =>
            $"<project>/{UisRecorderSettings.OutputDir}/recorded_<timestamp>.uis";   // 纯显示串：Path.Combine 会因装饰字符抛异常

        private static void DrawSettings()
        {
            EditorGUILayout.HelpBox(
                "Tunable: generalization taste & output behavior. Execution frame semantics, " +
                "severity modifiers and the coordinate convention are contracts — not settings.", MessageType.Info);

            EditorGUILayout.LabelField("Generalization", EditorStyles.boldLabel);
            UisRecorderSettings.ClickMaxDriftPx = EditorGUILayout.FloatField("Click max drift (px)", UisRecorderSettings.ClickMaxDriftPx);
            UisRecorderSettings.TapHoldThresholdMs = EditorGUILayout.FloatField("Tap/hold threshold (ms)", UisRecorderSettings.TapHoldThresholdMs);
            UisRecorderSettings.WaitThresholdMs = EditorGUILayout.FloatField("Wait threshold (ms)", UisRecorderSettings.WaitThresholdMs);
            UisRecorderSettings.WaitUnitFrames = EditorGUILayout.Toggle("Wait unit = frames", UisRecorderSettings.WaitUnitFrames);

            EditorGUILayout.LabelField("Capture", EditorStyles.boldLabel);
            UisRecorderSettings.RecordMouseMoves = EditorGUILayout.Toggle("Record mouse moves", UisRecorderSettings.RecordMouseMoves);
            using (new EditorGUI.DisabledScope(!UisRecorderSettings.RecordMouseMoves))
                UisRecorderSettings.MoveSettleMs = EditorGUILayout.FloatField("Move settle (ms)", UisRecorderSettings.MoveSettleMs);

            EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
            UisRecorderSettings.OutputDir = EditorGUILayout.TextField("Directory", UisRecorderSettings.OutputDir);
            UisRecorderSettings.AfterStop = (UisRecorderSettings.AfterStopMode)EditorGUILayout.EnumPopup("After stop", UisRecorderSettings.AfterStop);

            EditorGUILayout.LabelField("Execution defaults", EditorStyles.boldLabel);
            UisRecorderSettings.DefaultBackend = EditorGUILayout.TextField("Default backend (auto/dispatch/injected)", UisRecorderSettings.DefaultBackend);

            if (GUILayout.Button("Reset to defaults", EditorStyles.miniButton))
                UisRecorderSettings.ResetToDefaults();
        }
    }
}
