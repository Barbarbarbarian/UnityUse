#nullable enable
using System.IO;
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
        private bool _startAfterPlay;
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
            var err = UisRecorder.Instance.Start(UisRecorderSettings.ToGeneralization());
            if (err != null)
            {
                if (!Application.isPlaying)
                {
                    // 组合宏：进 Play 后由 playModeStateChanged 延迟启动
                    var w = GetWindow<InputRecorderWindow>(false, "Input Recorder", false);
                    w._startAfterPlay = true;
                    EditorApplication.isPlaying = true;
                }
                else Debug.LogWarning($"[Recorder] {err}");
            }
        }

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.update -= OnEditorUpdate;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            // 组合宏的延迟启动 + 退出 Play 自动收尾（热键/命令入口发起的录制同样被兜底）
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                var w = HasOpenInstances<InputRecorderWindow>()
                    ? GetWindow<InputRecorderWindow>(false, "Input Recorder", false) : null;
                if (w != null && w._startAfterPlay)
                {
                    w._startAfterPlay = false;
                    var err = UisRecorder.Instance.Start(UisRecorderSettings.ToGeneralization());
                    if (err != null) Debug.LogWarning($"[Recorder] {err}");
                }
            }
            else if (change == PlayModeStateChange.ExitingPlayMode)
            {
                UisRecorder.Instance.NotifyExitingPlay();
            }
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
            if (UisRecorder.Instance.IsActive) Repaint();   // 录制中刷新计时/动作流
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
            }

            EditorGUILayout.Space(6);

            // ── 主控按钮 ──
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(rec.IsActive))
            {
                if (GUILayout.Button("▶ Play & Record", GUILayout.Height(28))) StartRecordingOrAfterPlay();
            }
            using (new EditorGUI.DisabledScope(rec.State != "recording" && rec.State != "paused"))
            {
                if (rec.State == "paused")
                {
                    if (GUILayout.Button("▶ Resume", GUILayout.Height(28))) rec.Resume();
                }
                else
                {
                    if (GUILayout.Button("‖ Pause", GUILayout.Height(28))) rec.Pause();
                }
                if (GUILayout.Button("■ Stop & Save", GUILayout.Height(28)))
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
